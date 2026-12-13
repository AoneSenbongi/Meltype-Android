// SPDX-License-Identifier: GPL-3.0-or-later
using Meltype.Composition;
namespace Meltype.AndroidCore;

public static class GodanCandidateScoring
{
    // Score reading and surface jointly under the SAME context; never compare
    // surface probabilities conditioned on different readings without their priors.
    public static string Prompt(ContextRequest request) =>
        (request.Left.Length == 0 ? "" : "\uEE02" + request.Left) +
        (request.Right.Length == 0 ? "" : "\uEE07" + request.Right) + "\uEE00";
    public static string Completion(ReadingCandidate candidate) =>
        ZenzCandidateRules.ToKatakana(candidate.Reading) + "\uEE01" + candidate.Text;

    public static IReadOnlyList<ReadingCandidate> Options(ContextRequest request) =>
        (request.ReadingCandidates ?? request.Candidates.Select(c => new ReadingCandidate(request.Reading,c)).ToArray())
        .Distinct().OrderBy(c=>c.Text,StringComparer.Ordinal).ThenBy(c=>c.Reading,StringComparer.Ordinal).ToArray();

    public static string? Best(IReadOnlyList<ReadingCandidate> options, IReadOnlyList<double> scores)
    {
        if (options.Count == 0 || scores.Count != options.Count || scores.Any(s=>!double.IsFinite(s))) return null;
        return options.Select((c,i)=>(Candidate:c, Score:scores[i]-c.EditCost))
            .OrderByDescending(c=>c.Score).ThenBy(c=>c.Candidate.EditCost)
            .ThenBy(c=>c.Candidate.Text,StringComparer.Ordinal).First().Candidate.Text;
    }
}
