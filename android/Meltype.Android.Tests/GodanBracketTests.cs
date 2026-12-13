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
            using var fixture = new SessionFixture();
            var session = fixture.Session;
            session.SetQwerty(false);
            session.SetPreferences(new() { LearningEnabled = false, FullWidthParentheses = true, CursorIntoBrackets = inside });
            var key = GodanKeyboard.Rows.SelectMany(r => r).Single(k => k?.Label == (quotes ? "W" : "Y"))!;
            session.GodanInput(key, GodanDirection.Left);
            var expected = quotes ? "「」" : "（）";
            if (!session.ChoosingBrackets || session.View?.Text != expected) throw new Exception("GODAN bracket pair preview missing");
            session.Key(0x0D);
            if (fixture.Edits.Last().Text != expected || fixture.Edits.Last().CaretBack != (inside ? 1 : 0)) throw new Exception("GODAN bracket pair/cursor policy differs from QWERTY");
        }
        foreach (var (key, symbol) in new[] { ("Y", ";"), ("W", "\\") })
        {
            using var fixture = new SessionFixture();
            var session = fixture.Session;
            session.SetQwerty(false);
            session.SetEnglish(true);
            session.GodanInput(GodanKeyboard.Rows.SelectMany(r => r).Single(k => k?.Label == key)!, GodanDirection.Right);
            if (fixture.Text != symbol) throw new Exception("Freed GODAN bracket direction has wrong symbol");
        }
        Console.WriteLine("PASS: GODAN bracket pairs share QWERTY selection, confirmation, cursor placement and freed symbols");
    }
}
