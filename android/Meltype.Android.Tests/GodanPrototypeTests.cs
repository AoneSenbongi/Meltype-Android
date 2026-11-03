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
            var small = new AndroidInputSession(new Plain(), _ => [], (_, _, _) => { }, learningAllowed: false, enableTypoCorrection: false);
            foreach (var c in roman) small.Character(c);
            if (small.View?.Text != kana) throw new Exception("Small kana input failed: " + roman + " = " + small.View?.Text);
        }
        foreach (var (letter, kana) in new[] { ("A", "ぁ"), ("I", "ぃ"), ("U", "ぅ"), ("E", "ぇ"), ("O", "ぉ") })
        {
            var action = GodanKeyboard.Rows.SelectMany(r => r).Single(k => k?.Label == letter)!.Right!;
            var small = new AndroidInputSession(new Plain(), _ => [], (_, _, _) => { }, learningAllowed: false, enableTypoCorrection: false);
            small.GodanShortcut(action.Input);
            if (small.View?.Text != kana) throw new Exception("Small kana shortcut failed: " + letter + " = " + small.View?.Text);
        }
        foreach (var (raw, shortcut, kana) in new[] { ("k", "xa", "きゃ"), ("y", "xa", "ゃ"), ("y", "xu", "ゅ"), ("y", "xo", "ょ"), ("w", "xa", "ゎ"), ("xt", "xu", "っ"), ("xk", "xa", "ゕ"), ("xk", "xe", "ゖ"), ("ky", "xu", "きゅ"), ("k", "xi", "きぃ") })
        {
            var small = new AndroidInputSession(new Plain(), _ => [], (_, _, _) => { }, learningAllowed: false, enableTypoCorrection: false);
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
            string Run(bool enabled)
            {
                var output = "";
                var session = new AndroidInputSession(new Plain(), _ => [],
                    (op, text, _) => { if (op == 1) output += text; },
                    () => new InputPreferences { LearningEnabled = true },
                    learningAllowed: false, enableTypoCorrection: enabled);
                foreach (var c in raw) session.Character(c);
                session.Commit();
                if (session.ContextEvaluationPending) throw new Exception("Prototype scheduled correction");
                return output;
            }
            var actual = Run(false);
            if (raw == "arigatpu" && actual == "ありがとう") throw new Exception("Prototype corrected a typo");
            if (raw == "chinamoni" && actual == "ちなみに") throw new Exception("Prototype corrected a vowel");
            if (raw is "github" or "a7f1s" && actual != raw) throw new Exception("Prototype changed English/model: " + actual);
        }
        var document = "";
        var japanese = new AndroidInputSession(new Plain(), _ => [],
            (op, text, _) => { if (op == 1) document += text; }, learningAllowed: false, enableTypoCorrection: false);
        foreach (var c in "nihongo") japanese.Character(c);
        if (japanese.View?.Text != "日本語") throw new Exception("Prototype lost live conversion");
        japanese.Commit();
        japanese.SetEnglish(true);
        foreach (var c in "Hello") japanese.Character(c);
        if (document != "日本語Hello") throw new Exception("Prototype lost explicit English/case: " + document);
        Console.WriteLine("PASS: GODAN prototype retains live conversion and English without typo correction");
    }
    private sealed class Plain : IKanjiConverter
    {
        public string? Convert(string reading) => reading == "にほんご" ? "日本語" : reading;
        public IReadOnlyList<ConversionClause>? ConvertClauses(string reading, string? context = null) =>
            [new(reading, Convert(reading)!)];
    }
}
