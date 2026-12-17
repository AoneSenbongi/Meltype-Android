// SPDX-License-Identifier: GPL-3.0-or-later
using Meltype.AndroidCore;

internal static class ConversionSelectionTests
{
    private static void CheckCommit(bool tap)
    {
        using var fixture = new SessionFixture(MozcCandidateTests.TwoClauses);
        var session = fixture.Session;
        foreach (var c in "nihongogaku") session.Character(c);
        if (!fixture.WaitFor(() => fixture.Text == "日本語学")) throw new Exception("Missing live conversion");
        session.Key(0x25);
        if (session.View is not { Converting: true, SelectedClause: 0, Clauses.Count: 2 } view)
            throw new Exception("First clause not selected");
        if (tap)
        {
            session.SelectCandidateText("日本", view.Text, 0);
            if (fixture.Edits is not [{ Text: "日本" }] || string.IsNullOrEmpty(session.View?.Text))
                throw new Exception("Tap must leave the second clause editable");
        }
        else if (!session.Key(0x0D) || fixture.Edits is not [{ Text: "日本語学" }] || session.View != null)
            throw new Exception("Enter must commit both clauses");
    }

    public static void Run()
    {
        CheckCommit(tap: true);
        CheckCommit(tap: false);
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
