using System.Text.Json;
using Meltype.Composition;

namespace Meltype.AndroidCore;

// A bounded preference prior, combined with the model's sentence-conditioned log probability.
// Entries carry both accepted (Count) and rejected (Negative) selections of the same reading and surface.
public sealed class SemanticConversionLearning(string path, IContextEvaluator evaluator, IContextScorer scorer,
    Func<bool> enabled, Func<string, IReadOnlyList<string>> candidates) : IContextEvaluator
{
    sealed record Entry(string Reading, string Text, int Count, int Negative);
    sealed record Store(int Version, Entry[] Entries);
    readonly object gate = new();
    List<Entry>? entries;
    static bool ReadingValid(string value) => value.Length is >= 2 and <= 64 && value.All(c => c is >= 'ぁ' and <= 'ゖ' or 'ー');
    static bool TextValid(string value) => value.Length is > 0 and <= 64 && value.All(c => c is >= 'ぁ' and <= 'ゖ' or >= 'ァ' and <= 'ヺ' or >= '\u3400' and <= '\u9FFF' or 'ー' or '々' or 'ゝ' or 'ゞ' or 'ヽ' or 'ヾ');
    List<Entry> Entries()
    {
        if (entries is not null) return entries;
        try
        {
            if (new FileInfo(path) is { Exists: true, Length: <= 262144 } &&
                JsonSerializer.Deserialize<Store>(File.ReadAllText(path)) is { Version: 1, Entries: { Length: <= 256 } stored })
                return entries = stored.Where(e => e is not null && e.Reading is not null && e.Text is not null &&
                    ReadingValid(e.Reading) && TextValid(e.Text) && e.Count is >= 0 and <= 1000 && e.Negative is >= 0 and <= 1000 &&
                    (e.Count > 0 || e.Negative > 0))
                    .GroupBy(e => (e.Reading, e.Text)).Select(g => g.First()).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        return entries = [];
    }
    public bool Active => enabled();
    public bool Observe(ConversionLearningSample sample)
    {
        if (!enabled()) return false;
        if (!sample.ExplicitChoice || !sample.Complete) return true;
        var reading = string.Concat(sample.Clauses.Select(c => c.Reading));
        var text = string.Concat(sample.Clauses.Select(c => c.Text));
        if (!ReadingValid(reading) || !TextValid(text)) return true;
        lock (gate)
        {
            if (!enabled()) return true;
            var current = Entries();
            var previous = current.FirstOrDefault(e => e.Reading == reading && e.Text == text);
            var next = current.Where(e => e != previous).Append(new Entry(reading, text,
                Math.Min(1000, (previous?.Count ?? 0) + 1), previous?.Negative ?? 0)).TakeLast(256).ToList();
            Write(next);
        }
        return true;
    }

    // 利用者がzenzの適用済み変換を否定した (取り消しボタンまたは別の候補)。同じ読みと表記の組に不利な評価を積む。
    public void Disprefer(string reading, string text)
    {
        if (!enabled() || !ReadingValid(reading) || !TextValid(text)) return;
        lock (gate)
        {
            if (!enabled()) return;
            var current = Entries();
            var previous = current.FirstOrDefault(e => e.Reading == reading && e.Text == text);
            var next = current.Where(e => e != previous).Append(new Entry(reading, text,
                previous?.Count ?? 0, Math.Min(1000, (previous?.Negative ?? 0) + 1))).TakeLast(256).ToList();
            Write(next);
        }
    }
    private void Write(List<Entry> next)
    {
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            File.WriteAllText(temporary, JsonSerializer.Serialize(new Store(1, next.ToArray())));
            if (!enabled()) return;
            File.Move(temporary, path, true);
            entries = next;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
    public async Task<string?> EvaluateAsync(ContextRequest request, CancellationToken cancellation)
    {
        if (cancellation.IsCancellationRequested) return null;
        if (!enabled() || !request.KanaConversion && !request.RomanTypo || !ReadingValid(request.Reading))
            return await evaluator.EvaluateAsync(request, cancellation).ConfigureAwait(false);
        Entry[] preferences;
        List<Entry> rejected;
        bool disabled;
        lock (gate)
        {
            disabled = !enabled();
            if (disabled) { preferences = []; rejected = []; }
            else
            {
                var reading = Entries().Where(e => e.Reading == request.Reading).ToArray();
                preferences = reading.Where(e => e.Count > 0).OrderByDescending(e => e.Count).Take(2).ToArray();
                rejected = reading.Where(e => e.Negative > 0).ToList();
            }
        }
        if (disabled) return await evaluator.EvaluateAsync(request, cancellation).ConfigureAwait(false);
        var baseline = request.Candidates[0];
        try
        {
            // 誤字訂正の要求は要求に載った案だけを比較し、かな漢字変換の要求は通常の候補空間から集める。
            var available = request.KanaConversion ? candidates(request.Reading) : request.Candidates;
            bool Usable(string candidate) => request.KanaConversion
                ? ZenzCandidateRules.AllowsCandidate(request, candidate)
                : request.Candidates.Contains(candidate, StringComparer.Ordinal);
            preferences = preferences.Where(e => available.Contains(e.Text) && Usable(e.Text)).ToArray();
            // 否定した表記は、通常の候補一覧に無くても採点に残して不利を反映する (表示されていた実績のある表記だから)。
            var rejectedTexts = rejected.Select(e => e.Text)
                .Where(t => t != baseline && Usable(t)).Distinct(StringComparer.Ordinal).Take(2).ToArray();
            if (preferences.Length == 0 && rejectedTexts.Length == 0)
                return await evaluator.EvaluateAsync(request, cancellation).ConfigureAwait(false);
            var choices = new[] { baseline }.Concat(preferences.Select(e => e.Text)).Concat(rejectedTexts).Concat(available)
                .Where(Usable).Distinct(StringComparer.Ordinal)
                .Take(rejectedTexts.Length > 0 ? 5 : 3).ToArray();
            if (choices.Length < 2) return baseline;
            var scores = await scorer.ScoreAsync(request, choices, cancellation).ConfigureAwait(false);
            if (cancellation.IsCancellationRequested) return null;
            if (!enabled() || scores is null || scores.Count != choices.Length || scores.Any(s => !double.IsFinite(s))) return baseline;
            var best = 0;
            double Weighted(int index)
            {
                var entry = preferences.FirstOrDefault(e => e.Text == choices[index]) ?? rejected.FirstOrDefault(e => e.Text == choices[index]);
                var bonus = Math.Min(Math.Log(1 + (entry?.Count ?? 0)), 1);
                var penalty = Math.Min(Math.Log(1 + (entry?.Negative ?? 0)), 1);
                return scores[index] + bonus - penalty;
            }
            for (var i = 1; i < choices.Length; i++) if (Weighted(i) > Weighted(best)) best = i;
            return choices[best];
        }
        catch (OperationCanceledException) { return cancellation.IsCancellationRequested ? null : baseline; }
        catch (Exception e) when (e is IOException or InvalidOperationException) { return baseline; }
    }
}
