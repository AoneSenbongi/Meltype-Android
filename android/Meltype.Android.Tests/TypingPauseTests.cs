using Meltype.AndroidCore;
using Meltype.Composition;
using Meltype.Config;

internal static class TypingPauseTests
{
    public static void Run()
    {
        var fast = new TypingPause(); var slow = new TypingPause();
        for (var i = 0; i < 8; i++) { fast.Record(i * 80); slow.Record(i * 300); }
        if (fast.DelayMilliseconds != 150 || slow.DelayMilliseconds != 300) throw new Exception("Typing pause did not follow the calibrated rhythm");
        if (fast.Take(7 * 80 + 149) || !fast.Take(7 * 80 + 150) || fast.Take(10000)) throw new Exception("Pause was early or repeated");
        var measured = new TypingPause();
        if (measured.DelayMilliseconds != 180) throw new Exception("First pause still uses the old long wait");
        for (var i = 0; i < 8; i++) measured.Record(i * 164);
        if (measured.DelayMilliseconds != 164) throw new Exception("Measured 164ms rhythm did not advance the review");
        measured.Reset();
        for (var i = 0; i < 8; i++) measured.Record(i * 900);
        if (measured.DelayMilliseconds != 350) throw new Exception("Slow input exceeded the calibrated wait ceiling");
        measured.Reset();
        if (measured.DelayMilliseconds != 180 || measured.Due is not null) throw new Exception("Reset retained a stale calibrated rhythm");

        using var fixture = new SessionFixture(MozcCandidateTests.SingleClause("はし", "箸", "橋"));
        var session = fixture.Session;
        foreach (var c in "hashi") session.Character(c);
        if (!fixture.WaitFor(() => session.View?.Text == "箸"))
            throw new Exception("Normal live conversion failed");
        var now = Environment.TickCount64;
        if (session.ContextPollDelay(now) is not null || session.PollContextEvaluation(now + 2000))
            throw new Exception("Core 1.8 installed an obsolete Android polling path");
        session.Key(0x0D);
        if (fixture.Text != "箸" || session.View is not null)
            throw new Exception("Enter did not commit the visible conversion");
        Console.WriteLine("PASS: typing pause calibration and Core 1.8 conversion without Android polling");
    }
}
