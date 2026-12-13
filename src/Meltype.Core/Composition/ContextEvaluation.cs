// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text.Json;

namespace Meltype.Composition;

/// <summary>A conversion target and its context. Candidates preserve English and protected spans.</summary>
public sealed record ReadingCandidate(string Reading, string Text, double EditCost = 0);

public sealed record ContextRequest(string Reading, string Left, string Right, IReadOnlyList<string> Candidates,
    bool RomanTypo = false, ModelNumberBoundary? ModelBoundary = null, bool KanaConversion = false, bool ReconvertAccepted = false, bool GodanRanking = false, IReadOnlyList<ReadingCandidate>? ReadingCandidates = null);

public interface IContextEvaluator
{
    Task<string?> EvaluateAsync(ContextRequest request, CancellationToken cancellation);
}

public interface IContextScorer
{
    Task<IReadOnlyList<double>?> ScoreAsync(ContextRequest request, IReadOnlyList<string> candidates, CancellationToken cancellation);
}

public static class ZenzCandidateRules
{
    public static bool AllowsCandidate(ContextRequest request, string candidate)
    {
        if (request.GodanRanking)
            return !request.RomanTypo && !request.KanaConversion && request.ModelBoundary is null &&
                request.Reading.Length is >= 2 and <= 32 && request.Reading.All(c => c is >= 'ぁ' and <= 'ゖ' or 'ー') &&
                (request.Left.Length > 0 || request.Right.Length > 0) && request.Candidates.Count is >= 2 and <= 64 &&
                request.Candidates.Contains(candidate, StringComparer.Ordinal) &&
                PreservesLiteralText(request.Candidates[0], candidate);
        if (request.ModelBoundary is { } boundary)
        {
            if (request.KanaConversion || request.RomanTypo || request.Reading.Length != 0 || !boundary.IsValid()) return false;
            var baseline = boundary.Model + boundary.KanaSuffix;
            var literal = boundary.Model + boundary.RawSuffix;
            return request.Candidates.SequenceEqual(new[] { baseline, literal }) &&
                (candidate == baseline || candidate == literal);
        }
        if (request.KanaConversion)
            return !request.RomanTypo && request.Candidates.Count==1 && request.Reading.Length is >0 and <=64 &&
                request.Reading.All(c=>c is >= 'ぁ' and <= 'ゖ' or 'ー') && candidate.Length is >0 and <=64 &&
                candidate.All(c=>!char.IsControl(c) && !char.IsWhiteSpace(c)) &&
                PreservesLiteralText(request.Candidates[0],candidate);
        if (!request.RomanTypo) return PreservesLiteralText(request.Candidates[0], candidate);
        static bool Japanese(char c) => c is >= 'ぁ' and <= 'ゖ' or >= 'ァ' and <= 'ヺ' or 'ー'
            or '々' or 'ゝ' or 'ゞ' or 'ヽ' or 'ヾ' or >= '\u3400' and <= '\u4DBF' or >= '\u4E00' and <= '\u9FFF';
        var original = request.Candidates[0];
        return original.Length is >= 4 and <= 64 && original.Any(char.IsAsciiLetterLower) &&
            original.All(c => char.IsAsciiLetterLower(c) || Japanese(c)) &&
            request.Reading.Length is > 0 and <= 64 && request.Reading.All(c => c is >= 'ぁ' and <= 'ゖ' or 'ー') &&
            (candidate == original || candidate.Length is > 0 and <= 64 && candidate.All(Japanese));
    }
    /// <summary>Spelling changes may affect Japanese letters, never literal tokens, numbers or punctuation.</summary>
    public static bool PreservesLiteralText(string baseline, string candidate)
    {
        static string Literal(string value) => string.Concat(value.Where(c =>
            !(c is >= 'ぁ' and <= 'ゖ' or >= 'ァ' and <= 'ヺ' or '々' or 'ゝ' or 'ゞ' or 'ヽ' or 'ヾ' or >= '\u3400' and <= '\u4DBF' or >= '\u4E00' and <= '\u9FFF')));
        return Literal(baseline) == Literal(candidate);
    }
    public static string LiteralPrefix(ContextRequest request)
    {
        if (request.KanaConversion || request.Candidates.Count == 0) return "";
        var first = request.Candidates[0];
        var length = 0;
        while (length < first.Length && first[length] < 128 &&
            request.Candidates.All(c => c.Length > length && c[length] == first[length])) length++;
        return first[..length];
    }

    public static string ToKatakana(string reading) => Meltype.Libraries.Chars.KanaChars.ToKatakana(reading);

    public static string Prompt(ContextRequest request) =>
        (request.Left.Length == 0 ? (request.KanaConversion ? "\uEE02。" : "") : "\uEE02" + request.Left[^Math.Min(256, request.Left.Length)..]) +
        (request.Right.Length == 0 ? "" : "\uEE07" + request.Right[..Math.Min(128, request.Right.Length)]) +
        "\uEE00" + ToKatakana(request.Reading) + "\uEE01" + LiteralPrefix(request);

    public static string Grammar(ContextRequest request) => "root ::= " + string.Join(" | ", request.Candidates.Distinct(StringComparer.Ordinal)
        .Select(s => JsonSerializer.Serialize(s[LiteralPrefix(request).Length..], new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping })));

}
