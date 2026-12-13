// SPDX-License-Identifier: GPL-3.0-or-later
using Meltype.Composition;

namespace Meltype.AndroidCore;

internal sealed class AndroidNazunaReview(NativeZenzEvaluator model, Action<Action> dispatch) : IDisposable
{
    private CancellationTokenSource? _pending;

    public void Start(CompositionView view, string left, string right,
        Func<bool> stillCurrent, Func<int[], bool> apply)
    {
        Cancel();
        var candidates = view.Candidates.Take(8).ToArray();
        if (candidates.Length < 2 || candidates.Any(c => c.Length is < 1 or > 64 || c.Any(char.IsControl))) return;
        var (prompt, completions) = Prose(left, right, candidates);
        _pending = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        _ = Rank(prompt, completions, candidates, stillCurrent, apply, _pending.Token);
    }

    internal static (string Prompt, string[] Completions) Prose(string left, string right, string[] candidates)
    {
        left = Clean(left, 64, tail: true);
        right = Clean(right, 24, tail: false);
        var prompt = " [表記:標準]" + (left.Length == 0 ? "" : " " + left);
        return (prompt, candidates.Select(c => (left.Length == 0 ? " " : "") + c + right).ToArray());
    }

    private static string Clean(string text, int length, bool tail)
    {
        var runes = string.Concat((tail ? text.EnumerateRunes().TakeLast(length) : text.EnumerateRunes().Take(length)));
        return new string(runes.Select(ch => char.IsControl(ch) ? ' ' : ch).ToArray());
    }

    private async Task Rank(string prompt, string[] completions, string[] candidates, Func<bool> stillCurrent,
        Func<int[], bool> apply, CancellationToken cancellation)
    {
        try
        {
            var scores = await model.ScoreProseAsync(prompt, completions, cancellation).ConfigureAwait(false);
            if (scores is null || cancellation.IsCancellationRequested) return;
            var order = Enumerable.Range(0, scores.Length).OrderByDescending(i => scores[i]).ToArray();
            if (order.SequenceEqual(Enumerable.Range(0, scores.Length))) return;
            dispatch(() =>
            {
                if (cancellation.IsCancellationRequested || !stillCurrent()) return;
                if (apply(order)) NazunaChangeLog.Record(candidates, order);
            });
        }
        catch (OperationCanceledException) { }
    }

    public void Cancel()
    {
        _pending?.Cancel();
        _pending?.Dispose();
        _pending = null;
    }

    public void Dispose()
    {
        Cancel();
        model.Dispose();
    }
}
