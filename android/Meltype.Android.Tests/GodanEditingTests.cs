// SPDX-License-Identifier: GPL-3.0-or-later
using Meltype.AndroidCore;
using Meltype.Composition;

internal static class GodanEditingTests
{
    public static void Run()
    {
        foreach (var (roman, large, small) in new[] { ("tu", "つ", "っ"), ("tsu", "つ", "っ"), ("u", "う", "ぅ"), ("ya", "や", "ゃ") })
        {
            var test = new AndroidInputSession(new Plain(), _ => [], (_, _, _) => { }, learningAllowed: false, enableTypoCorrection: false, godanInput: true);
            foreach (var c in roman) test.Character(c);
            if (!test.CycleKanaVariant() || test.GodanState!.Current.Reading != small)
                throw new Exception("Size key must prefer small kana: " + roman + " = " + test.GodanState?.Current.Reading);
            if (!test.CycleKanaVariant() || test.GodanState.Current.Reading != large)
                throw new Exception("Size key must restore large kana: " + roman);
            test.CycleKanaVariant(); test.Key(0x08);
            if (test.GodanState.Current.Reading != "") throw new Exception("Small kana deletion failed");
        }
        AndroidInputSession New() => new(new Plain(), _ => [], (_, _, _) => { },
            learningAllowed: false, enableTypoCorrection: false, godanInput: true);
        static void Input(AndroidInputSession s, string key, GodanDirection direction = GodanDirection.Tap) =>
            s.GodanInput(GodanKeyboard.Rows.SelectMany(r => r).Single(k => k?.Label == key)!, direction);
        static void Equal(string expected, string actual)
        { if (expected != actual) throw new Exception($"GODAN edit: expected {expected}, actual {actual}"); }

        var s = New(); Input(s, "K"); Input(s, "A", GodanDirection.Right);
        Equal("きゃ", s.GodanState!.Current.Reading);
        if (s.GodanState.Edits.Count != 2 || s.GodanState.Edits[1].Stroke is not { Key: "A", Direction: GodanDirection.Right })
            throw new Exception("Physical GODAN stroke was replaced by synthetic x/y keys");
        Equal("xa", s.GodanState.Edits[1].Stroke!.Action.Input);
        s.Key(0x08); Equal("き", s.GodanState.Current.Reading);
        Equal("きゃ", s.GodanState.Edits[^1].Before.Reading);
        Input(s, "U", GodanDirection.Right); Equal("きぅ", s.GodanState.Current.Reading);
        s.Key(0x08); Input(s, "Y"); Input(s, "U", GodanDirection.Right); Equal("きゅ", s.GodanState.Current.Reading);
        s.Commit(); Equal("", s.GodanState.Current.Reading);
        if (s.GodanState.Edits.Count != 0) throw new Exception("Committed strokes retained");

        var typed = New(); Input(typed, "Y"); Input(typed, "A");
        var shortcut = New(); Input(shortcut, "Y"); Input(shortcut, "A", GodanDirection.Right);
        Equal("や", typed.GodanState!.Current.Reading); Equal("ゃ", shortcut.GodanState!.Current.Reading);
        shortcut.Key(0x08); Input(shortcut, "A"); Equal("あ", shortcut.GodanState.Current.Reading);
        var normalSmall = New(); Input(normalSmall, "Y", GodanDirection.Up); Input(normalSmall, "Y"); Input(normalSmall, "A");
        Equal("ゃ", normalSmall.GodanState!.Current.Reading);
        if (normalSmall.GodanState.Edits.Count != 3 || shortcut.GodanState.Edits[1].Stroke!.Direction != GodanDirection.Right)
            throw new Exception("Equivalent readings lost distinct gesture sequences");

        foreach (var (prefix, right, reading) in new[] { ("k", "A", "きゃ"), ("ky", "U", "きゅ"), ("xt", "U", "っ"), ("xk", "A", "ゕ") })
        {
            s = New(); foreach (var c in prefix) s.Character(c); Input(s, right, GodanDirection.Right);
            Equal(reading, s.GodanState!.Current.Reading);
            s.Key(0x08); Equal(reading.Length > 1 ? reading[..^1] : "", s.GodanState.Current.Reading);
            Input(s, "K"); s.Key(0x08); Equal(reading.Length > 1 ? reading[..^1] : "", s.GodanState.Current.Reading);
        }
        s = New(); Input(s, "H"); Input(s, "A"); s.ApplyDakuten(false);
        Equal("ば", s.GodanState!.Current.Reading); s.Key(0x08); Equal("", s.GodanState.Current.Reading);
        Input(s, "K"); Input(s, "A"); s.ToggleSmallLast();
        Equal("ゕ", s.GodanState.Current.Reading); Input(s, "K"); Input(s, "A", GodanDirection.Right);
        Equal("ゕきゃ", s.GodanState.Current.Reading); // Prior modifier markers must not break the next shortcut.
        s.Reset(); if (s.GodanState.Edits.Count != 0) throw new Exception("Reset retained strokes");
        Input(s, "K"); s.SetEnglish(true);
        if (s.GodanState.Edits.Count != 0) throw new Exception("Mode change retained strokes");
        Input(s, "A"); if (s.GodanState.Edits.Count != 0) throw new Exception("Direct English retained composition strokes");
        s.SetEnglish(false); Input(s, "K"); Input(s, "A"); s.Key(0x1B);
        if (s.GodanState.Edits.Count != 0) throw new Exception("Cancel retained strokes");

        var legacy = new AndroidInputSession(new Plain(), _ => [], (_, _, _) => { }, learningAllowed: false, enableTypoCorrection: false);
        foreach (var c in "kya") legacy.Character(c); legacy.Key(0x08);
        if (!string.IsNullOrEmpty(legacy.View?.Text)) throw new Exception("Changed non-GODAN deletion");
        s = new(new Clauses(), _ => [], (_, _, _) => { }, learningAllowed: false, enableTypoCorrection: false, godanInput: true);
        foreach (var c in "warewarehautyuujinda") s.Character(c);
        Equal("われわれはうちゅうじんだ", s.GodanState!.Current.Reading);
        s.Space(false); s.SelectPosition(1); s.Select(0);
        Equal("うちゅうじんだ", s.GodanState.Current.Reading);
        if (s.GodanState.Edits.Count == 0) throw new Exception("Partial commit discarded remaining composition history");
        s.Key(0x08); Equal("うちゅうじんだ", s.GodanState.Current.Reading); // Cancel explicit conversion first.
        s.Key(0x08); Equal("うちゅうじん", s.GodanState.Current.Reading);
        s.Reset();
        foreach (var c in "https://example.com") s.Character(c);
        s.Key(0x08); Equal("https://example.co", s.GodanState.Current.Raw);
        Console.WriteLine("PASS: GODAN physical strokes, readings, character deletion, retyping, modifiers and lifecycle isolation");
    }
    private sealed class Plain : IKanjiConverter
    {
        public string? Convert(string reading) => reading;
        public IReadOnlyList<ConversionClause>? ConvertClauses(string reading, string? context = null) => [new(reading, reading)];
    }
    private sealed class Clauses : IKanjiConverter
    {
        public string? Convert(string reading) => reading;
        public IReadOnlyList<ConversionClause>? ConvertClauses(string reading, string? context = null) =>
            reading == "われわれはうちゅうじんだ" ? [new("われわれは", "我々は"), new("うちゅうじんだ", "宇宙人だ")] : [new(reading, reading)];
    }
}
