// SPDX-License-Identifier: GPL-3.0-or-later
using Meltype.AndroidCore;
using Meltype.Composition;
using Meltype.Config;

internal static class GodanSettingsTests
{
    public static void Run()
    {
        var key = GodanKeyboard.Rows[3][2]!;
        foreach (var comma in new[] { "、", "，", "," })
        foreach (var period in new[] { "。", "．", "." })
        {
            var p = new InputPreferences { Comma = comma, Period = period };
            var display = GodanKeyboard.WithPunctuation(key, p);
            if (display.Down?.Label != comma || display.Left?.Label != period)
                throw new Exception("GODAN punctuation hints ignore settings");
            foreach (var (direction, expected) in new[] { (GodanDirection.Down, comma), (GodanDirection.Left, period) })
            {
                using var fixture = new SessionFixture();
                var s = fixture.Session;
                s.SetQwerty(false);
                s.SetPreferences(p with { LearningEnabled = false });
                s.GodanInput(display, direction);
                if (s.View?.Text != expected) throw new Exception("GODAN punctuation settings ignored: " + s.View?.Text);
                s.GodanInput(display, direction); s.GodanInput(display, direction);
                var typedMark = direction == GodanDirection.Down ? ',' : '.';
                if (s.View?.Text != (typedMark == ',' ? "…" : "..."))
                    throw new Exception("Repeated GODAN punctuation changed the raw marks: " + s.View?.Text);
                s.Key(0x08);
                if (s.RawInput != new string(typedMark, 2)) throw new Exception("Repeated punctuation deletion lost characters");
            }
        }
        using (var f = new SessionFixture())
        {
            foreach (var c in "ka,,,") f.Session.Character(c);
            if (f.Text != "か…" || !f.Session.Key(13) || f.Text != "か…") throw new Exception("QWERTY triple comma: " + f.Text);
        }
        using (var f = new SessionFixture())
        {
            f.Session.SetQwerty(false);
            for (var i = 0; i < 3; i++) f.Session.Kana12Input(Kana12Keyboard.Rows[3][2]!, GodanDirection.Tap);
            if (f.Text != "…") throw new Exception("Kana12 triple comma: " + f.Text);
        }
        var preferences = new InputPreferences { Comma = "、", Period = "。" };
        using var mixedFixture = new SessionFixture();
        var mixed = mixedFixture.Session;
        mixed.SetQwerty(false);
        mixed.SetPreferences(preferences with { LearningEnabled = false });
        mixed.GodanInput(key, GodanDirection.Down); mixed.GodanInput(key, GodanDirection.Left); mixed.GodanInput(key, GodanDirection.Down);
        if (mixed.RawInput != ",.,") throw new Exception("Mixed punctuation triple differs from normal Meltype");
        using var englishFixture = new SessionFixture();
        var english = englishFixture.Session;
        english.SetQwerty(false);
        english.SetPreferences(preferences with { LearningEnabled = false });
        english.SetEnglish(true); english.GodanInput(key, GodanDirection.Down); english.GodanInput(key, GodanDirection.Left);
        if (englishFixture.Text != ",.") throw new Exception("English punctuation was made Japanese");
        var reads = 0;
        using var readOnlyFixture = new SessionFixture(clipboard: () => { reads++; return "GODAN-clipboard"; });
        var readonlySession = readOnlyFixture.Session;
        readonlySession.SetQwerty(false);
        readonlySession.SetPreferences(new() { LearningEnabled = false, ClipboardCandidates = true });
        foreach (var c in "pe-suto") readonlySession.Character(c);
        if (reads != 0) throw new Exception("Clipboard read before explicit conversion");
        readonlySession.Key(0x20);
        if (reads != 1 || readonlySession.View?.Candidates.Contains("GODAN-clipboard") != true)
            throw new Exception("Read-only clipboard candidates were blocked with learning");
        using var namesFixture = new SessionFixture();
        var names = namesFixture.Session;
        names.SetQwerty(false);
        names.SetPreferences(new() { LearningEnabled = false, Predictions = true, EnglishNamePredictions = true });
        foreach (var c in "shaomi") names.Character(c);
        if (names.View?.Predictions?.Contains("Xiaomi") != true) throw new Exception("Read-only name predictions absent");
        names.Commit();
        if (Directory.EnumerateFiles(namesFixture.DirectoryPath, "*history*", SearchOption.AllDirectories).Any()) throw new Exception("Read-only predictions persisted learning files");
        Console.WriteLine("PASS: GODAN punctuation choices, hints, triple/mixed ellipsis, deletion and direct English");
    }
}
