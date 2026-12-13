// SPDX-License-Identifier: GPL-3.0-or-later
using Meltype.Detection;

namespace Meltype.Composition;

internal static class ModelNumberSpans
{
    internal static IReadOnlyList<ProtectedSpan> AddTo(IReadOnlyList<ProtectedSpan> existing,
        IReadOnlyList<CompositionUnit> units, string pending)
    {
        if (!units.Any(Digit)) return existing;
        var input = units.Concat(pending.Select(c => new CompositionUnit(c.ToString(), c.ToString()))).ToArray();
        var offsets = new int[input.Length + 1];
        for (var index = 0; index < input.Length; index++) offsets[index + 1] = offsets[index] + input[index].Raw.Length;
        var result = existing.ToList();
        for (var start = 0; start < input.Length; start++)
        {
            if (!Letters(input[start])) continue;
            var end = End(input, start);
            if (end <= start) continue;
            var rawStart = offsets[start];
            var rawEnd = offsets[end];
            // swo のようなローマ字単位では末尾の英字と助詞「を」が同じ単位に入る。
            if (IsAlternating(input, start, end) && end < input.Length && input[end].Raw is [var tail, 'w', 'o'] &&
                char.IsAsciiLetter(tail) && !"aeiouAEIOU".Contains(tail))
                rawEnd++;
            if (!existing.Any(span => span.Start < rawEnd && span.End > rawStart))
                result.Add(new ProtectedSpan(rawStart, rawEnd - rawStart, ProtectedKind.ModelNumber));
            start = end - 1;
        }
        return result.OrderBy(span => span.Start).ToArray();
    }

    private static int End(CompositionUnit[] units, int start)
    {
        var end = start;
        var groups = 0;
        while (end < units.Length)
        {
            var afterLetters = end;
            var letters = 0;
            while (afterLetters < units.Length && Letters(units[afterLetters]))
            {
                letters += units[afterLetters++].Raw.Length;
                if (letters > 2) break;
            }
            if (letters is < 1 or > 2 || afterLetters == units.Length || !Digit(units[afterLetters])) break;
            end = afterLetters + 1;
            while (end < units.Length && Digit(units[end])) end++;
            groups++;
        }

        if (groups >= 2)
        {
            while (end < units.Length && units[end].Raw.Length == 1 && Letters(units[end]) && units[end].Raw == units[end].Kana)
                end++;
            return end;
        }

        if (groups != 1 || units[start].Raw.Length != 1 || !Digit(units[start + 1]) ||
            start > 0 && units[start - 1].Raw.Any(char.IsAsciiLetterOrDigit)) return -1;

        // i18n、h2o などの略語は、数字の後ろの単独の英字まで保護する。
        if (end < units.Length && units[end].Raw.Length == 1 && Letters(units[end]) &&
            (end + 1 == units.Length || !Letters(units[end + 1])))
            end++;
        return end;
    }

    private static bool IsAlternating(CompositionUnit[] units, int start, int end)
    {
        var groups = 0;
        for (var i = start + 1; i < end; i++)
            if (Digit(units[i]) && !Digit(units[i - 1]) && ++groups == 2) return true;
        return false;
    }

    private static bool Letters(CompositionUnit unit) => unit.Raw.Length > 0 && unit.Raw.All(char.IsAsciiLetter);
    private static bool Digit(CompositionUnit unit) => unit.Raw is [var digit] && char.IsAsciiDigit(digit);
}
