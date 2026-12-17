// SPDX-License-Identifier: GPL-3.0-or-later
using Meltype.AndroidCore;

internal static class ClauseEditingTests
{
    public static void SingleKana()
    {
        using var f = new SessionFixture(MozcCandidateTests.SingleClause("か", "蚊", "科"));
        var s = f.Session;
        s.Kana12Input(Kana12Keyboard.Rows[0][1]!, GodanDirection.Tap);
        if (!f.WaitFor(() => s.View?.Predictions?.Contains("科") == true) || f.Text != "か")
            throw new Exception($"Single kana: {f.Text}, {string.Join(",", s.View?.Predictions ?? [])}");
        var i = s.View!.Predictions!.ToList().IndexOf("科");
        s.SelectPrediction(i, "科", "か");
        if (f.Text != "科" || s.View != null) throw new Exception("Single-kana tap did not commit");

        using var roman = new SessionFixture(MozcCandidateTests.SingleClause("か", "蚊", "科"));
        roman.Session.Character('k');
        if (roman.Session.View?.Predictions?.Contains("科") == true) throw new Exception("Incomplete consonant converted");
        roman.Session.Character('a');
        if (!roman.WaitFor(() => roman.Session.View?.Predictions?.Contains("蚊") == true) || roman.Text != "か")
            throw new Exception("Missing romanized single-kana candidates");
        roman.Session.Key(0x0d);
        if (roman.Text != "か") throw new Exception("Single kana converted without selection");
    }

    public static void Arrows()
    {
        using var f = new SessionFixture(MozcCandidateTests.TwoClauses);
        var s = f.Session;
        foreach (var c in "nihongogaku") s.Character(c);
        if (!f.WaitFor(() => f.Text == "日本語学")) throw new Exception("Live conversion missing");
        s.Key(0x25);
        if (s.View?.Clauses?.Count != 2 || s.View.SelectedClause != 0)
            throw new Exception($"First left: {s.View?.SelectedClause} / {string.Join("|",s.View?.Clauses ?? [])}");
        s.Key(0x27);
        if (s.View?.SelectedClause != 1) throw new Exception("Right failed");

        using var atok = new SessionFixture(MozcCandidateTests.TwoClauses);
        atok.Session.SetPreferences(new() { AtokConversionKeys = true, LearningEnabled = false });
        foreach (var c in "nihongogaku") atok.Session.Character(c);
        if (!atok.WaitFor(() => atok.Text == "日本語学")) throw new Exception("ATOK live conversion missing");
        atok.Session.Key(0x25, shift: true);
        if (atok.Session.View is not { SelectedClause: 0, Clauses.Count: 2 })
            throw new Exception("First ATOK Shift+Left did not move");
    }

    public static void English()
    {
        foreach (var (word, left, right) in new[] { ("camera", "かめ", "ら"), ("PC", "P", "C"), ("xyz", "xy", "z"), ("test", "tes", "t") })
        {
            using var f = new SessionFixture();
            var s = f.Session;
            foreach (var c in word) s.Character(c);
            if (!s.Key(0x25, shift: true) || s.View?.Clauses is not [var first, var second] ||
                first != left || second != right || s.View.SelectedClause != 0)
                throw new Exception($"Cannot shrink {word}: {string.Join("|", s.View?.Clauses ?? [])}");
            s.Key(0x27, shift: true);
            if (s.View?.Clauses is not [var joined] || joined != left + right)
                throw new Exception($"Cannot expand {word}: {string.Join("|", s.View?.Clauses ?? [])}");
        }
    }
}
