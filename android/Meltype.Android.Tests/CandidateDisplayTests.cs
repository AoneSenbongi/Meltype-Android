// SPDX-License-Identifier: GPL-3.0-or-later
internal static class CandidateDisplayTests
{
    public static void Run()
    {
        using var fixture = new ZenzReviewFixture();
        fixture.Start();
        fixture.Request.Task.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
        fixture.Answer.SetResult("お願いします");
        fixture.Drain();
        var before = fixture.Baseline;
        var after = fixture.Review.Present(before);
        if (after?.Text != "お願いします" || after.SelectedIndex != before.SelectedIndex ||
            !after.Candidates.SequenceEqual(before.Candidates) || !ReferenceEquals(after.Clauses, before.Clauses))
            throw new Exception("Zenz correction changed normal candidate presentation");
        fixture.Review.Reject();
        if (!ReferenceEquals(fixture.Review.Present(before), before))
            throw new Exception("Reject did not restore normal candidate presentation");
        Console.WriteLine("PASS: Zenz presentation preserves candidate order and selection");
    }
}
