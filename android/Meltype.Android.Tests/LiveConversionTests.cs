// SPDX-License-Identifier: GPL-3.0-or-later
using Meltype.AndroidCore;
using Meltype.Composition;
using Meltype.Config;
internal static class LiveConversionTests
{
    public static void Run()
    {
        foreach (var predictions in new[] { false, true })
        {
            using var fixture = new SessionFixture(MozcCandidateTests.SingleClause("なつ", "夏"));
            var session = fixture.Session;
            session.SetPreferences(new() { LearningEnabled = false, Predictions = predictions });
            foreach (var c in "natu") session.Character(c);
            if (!fixture.WaitFor(() => session.View?.Text == "夏")) throw new Exception("Short Japanese must show the best conversion before choosing a candidate: " + session.View?.Text);
            session.Key(0x0D);
            if (fixture.Text != "夏" || session.View is not null) throw new Exception("Enter must commit the displayed best conversion: " + fixture.Text);
        }
        foreach (var raw in new[] { "github", "camera", "open", "a7f1s" })
        {
            using var fixture = new SessionFixture();
            var session = fixture.Session;
            foreach (var c in raw) session.Character(c);
            if (session.View?.Text != (raw == "github" ? "GitHub" : raw)) throw new Exception("English/model token changed by short live conversion: " + raw + " / " + session.View?.Text);
        }
        using var manualFixture = new SessionFixture(MozcCandidateTests.SingleClause("なつ", "夏"));
        var manual = manualFixture.Session;
        foreach (var c in "natu") manual.Character(c);
        manual.Key(0x75);
        if (manual.View?.Text != "なつ") throw new Exception("Explicit hiragana was automatically converted");
        Console.WriteLine("PASS: short Japanese shows and commits best conversion; English/model tokens and explicit hiragana preserved");
    }
}
