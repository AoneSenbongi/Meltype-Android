// SPDX-License-Identifier: GPL-3.0-or-later
using Meltype.Composition;

namespace Meltype.AndroidCore;

/// <summary>Compares one rule-based typo proposal with keeping the original text.</summary>
internal sealed class NazunaTypoEvaluator(Func<string, string[], CancellationToken, Task<double[]?>> score) : IContextEvaluator
{
    private const double MinimumGain = 2.0;

    public async Task<string?> EvaluateAsync(ContextRequest request, CancellationToken cancellation)
    {
        if (!request.RomanTypo || request.Candidates.Count < 2) return null;
        var (prompt, completions) = AndroidNazunaReview.Prose(request.Left, request.Right, request.Candidates.ToArray());
        var scores = await score(prompt, completions, cancellation).ConfigureAwait(false);
        if (scores == null || scores.Length != completions.Length) return null;

        var best = Enumerable.Range(1, scores.Length - 1).MaxBy(i => scores[i]);
        return scores[best] - scores[0] >= MinimumGain ? request.Candidates[best] : request.Candidates[0];
    }
}
