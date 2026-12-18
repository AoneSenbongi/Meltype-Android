// SPDX-License-Identifier: GPL-3.0-or-later
namespace Meltype.Composition;

internal static class CounterNotation
{
    // Work on adjacent clauses without merging them. Keep the engine's spelling as a candidate.
    internal static string? Prefer(string reading, string text, string next, string after, string nextReading)
    {
        const string digits = "〇一二三四五六七八九";
        if (text.Length == 0 || !(digits.Contains(text[0]) || text[0] == '十' || text == "に" || char.IsAsciiDigit(text[0]))) return null;
        var end = 0;
        while (end < text.Length && (digits.Contains(text[end]) || text[end] == '十' || char.IsAsciiDigit(text[end]))) end++;
        if (text == "に" && reading == "に") end = 1;
        if (end == 0) return null;
        var suffix = text[end..] + next + after;
        if (suffix.Length == 0 || !"回階枚個本匹台人件冊杯箱着組問点秒分時".Contains(suffix[0])) return null;
        // 回す・回る and 回答 are not counters.
        if (suffix[0] is '回' or '階' && end == text.Length && !nextReading.StartsWith("かい", StringComparison.Ordinal)) return null;
        if (suffix.StartsWith("回す", StringComparison.Ordinal) || suffix.StartsWith("回る", StringComparison.Ordinal)) return null;
        if (suffix.Length > 1 && suffix[1] is >= '一' and <= '鿿' &&
            !(suffix.StartsWith("時間", StringComparison.Ordinal) || suffix.StartsWith("回目", StringComparison.Ordinal) ||
              suffix.StartsWith("回分", StringComparison.Ordinal) || suffix.StartsWith("階実行", StringComparison.Ordinal) || suffix.StartsWith("回実行", StringComparison.Ordinal) ||
              suffix.StartsWith("回試", StringComparison.Ordinal) || suffix.StartsWith("回繰", StringComparison.Ordinal))) return null;
        if (text == "に" && suffix[0] is not ('回' or '階')) return null;
        var numeral = text[..end];
        var number = numeral switch
        {
            "に" => "2",
            "十" => "10",
            [var n] when digits.Contains(n) => digits.IndexOf(n).ToString(),
            ['十', var n] when digits.IndexOf(n) > 0 => "1" + digits.IndexOf(n),
            [var n, '十'] when digits.IndexOf(n) > 0 => digits.IndexOf(n) + "0",
            [var n, '十', var m] when digits.IndexOf(n) > 0 && digits.IndexOf(m) > 0 => digits.IndexOf(n).ToString() + digits.IndexOf(m),
            _ when numeral.All(char.IsAsciiDigit) => numeral,
            _ => null
        };
        if (number is null) return null;
        var tail = text[end..];
        if (tail.Length > 0 && FloorOrCount(suffix) is char counter) tail = counter + tail[1..];
        return number + tail;
    }

    internal static char? FloorOrCount(string suffix)
    {
        if (suffix.Length < 2 || suffix[0] is not ('回' or '階')) return null;
        var verb = suffix[1..];
        if (verb.StartsWith("まで", StringComparison.Ordinal)) verb = verb[2..];
        if (verb.StartsWith("上が") || verb.StartsWith("下り") || verb.StartsWith("降り") || verb.StartsWith("上る")) return '階';
        if (verb.StartsWith("実行") || verb.StartsWith("試す") || verb.StartsWith("繰り返")) return '回';
        return null;
    }
}
