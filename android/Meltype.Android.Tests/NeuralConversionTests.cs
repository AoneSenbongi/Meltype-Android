// SPDX-License-Identifier: GPL-3.0-or-later
using Meltype.AndroidCore;

internal static class NeuralConversionTests
{
    public static void Run()
    {
        using var fixture = new ZenzReviewFixture();
        fixture.Start();
        var request = fixture.Request.Task.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
        if (request.Left != "前文" || request.Right != "後文") throw new Exception("Review lost context");
        fixture.Answer.SetResult("候補外");
        fixture.Drain();
        if (fixture.Review.Replacement is not null) throw new Exception("Model output escaped its candidate set");
    }
}
