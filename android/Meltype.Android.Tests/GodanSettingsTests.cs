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
                var s = new AndroidInputSession(new Plain(), _ => [], (_, _, _) => { }, () => p,
                    learningAllowed: false, enableTypoCorrection: false, godanInput: true);
                s.GodanInput(display, direction);
                if (s.View?.Text != expected) throw new Exception("GODAN punctuation settings ignored: " + s.View?.Text);
                s.GodanInput(display, direction); s.GodanInput(display, direction);
                if (s.View?.Text != "...") throw new Exception("Triple GODAN punctuation did not form ellipsis: " + s.View?.Text);
                s.Key(0x08);
                if (s.View?.Text != "..") throw new Exception("Ellipsis deletion lost characters");
            }
        }
        var preferences = new InputPreferences { Comma = "、", Period = "。" };
        var mixed = new AndroidInputSession(new Plain(), _ => [], (_, _, _) => { }, () => preferences,
            learningAllowed: false, enableTypoCorrection: false, godanInput: true);
        mixed.GodanInput(key, GodanDirection.Down); mixed.GodanInput(key, GodanDirection.Left); mixed.GodanInput(key, GodanDirection.Down);
        if (mixed.View?.Text != "...") throw new Exception("Mixed punctuation triple differs from normal Meltype");
        string committed = "";
        var english = new AndroidInputSession(new Plain(), _ => [], (op, text, _) => { if (op == 1) committed += text; }, () => preferences,
            learningAllowed: false, enableTypoCorrection: false, godanInput: true);
        english.SetEnglish(true); english.GodanInput(key, GodanDirection.Down); english.GodanInput(key, GodanDirection.Left);
        if (committed != ",.") throw new Exception("English punctuation was made Japanese");
        var reads = 0;
        var readonlySession = new AndroidInputSession(new Plain(), _ => [], (_, _, _) => { },
            () => new InputPreferences { ClipboardCandidates = true }, learningAllowed: false,
            clipboard: () => { reads++; return "GODAN-clipboard"; }, enableTypoCorrection: false, godanInput: true, allowReadOnlyFeatures: true);
        foreach (var c in "pe-suto") readonlySession.Character(c);
        if (reads != 0) throw new Exception("Clipboard read before explicit conversion");
        readonlySession.Key(0x20);
        if (reads != 1 || readonlySession.View?.Candidates.Contains("GODAN-clipboard") != true)
            throw new Exception("Read-only clipboard candidates were blocked with learning");
        var statePath = Path.Combine(Path.GetTempPath(), "godan-readonly-" + Guid.NewGuid().ToString("N"));
        var names = new AndroidInputSession(new Plain(), _ => [], (_, _, _) => { },
            () => new InputPreferences { Predictions = true, EnglishNamePredictions = true }, learningAllowed: false,
            stateDirectory: statePath, enableTypoCorrection: false, godanInput: true, allowReadOnlyFeatures: true);
        foreach (var c in "shaomi") names.Character(c);
        if (names.View?.Predictions?.Contains("Xiaomi") != true) throw new Exception("Read-only name predictions absent");
        names.Commit();
        if (Directory.Exists(statePath)) throw new Exception("Read-only predictions persisted learning files");
        Console.WriteLine("PASS: GODAN punctuation choices, hints, triple/mixed ellipsis, deletion and direct English");
    }
    private sealed class Plain : IKanjiConverter
    {
        public string? Convert(string reading) => reading;
        public IReadOnlyList<ConversionClause>? ConvertClauses(string reading, string? context = null) => [new(reading, reading)];
    }
}
