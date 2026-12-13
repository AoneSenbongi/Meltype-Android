// SPDX-License-Identifier: GPL-3.0-or-later
#include "meltype_zenz.h"
#include "llama.h"
#include <algorithm>
#include <atomic>
#include <chrono>
#include <cstring>
#include <cmath>
#include <memory>
#include <mutex>
#include <string>
#include <vector>

namespace {
using Clock = std::chrono::steady_clock;
struct Engine {
    llama_model * model = nullptr;
    llama_context * context = nullptr;
    llama_context * scoring = nullptr;
    int threads = 1;
    std::mutex gate;
    std::atomic<bool> cancelled{false};
    Clock::time_point deadline;
    ~Engine() {
        if (scoring) llama_free(scoring);
        if (context) llama_free(context);
        if (model) llama_model_free(model);
    }
};
bool abort_generation(void * opaque) {
    auto * engine = static_cast<Engine *>(opaque);
    return engine->cancelled.load(std::memory_order_relaxed) || Clock::now() >= engine->deadline;
}
std::once_flag backend_once;
}

void * meltype_zenz_create(const char * model_path, int threads) {
    if (!model_path || !*model_path) return nullptr;
    try {
        std::call_once(backend_once, [] { llama_backend_init(); });
        auto engine = std::make_unique<Engine>();
        auto model_params = llama_model_default_params();
        model_params.n_gpu_layers = 0;
        engine->model = llama_model_load_from_file(model_path, model_params);
        if (!engine->model) return nullptr;
        auto context_params = llama_context_default_params();
        context_params.n_ctx = 512;
        context_params.n_batch = 512;
        context_params.n_ubatch = 128;
        context_params.n_threads = std::clamp(threads, 1, 4);
        context_params.n_threads_batch = context_params.n_threads;
        context_params.no_perf = true;
        engine->context = llama_init_from_model(engine->model, context_params);
        if (!engine->context) return nullptr;
        llama_set_abort_callback(engine->context, abort_generation, engine.get());
        engine->threads = context_params.n_threads;
        return engine.release();
    } catch (...) { return nullptr; }
}

int meltype_zenz_generate(void * handle, const char * prompt, const char * grammar, char * output, int capacity, int timeout_ms) {
    if (output && capacity > 0) output[0] = 0;
    if (!handle || !prompt || !*prompt || !output || capacity < 2 || timeout_ms <= 0) return -1;
    auto * engine = static_cast<Engine *>(handle);
    std::lock_guard<std::mutex> lock(engine->gate);
    engine->cancelled.store(false, std::memory_order_relaxed);
    engine->deadline = Clock::now() + std::chrono::milliseconds(std::min(timeout_ms, 30000));
    try {
        const auto prompt_length = std::strlen(prompt);
        if (prompt_length > 2048) return -2;
        auto * vocab = llama_model_get_vocab(engine->model);
        int count = -llama_tokenize(vocab, prompt, (int)prompt_length, nullptr, 0, true, true);
        if (count <= 0 || count > 384) return -2;
        std::vector<llama_token> tokens(count);
        if (llama_tokenize(vocab, prompt, (int)prompt_length, tokens.data(), count, true, true) != count) return -2;
        llama_kv_cache_clear(engine->context);
        auto batch = llama_batch_get_one(tokens.data(), count);
        std::unique_ptr<llama_sampler, decltype(&llama_sampler_free)> sampler(
            llama_sampler_chain_init(llama_sampler_chain_default_params()), llama_sampler_free);
        if (!sampler) return -3;
        if (grammar && *grammar) {
            if (std::strlen(grammar) > 16384) return -2;
            auto * constraint = llama_sampler_init_grammar(vocab, grammar, "root");
            if (!constraint) return -3;
            llama_sampler_chain_add(sampler.get(), constraint);
        }
        llama_sampler_chain_add(sampler.get(), llama_sampler_init_greedy());
        std::string generated;
        for (int step = 0; step < 128; ++step) {
            if (abort_generation(engine)) return -4;
            if (llama_decode(engine->context, batch) != 0) return -4;
            if (abort_generation(engine)) return -4;
            llama_token token = llama_sampler_sample(sampler.get(), engine->context, -1);
            if (llama_vocab_is_eog(vocab, token)) {
                if (generated.empty()) return -5;
                std::memcpy(output, generated.data(), generated.size());
                output[generated.size()] = 0;
                return (int)generated.size();
            }
            char piece[256];
            int length = llama_token_to_piece(vocab, token, piece, sizeof(piece), 0, false);
            if (length < 0 || generated.size() + (size_t)length >= (size_t)capacity) return -6;
            generated.append(piece, length);
            tokens[0] = token;
            batch = llama_batch_get_one(tokens.data(), 1);
        }
        return -7;
    } catch (...) { return -3; }
}

int meltype_zenz_score(void * handle, const char * prompt, const char * const * candidates, int count, double * scores, int timeout_ms) {
    if (!handle || !prompt || !*prompt || !candidates || !scores || count < 1 || count > 5 || timeout_ms <= 0) return -1;
    auto * engine = static_cast<Engine *>(handle);
    std::lock_guard<std::mutex> lock(engine->gate);
    engine->cancelled.store(false, std::memory_order_relaxed);
    engine->deadline = Clock::now() + std::chrono::milliseconds(std::min(timeout_ms, 30000));
    try {
        auto * vocab = llama_model_get_vocab(engine->model);
        auto tokenize = [&](const char * text, bool special) {
            const auto length = std::strlen(text);
            if (length > 2048) return std::vector<llama_token>{};
            const int n = -llama_tokenize(vocab, text, (int)length, nullptr, 0, special, special);
            if (n <= 0 || n > 384) return std::vector<llama_token>{};
            std::vector<llama_token> result(n);
            if (llama_tokenize(vocab, text, (int)length, result.data(), n, special, special) != n) return std::vector<llama_token>{};
            return result;
        };
        const auto prefix = tokenize(prompt, true);
        if (prefix.empty()) return -2;
        const auto eos = llama_vocab_eos(vocab);
        if (eos < 0) return -2;
        const int vocabulary = llama_vocab_n_tokens(vocab);
        std::vector<double> result(count);
        for (int k = 0; k < count; ++k) {
            if (!candidates[k] || !*candidates[k] || std::strlen(candidates[k]) > 512) return -2;
            auto suffix = tokenize(candidates[k], false);
            if (suffix.empty()) return -2;
            suffix.push_back(eos);
            auto tokens = prefix;
            tokens.insert(tokens.end(), suffix.begin(), suffix.end() - 1);
            if (tokens.size() >= 512) return -2;
            if (abort_generation(engine)) return -4;
            llama_kv_cache_clear(engine->context);
            auto batch = llama_batch_get_one(tokens.data(), (int)tokens.size());
            std::vector<int8_t> logits(tokens.size(), 1);
            batch.logits = logits.data();
            if (llama_decode(engine->context, batch) != 0 || abort_generation(engine)) return -4;
            double total = 0;
            for (size_t i = 0; i < suffix.size(); ++i) {
                const float * distribution = llama_get_logits_ith(engine->context, (int)(prefix.size() + i - 1));
                if (!distribution || suffix[i] < 0 || suffix[i] >= vocabulary) return -3;
                const double maximum = *std::max_element(distribution, distribution + vocabulary);
                double sum = 0;
                for (int v = 0; v < vocabulary; ++v) sum += std::exp((double)distribution[v] - maximum);
                total += (double)distribution[suffix[i]] - maximum - std::log(sum);
            }
            if (!std::isfinite(total) || abort_generation(engine)) return -4;
            result[k] = total;
        }
        std::copy(result.begin(), result.end(), scores);
        return count;
    } catch (...) { return -3; }
}

static int score_many(void * handle, const char * prompt, const char * completions,
        double * scores, int count, int timeout_ms, bool prose) {
    if (!handle || !prompt || (!prose && !*prompt) || !completions || !scores || count < 1 || count > 64 || timeout_ms <= 0) return -1;
    if (std::strlen(prompt) > 2048 || std::strlen(completions) > 32768) return -2;
    auto * engine = static_cast<Engine *>(handle);
    std::lock_guard<std::mutex> lock(engine->gate);
    engine->cancelled.store(false, std::memory_order_relaxed);
    engine->deadline = Clock::now() + std::chrono::milliseconds(std::min(timeout_ms, 30000));
    try {
        auto * vocab = llama_model_get_vocab(engine->model);
        auto tokenize = [&](const std::string & text, bool special) {
            int n = -llama_tokenize(vocab,text.data(),(int)text.size(),nullptr,0,special,!prose);
            if (n <= 0 || n > 384) return std::vector<llama_token>{};
            std::vector<llama_token> tokens(n);
            if (llama_tokenize(vocab,text.data(),(int)text.size(),tokens.data(),n,special,!prose) != n) tokens.clear();
            return tokens;
        };
        auto prefix = tokenize(prompt,!prose);
        if (prose) {
            auto bos = llama_vocab_bos(vocab);
            // b4846 clears BOS for UGM with add_bos_token=false. The pinned model
            // still defines <s> at token 1 and PROSE requires it explicitly.
            if (bos < 0 && llama_vocab_n_tokens(vocab) > 1 &&
                std::strcmp(llama_vocab_get_text(vocab, 1), "<s>") == 0) bos = 1;
            if (bos < 0) return -2;
            prefix.insert(prefix.begin(), bos);
        }
        if (prefix.empty()) return -2;
        std::vector<std::vector<llama_token>> endings;
        std::string joined(completions);
        size_t start = 0;
        for (;;) {
            auto end = joined.find('\n',start);
            auto tokens = tokenize(joined.substr(start,end == std::string::npos ? end : end-start),false);
            if (tokens.empty() || prefix.size()+tokens.size()+1 > 512) return -2;
            if (!prose) tokens.push_back(llama_vocab_eos(vocab));
            endings.push_back(std::move(tokens));
            if (end == std::string::npos) break;
            start = end+1;
        }
        if ((int)endings.size() != count) return -2;
        if (!engine->scoring) {
            auto params = llama_context_default_params();
            params.n_ctx = 512; params.n_batch = 512; params.n_ubatch = 512;
            params.n_seq_max = 65; params.n_threads = engine->threads;
            params.n_threads_batch = engine->threads; params.no_perf = true;
            engine->scoring = llama_init_from_model(engine->model,params);
            if (!engine->scoring) return -3;
            llama_set_abort_callback(engine->scoring,abort_generation,engine);
        }
        auto * ctx = engine->scoring;
        llama_kv_cache_clear(ctx);
        auto batch = llama_batch_get_one(prefix.data(),(int)prefix.size());
        if (abort_generation(engine) || llama_decode(ctx,batch) != 0) return -4;
        int vocab_size = llama_vocab_n_tokens(vocab);
        const float * initial = llama_get_logits_ith(ctx,-1);
        if (!initial) return -3;
        std::vector<float> prefix_logits(initial,initial+vocab_size);
        auto log_probability = [&](const float * logits, llama_token token) {
            float maximum = *std::max_element(logits,logits+vocab_size);
            double sum = 0;
            for (int j=0; j<vocab_size; ++j) sum += std::exp((double)logits[j]-maximum);
            return logits[token]-maximum-std::log(sum);
        };
        // Each branch has its own sequence ID and sees only the shared prefix
        // plus its own tokens. Fit independent branches in the 512-cell cache.
        // Equal-length independent branches keep the pinned backend close to
        // isolated sequence scores. Canonical order fixes cache grouping.
        std::vector<int> order;
        for (int i=0; i<count; ++i) order.push_back(i);
        std::sort(order.begin(),order.end(),[&](int a,int b) {
            return endings[a].size()!=endings[b].size() ? endings[a].size()<endings[b].size() : endings[a]<endings[b];
        });
        for (int first=0; first<count;) {
            llama_kv_cache_seq_keep(ctx,0);
            int last=first, total=0;
            while (last<count && endings[order[last]].size()==endings[order[first]].size() &&
                    total+(int)endings[order[last]].size()-1 <= 512-(int)prefix.size()) {
                total += (int)endings[order[last]].size()-1;
                ++last;
            }
            if (last==first) return -2;
            auto branches=llama_batch_init(total,0,1);
            // Free the batch even when decode is cancelled or throws.
            struct BatchOwner { llama_batch value; ~BatchOwner(){llama_batch_free(value);} } owner{branches};
            int offset=0;
            for (int i=first; i<last; ++i) {
                int sequence=i-first+1;
                llama_kv_cache_seq_cp(ctx,0,sequence,0,-1);
                for (int j=0; j<(int)endings[order[i]].size()-1; ++j) {
                    branches.token[offset]=endings[order[i]][j];
                    branches.pos[offset]=(int)prefix.size()+j;
                    branches.n_seq_id[offset]=1;
                    branches.seq_id[offset][0]=sequence;
                    branches.logits[offset]=1;
                    ++offset;
                }
            }
            branches.n_tokens=total;
            if (abort_generation(engine) || (total > 0 && llama_decode(ctx,branches) != 0)) return -4;
            offset=0;
            for (int i=first; i<last; ++i) {
                double score=log_probability(prefix_logits.data(),endings[order[i]][0]);
                for (int j=0; j<(int)endings[order[i]].size()-1; ++j) {
                    auto * logits=llama_get_logits_ith(ctx,offset++);
                    if (!logits) return -3;
                    score+=log_probability(logits,endings[order[i]][j+1]);
                }
                if (abort_generation(engine) || !std::isfinite(score)) return -4;
                scores[order[i]]=score;
            }
            first=last;
        }
        return 0;
    } catch (...) { return -3; }
}


int meltype_zenz_score_many(void * handle, const char * prompt, const char * completions,
        double * scores, int count, int timeout_ms) {
    return score_many(handle, prompt, completions, scores, count, timeout_ms, false);
}

int meltype_nazuna_score(void * handle, const char * prompt, const char * completions,
        double * scores, int count, int timeout_ms) {
    return score_many(handle, prompt, completions, scores, count, timeout_ms, true);
}

void meltype_zenz_cancel(void * handle) {
    if (handle) static_cast<Engine *>(handle)->cancelled.store(true, std::memory_order_relaxed);
}
void meltype_zenz_destroy(void * handle) { delete static_cast<Engine *>(handle); }
