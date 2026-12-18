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

    private static void MiddleClause()
    {
        using var f = new SessionFixture(MozcCandidateTests.ThreeClauses);
        var s = f.Session;
        foreach (var c in "nihongogakugakkou") s.Character(c);
        if (!f.WaitFor(() => f.Text == "日本語学学校")) throw new Exception($"Three clauses missing: {f.Text}");
        s.Key(0x25);
        if (s.View is not { Converting: true, SelectedClause: 1, Clauses.Count: 3 })
            throw new Exception("Middle clause not selected");
        if (!s.Key(0x0D) || f.Edits is not [{ Text: "日本語学学校" }] || s.View != null)
            throw new Exception("Enter must consume the key and commit all three clauses once");
    }

    private enum TapCase { Conversion, PredictionEnter, PredictionEdit, PredictionConvert }

    private static void MixedCandidates(TapCase action)
    {
        using var f = new SessionFixture(MozcCandidateTests.SingleClause("しゃおみ", "小米", "謝臣"));
        var s = f.Session;
        s.SetPreferences(new() { LearningEnabled = false, EnterCommitsAsShown = true });
        foreach (var c in "shaomi") s.Character(c);
        if (!f.WaitFor(() => s.View is { TypingConversionStart: > 0, Predictions: { } items } &&
            items.Contains("Xiaomi") && items.Contains("謝臣")))
            throw new Exception($"Missing mixed candidates: {s.View?.TypingConversionStart} {string.Join(",", s.View?.Predictions ?? [])}");
        var view = s.View!;
        var prediction = action != TapCase.Conversion;
        var text = prediction ? "Xiaomi" : "謝臣";
        var index = view.Predictions!.ToList().IndexOf(text);
        if ((index < view.TypingConversionStart) != prediction) throw new Exception("Wrong candidate group");
        s.SetInputEvent(null, view.Text, s.RawInput);
        s.SelectPrediction(index, text, view.Text);
        if (!prediction)
        {
            if (f.Edits is not [{ Text: "謝臣" }] || s.View != null) throw new Exception("Conversion tap should commit");
            return;
        }
        if (f.Edits.Count != 0 || s.View?.SelectedPrediction != index || f.Text != text)
            throw new Exception("Prediction tap must select without committing");
        if (action == TapCase.PredictionConvert)
        {
            s.Space(false);
            if (!f.WaitFor(() => s.View is { Converting: true } converted && converted.Candidates.Contains("謝臣")) || f.Edits.Count != 0)
                throw new Exception("Prediction must allow conversion before committing");
        }
        else if (action == TapCase.PredictionEdit)
        {
            s.Key(0x08);
            if (f.Edits.Count != 0 || s.View == null || f.Text == text) throw new Exception("Prediction must remain editable");
        }
        else if (!s.Key(0x0D) || f.Edits is not [{ Text: "Xiaomi" }] || s.View != null)
            throw new Exception("Enter must commit selected prediction once");
    }

    public static void Run()
    {
        MiddleClause();
        foreach (var action in Enum.GetValues<TapCase>()) MixedCandidates(action);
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
