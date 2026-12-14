// SPDX-License-Identifier: GPL-3.0-or-later
using Meltype.AndroidCore;

internal static class ClauseReviewTests
{
    public static void Run()
    {
        using var fixture = new ZenzReviewFixture();
        fixture.Start();
        fixture.Request.Task.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
        fixture.Review.Observe("next", null, null, null, null);
        if (!fixture.Cancellation.IsCancellationRequested)
            throw new Exception("New composition did not cancel the preceding review");
    }
}
