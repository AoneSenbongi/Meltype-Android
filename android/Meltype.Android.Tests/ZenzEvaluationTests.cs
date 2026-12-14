// SPDX-License-Identifier: GPL-3.0-or-later
using Meltype.AndroidCore;

internal static class ZenzEvaluationTests
{
    public static void Run()
    {
        using var fixture = new ZenzReviewFixture();
        fixture.Start();
        fixture.Request.Task.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
        fixture.Answer.SetResult("お願いします");
        fixture.Drain();
        if (fixture.Review.Present(fixture.Baseline)?.Text != "お願いします") throw new Exception("Review did not publish its answer");
        fixture.Review.Reject();
        if (!ReferenceEquals(fixture.Review.Present(fixture.Baseline), fixture.Baseline))
            throw new Exception("Reject failed to restore the original view");
    }
}
