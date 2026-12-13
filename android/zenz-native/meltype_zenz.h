// SPDX-License-Identifier: GPL-3.0-or-later
#pragma once
#ifdef _WIN32
#define MT_ZENZ_API __declspec(dllexport)
#else
#define MT_ZENZ_API __attribute__((visibility("default")))
#endif
#ifdef __cplusplus
extern "C" {
#endif
MT_ZENZ_API void * meltype_zenz_create(const char * model_path, int threads);
// Positive UTF-8 byte count only after EOS; negative means no usable result.
// Calls on a handle are serialized. Cancel may be called from another thread.
MT_ZENZ_API int meltype_zenz_generate(void * handle, const char * prompt, const char * grammar, char * output, int capacity, int timeout_ms);
// Complete-sequence log probabilities, including EOS. Returns count only on full success.
MT_ZENZ_API int meltype_zenz_score(void * handle, const char * prompt, const char * const * candidates, int count, double * scores, int timeout_ms);
// Newline-separated continuations; score every token plus EOS. Zero only if all
// scores are complete. No partial results may be used on failure/cancellation.
MT_ZENZ_API int meltype_zenz_score_many(void * handle, const char * prompt, const char * completions, double * scores, int count, int timeout_ms);
// PROSE continuation scores from BOS without EOS.
MT_ZENZ_API int meltype_nazuna_score(void * handle, const char * prompt, const char * completions, double * scores, int count, int timeout_ms);
MT_ZENZ_API void meltype_zenz_cancel(void * handle);
// Caller must stop submitting jobs and join its worker before destroying.
MT_ZENZ_API void meltype_zenz_destroy(void * handle);
#ifdef __cplusplus
}
#endif
