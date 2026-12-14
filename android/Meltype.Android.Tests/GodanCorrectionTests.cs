// SPDX-License-Identifier: GPL-3.0-or-later
using Meltype.AndroidCore;

internal static class GodanCorrectionTests
{
    public static void Run()
    {
        using var fixture = new SessionFixture(MozcCandidateTests.SingleClause("かみ", "紙", "神"));
        var session = fixture.Session;
        session.SetQwerty(false);
        session.GodanShortcut("kami");
        session.Space(false);
        if (!fixture.WaitFor(() => session.View?.Candidates.Contains("神") == true))
            throw new Exception("GODAN lost ordinary alternative candidates");
        var view = session.View!;
        session.SelectCandidateText("神", view.Text, view.SelectedClause);
        if (fixture.Text != "神") throw new Exception("GODAN replaced the selected candidate");
    }
}
