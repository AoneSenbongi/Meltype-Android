using System.Text.Json;
using Meltype.Composition;

namespace Meltype.AndroidCore;

// A bounded preference prior, combined with the model's sentence-conditioned log probability.
public sealed class SemanticConversionLearning(string path, IContextEvaluator evaluator, IContextScorer scorer,
    Func<bool> enabled, Func<string, IReadOnlyList<string>> candidates) : IContextEvaluator
{
    sealed record Entry(string Reading, string Text, int Count);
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
                    ReadingValid(e.Reading) && TextValid(e.Text) && e.Count is >= 1 and <= 1000)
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
            var next = current.Where(e => e != previous).Append(new Entry(reading, text, Math.Min(1000, (previous?.Count ?? 0) + 1))).TakeLast(256).ToList();
            var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
                File.WriteAllText(temporary, JsonSerializer.Serialize(new Store(1, next.ToArray())));
                if (!enabled()) return true;
                File.Move(temporary, path, true);
                entries = next;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
        return true;
    }
    public async Task<string?> EvaluateAsync(ContextRequest request, CancellationToken cancellation)
    {
        if (cancellation.IsCancellationRequested) return null;
        if (!enabled() || !request.KanaConversion || !ReadingValid(request.Reading))
            return await evaluator.EvaluateAsync(request, cancellation).ConfigureAwait(false);
        Entry[] preferences;
        lock (gate)
        {
            preferences = enabled() ? Entries().Where(e => e.Reading == request.Reading).OrderByDescending(e => e.Count).Take(2).ToArray() : [];
        }
        if (preferences.Length == 0) return await evaluator.EvaluateAsync(request, cancellation).ConfigureAwait(false);
        var baseline = request.Candidates[0];
        try
        {
            var available = candidates(request.Reading);
            preferences = preferences.Where(e => available.Contains(e.Text) && ZenzCandidateRules.AllowsCandidate(request, e.Text)).ToArray();
            if (preferences.Length == 0) return await evaluator.EvaluateAsync(request, cancellation).ConfigureAwait(false);
            var choices = new[] { baseline }.Concat(preferences.Select(e => e.Text)).Concat(available)
                .Where(c => ZenzCandidateRules.AllowsCandidate(request, c)).Distinct(StringComparer.Ordinal).Take(3).ToArray();
            if (choices.Length < 2) return baseline;
            var scores = await scorer.ScoreAsync(request, choices, cancellation).ConfigureAwait(false);
            if (cancellation.IsCancellationRequested) return null;
            if (!enabled() || scores is null || scores.Count != choices.Length || scores.Any(s => !double.IsFinite(s))) return baseline;
            var best = 0;
            double Weighted(int index) => scores[index] + Math.Min(Math.Log(1 + (preferences.FirstOrDefault(e => e.Text == choices[index])?.Count ?? 0)), 1);
            for (var i = 1; i < choices.Length; i++) if (Weighted(i) > Weighted(best)) best = i;
            return choices[best];
        }
        catch (OperationCanceledException) { return cancellation.IsCancellationRequested ? null : baseline; }
        catch (Exception e) when (e is IOException or InvalidOperationException) { return baseline; }
    }
}
