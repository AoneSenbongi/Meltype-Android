// SPDX-License-Identifier: GPL-3.0-or-later
using Meltype.AndroidCore;

internal static class ConversionSelectionTests
{
    public static void Run()
    {
        using var fixture = new SessionFixture(MozcCandidateTests.SingleClause("にほんご", "日本語", "ニホンゴ"));
        var session = fixture.Session;
        session.GodanShortcut("nihongo");
        session.Space(false);
        if (!fixture.WaitFor(() => session.View?.Candidates.Contains("ニホンゴ") == true))
            throw new Exception("Explicit conversion lost alternatives");
        var view = session.View!;
        session.SelectCandidateText("ニホンゴ", view.Text + "古い", view.SelectedClause);
        if (!ReferenceEquals(session.View, view)) throw new Exception("Stale candidate click changed the view");
        session.SelectCandidateText("ニホンゴ", view.Text, view.SelectedClause);
        if (fixture.Text != "ニホンゴ" || session.View is not null) throw new Exception("Candidate was not committed");
    }
}
