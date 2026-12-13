// SPDX-License-Identifier: GPL-3.0-or-later
using Meltype.AndroidCore;
using Meltype.Composition;
using Meltype.Config;

internal static class GodanPrototypeTests
{
    public static void Run()
    {
        foreach (var (roman, kana) in new[] { ("xtu", "っ"), ("xya", "ゃ"), ("xi", "ぃ"), ("xyu", "ゅ"), ("xe", "ぇ"), ("xyo", "ょ") })
        {
            using var fixture = new SessionFixture();
            var small = fixture.Session;
            foreach (var c in roman) small.Character(c);
            if (small.View?.Text != kana) throw new Exception("Small kana input failed: " + roman + " = " + small.View?.Text);
        }
        foreach (var (letter, kana) in new[] { ("A", "ぁ"), ("I", "ぃ"), ("U", "ぅ"), ("E", "ぇ"), ("O", "ぉ") })
        {
            var action = GodanKeyboard.Rows.SelectMany(r => r).Single(k => k?.Label == letter)!.Right!;
            using var fixture = new SessionFixture();
            var small = fixture.Session;
            small.GodanShortcut(action.Input);
            if (small.View?.Text != kana) throw new Exception("Small kana shortcut failed: " + letter + " = " + small.View?.Text);
        }
        foreach (var (raw, shortcut, kana) in new[] { ("k", "xa", "きゃ"), ("y", "xa", "ゃ"), ("y", "xu", "ゅ"), ("y", "xo", "ょ"), ("w", "xa", "ゎ"), ("xt", "xu", "っ"), ("xk", "xa", "ゕ"), ("xk", "xe", "ゖ"), ("ky", "xu", "きゅ"), ("k", "xi", "きぃ") })
        {
            using var fixture = new SessionFixture();
            var small = fixture.Session;
            foreach (var c in raw) small.Character(c);
            small.GodanShortcut(shortcut);
            if (small.View?.Text != kana) throw new Exception("Pending consonant shortcut failed: " + raw + " + " + shortcut + " = " + small.View?.Text);
        }
        Console.WriteLine("PASS: x-prefixed small kana typing and vowel shortcuts preserve pending consonants");
        foreach (var (x, y, expected) in new (float, float, GodanDirection?)[]
        {
            (0, 0, null), (31, 0, null), (32, 32, null),
            (33, 0, GodanDirection.Right), (-33, 0, GodanDirection.Left),
            (0, -33, GodanDirection.Up), (0, 33, GodanDirection.Down),
            (40, 40, GodanDirection.Right), (39, 40, GodanDirection.Down)
        })
            if (GodanKeyboard.FlickDirection(x, y, 32) != expected)
                throw new Exception($"Wrong GODAN direction at {x}/{y}");
        if (GodanKeyboard.Rows[0][1]!.Action(GodanDirection.Left) != null ||
            GodanKeyboard.Rows[3][0]!.Action(GodanDirection.Down) != null)
            throw new Exception("Unassigned GODAN flick must not type its base letter");
        if (GodanKeyboard.Rows[3][1]!.Right?.Input != "・")
            throw new Exception("GODAN N right must insert the Gboard middle dot");
        Console.WriteLine("PASS: GODAN direction dead zone, threshold, axes, tie and unassigned actions");
        foreach (var raw in new[] { "arigatpu", "chinamoni", "github", "a7f1s" })
        {
            using var fixture = new SessionFixture();
            var session = fixture.Session;
            session.SetQwerty(false);
            session.SetPreferences(new() { LearningEnabled = false, LocalZenz = false });
            foreach (var c in raw) session.Character(c);
            session.Commit();
            var actual = fixture.Text;
            if (raw == "arigatpu" && actual == "ありがとう") throw new Exception("Prototype corrected a typo");
            if (raw == "chinamoni" && actual == "ちなみに") throw new Exception("Prototype corrected a vowel");
            if (raw == "github" && actual != "GitHub" || raw == "a7f1s" && actual != raw) throw new Exception("Prototype changed English/model: " + actual);
        }
        using var japaneseFixture = new SessionFixture(MozcCandidateTests.SingleClause("にほんご", "日本語"));
        var japanese = japaneseFixture.Session;
        japanese.SetQwerty(false);
        foreach (var c in "nihongo") japanese.GodanShortcut(c.ToString());
        if (!japaneseFixture.WaitFor(() => japanese.View?.Text == "日本語"))
            throw new Exception("Prototype lost live conversion");
        japanese.Commit();
        japanese.SetEnglish(true);
        japanese.GodanShortcut("Hello");
        if (japaneseFixture.Text != "日本語Hello")
            throw new Exception("Prototype lost explicit English/case: " + japaneseFixture.Text);
        Console.WriteLine("PASS: GODAN prototype retains live conversion and English without typo correction");
    }
}
