// SPDX-License-Identifier: GPL-3.0-or-later
using Meltype.AndroidCore;

internal static class CorrectedWordBoundaryTests
{
    public static void Run()
    {
        using var fixture = new ZenzReviewFixture();
        fixture.Start();
        var request = fixture.Request.Task.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
        if (request.Reading != "おねがいします" || !request.Candidates.Contains("お願いします"))
            throw new Exception("Correction did not convert the complete corrected reading");
        fixture.Answer.SetResult("お願いします");
        fixture.Drain();
        if (fixture.Review.AcceptedReading != ("onegaishimsu", "おねがいします"))
            throw new Exception("Accepted correction lost its original boundary");
    }
}
