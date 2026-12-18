// SPDX-License-Identifier: GPL-3.0-or-later
using Meltype.Composition;

namespace Meltype.AndroidCore;

/// <summary>Refines an uncommitted reading while keeping the normal candidate list intact.</summary>
internal sealed class AndroidZenzReview(IContextEvaluator evaluator, AndroidMozcConverter mozc, Action<Action> dispatch,
    Action publish, Action<string>? diagnostic, Action<string, string>? corrected = null) : IDisposable
{
    private sealed record Review(string Raw, string Baseline, string Reading, bool Typo, string Before, string After, bool Learned);
    private Review? _current;
    private CancellationTokenSource? _pending;
    private string? _replacement;
    private bool _disposed;

    public string? Spelling { get; private set; }
    public string? Replacement => _replacement;
    public (string Raw, string Reading)? AcceptedReading =>
        _replacement is not null && _current is { Typo: true } review ? (review.Raw, review.Reading) : null;

    public void Observe(string raw, CompositionView? view, (string Reading, bool Typo)? proposal, string? before, string? after, bool learned = false)
    {
        if (_disposed || view is not { Converting: false, CaretBack: 0 } ||
            view.Text.Length is < 2 or > 64 || proposal is not { } reading ||
            (!reading.Typo && view.Text.Any(char.IsAsciiLetterOrDigit)) ||
            (reading.Typo && !learned && !view.Text.Any(char.IsAsciiLetterLower)))
        {
            Reset();
            return;
        }

        // 学習済みのローマ字と訂正後の読みを比較。採点は候補の表記だけに使う。
        var next = new Review(raw, learned ? raw : view.Text, reading.Reading, reading.Typo, before ?? "", after ?? "", learned);
        if (next == _current) return;
        Reset();
        _current = next;
        _pending = new CancellationTokenSource();
        _ = Evaluate(next, _pending.Token);
    }

    private async Task Evaluate(Review review, CancellationToken cancellation)
    {
        string? result = null;
        try
        {
            await Task.Delay(120, cancellation).ConfigureAwait(false);
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            deadline.CancelAfter(1500);
            var text = mozc.Convert(review.Reading);
            var options = new[] { review.Baseline, text, review.Reading }
                .Concat(mozc.Candidates(review.Reading)).OfType<string>().Distinct(StringComparer.Ordinal);
            var request = new ContextRequest(review.Reading, review.Before, review.After, [review.Baseline], RomanTypo: review.Typo);
            var candidates = options.Where(option => ZenzCandidateRules.AllowsCandidate(request, option)).Take(5).ToArray();
            if (candidates.Length < 2 || deadline.IsCancellationRequested) return;
            result = await evaluator.EvaluateAsync(request with { Candidates = candidates }, deadline.Token).ConfigureAwait(false);
            if (result is not null && !candidates.Contains(result, StringComparer.Ordinal)) result = null;
        }
        catch (OperationCanceledException) { return; }
        catch (Exception ex)
        {
            Meltype.Diagnostics.Log.Warn("端末内AIの比較に失敗: " + ex.GetType().Name);
            return;
        }
        if (cancellation.IsCancellationRequested) return;
        dispatch(() =>
        {
            if (_disposed || cancellation.IsCancellationRequested || _current != review || result is null) return;
            diagnostic?.Invoke((review.Typo ? "typo" : "context") + (result == review.Baseline ? " kept" : " applied"));
            if (result == review.Baseline) return;
            if (review.Learned)
            {
                Spelling = result;
                return;
            }
            _replacement = result;
            publish();
            corrected?.Invoke(review.Baseline, result);
        });
    }

    public CompositionView? Present(CompositionView? current) =>
        current is not null && _replacement is { } replacement
            ? current with { Text = replacement, Committed = replacement }
            : current;

    public void Reject()
    {
        Spelling = null;
        _pending?.Cancel();
        _replacement = null;
        publish();
    }

    public void Reset()
    {
        Spelling = null;
        _pending?.Cancel();
        _pending?.Dispose();
        _pending = null;
        _current = null;
        _replacement = null;
    }

    public void Dispose()
    {
        _disposed = true;
        Reset();
        if (evaluator is IDisposable resource) resource.Dispose();
    }
}
