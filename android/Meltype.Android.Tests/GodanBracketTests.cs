// SPDX-License-Identifier: GPL-3.0-or-later
using Meltype.AndroidCore;
using Meltype.Composition;
using Meltype.Config;

internal static class GodanBracketTests
{
    public static void Run()
    {
        foreach (var inside in new[] { false, true })
        foreach (var quotes in new[] { false, true })
        {
            var output = new List<(int Op, string Text)>();
            var session = new AndroidInputSession(new Plain(), _ => [], (op, text, _) => output.Add((op, text)),
                () => new InputPreferences { FullWidthParentheses = true, CursorIntoBrackets = inside },
                learningAllowed: false, enableTypoCorrection: false, godanInput: true);
            var key = GodanKeyboard.Rows.SelectMany(r => r).Single(k => k?.Label == (quotes ? "W" : "Y"))!;
            session.GodanInput(key, GodanDirection.Left);
            var expected = quotes ? "「」" : "（）";
            if (!session.ChoosingBrackets || session.View?.Text != expected) throw new Exception("GODAN bracket pair preview missing");
            session.Key(0x0D);
            if (output.Last() != (inside ? 7 : 1, expected)) throw new Exception("GODAN bracket pair/cursor policy differs from QWERTY");
        }
        foreach (var (key, symbol) in new[] { ("Y", ";"), ("W", "\\") })
        {
            string text = "";
            var session = new AndroidInputSession(new Plain(), _ => [], (op, value, _) => { if (op == 1) text += value; },
                learningAllowed: false, enableTypoCorrection: false, godanInput: true);
            session.SetEnglish(true);
            session.GodanInput(GodanKeyboard.Rows.SelectMany(r => r).Single(k => k?.Label == key)!, GodanDirection.Right);
            if (text != symbol) throw new Exception("Freed GODAN bracket direction has wrong symbol");
        }
        Console.WriteLine("PASS: GODAN bracket pairs share QWERTY selection, confirmation, cursor placement and freed symbols");
    }
    private sealed class Plain : IKanjiConverter
    {
        public string? Convert(string reading) => reading;
        public IReadOnlyList<ConversionClause>? ConvertClauses(string reading, string? context = null) => [new(reading, reading)];
    }
}
