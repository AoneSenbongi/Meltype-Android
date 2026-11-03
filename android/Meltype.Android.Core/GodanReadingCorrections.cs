// SPDX-License-Identifier: GPL-3.0-or-later
using Meltype.Composition;
using Meltype.Detection;

namespace Meltype.AndroidCore;

// Reading alternatives only. Never rewrites the input or learns from a proposal.
public static class GodanReadingCorrections
{
    private static readonly string[] VowelRows = [
        "あいうえお", "かきくけこ", "さしすせそ", "たちつてと", "なにぬねの", "はひふへほ", "まみむめも",
        "やゆよ", "らりるれろ", "わを", "がぎぐげご", "ざじずぜぞ", "だぢづでど", "ばびぶべぼ", "ぱぴぷぺぽ",
        "ぁぃぅぇぉ", "ゃゅょ"
    ];
    // Reuse only the existing vocabulary/inflection check, not QWERTY edit rules.
    private static readonly Lazy<RomajiTypoCorrector> Vocabulary = new(() => RomajiTypoCorrector.Load(new RomajiDetector()));

    public static IReadOnlyList<string> Alternatives(string reading)
    {
        if (reading.Length is < 2 or > 32 || reading.Any(c => c is not (>= 'ぁ' and <= 'ゖ' or 'ー'))) return [];
        var results = new List<string>();
        for (var i = 0; i < reading.Length; i++)
        {
            var c = reading[i];
            // In きゃ etc. the vowel is on the small kana; keep the consonant-bearing kana.
            if (i + 1 == reading.Length || reading[i + 1] is not ('ゃ' or 'ゅ' or 'ょ'))
                foreach (var row in VowelRows.Where(row => row.Contains(c)))
                    foreach (var replacement in row)
                        if (replacement != c) Add(replacement);
            if (KanaDetector.Combine(c, '゛') is { } voiced) Add(voiced);
            if (KanaDetector.Combine(c, '゜') is { } semiVoiced) Add(semiVoiced);

            void Add(char replacement)
            {
                var alternative = reading[..i] + replacement + reading[(i + 1)..];
                if (!results.Contains(alternative)) results.Add(alternative);
            }
        }
        return results;
    }

    public static IReadOnlyList<string> Candidates(string reading, Func<string, IReadOnlyList<string>> convert,
        CandidateDictionary dictionary, AndroidUserDictionary? userDictionary = null)
        => DetailedCandidates(reading, convert, dictionary, userDictionary).Select(c => c.Text).Distinct().ToArray();

    public static IReadOnlyList<ReadingCandidate> DetailedCandidates(string reading, Func<string, IReadOnlyList<string>> convert,
        CandidateDictionary dictionary, AndroidUserDictionary? userDictionary = null)
    {
        var result = new List<ReadingCandidate>();
        foreach (var alternative in Alternatives(reading))
        {
            var manual = userDictionary?.Lookup(alternative) ?? [];
            var builtIn = dictionary.LookupWords(alternative);
            if (manual.Count == 0 && builtIn.Count == 0 && !Vocabulary.Value.IsKnownReading(alternative)) continue;
            foreach (var word in manual.Concat(convert(alternative)).Concat(builtIn)
                .Where(w => !string.IsNullOrWhiteSpace(w) && !w.Any(char.IsControl)).Distinct().Take(2))
                result.Add(new(alternative, word, 1.5));
        }
        return result;
    }
}
