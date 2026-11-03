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

        foreach (var mode in new[] { "finish", "early-enter", "pending-enter", "resume", "manual", "reset", "partial", "english", "off", "ui-snapshot" })
        {
            long now = Environment.TickCount64 + 1000000;
            var model = new Model { Delayed = mode is "pending-enter" or "resume" ? new() : null };
            var output = "";
            var session = new AndroidInputSession(new Converter(), _ => ["箸", "橋"], (op, text, _) => { if (op == 1) output += text; },
                () => new InputPreferences { LocalZenz = mode != "off", EnterCommitsAsShown = false },
                contextEvaluator: model, coherentRomanReview: true, reviewAtTypingPause: true, clock: () => now);
            if (mode == "english") session.SetEnglish(true);
            foreach (var c in mode == "partial" ? "hashik" : "hashi") { now += 80; session.Character(c); }
            var shown = session.View?.Text;
            if (model.Calls != 0) throw new Exception("Pause review ran during continuous typing");
            if (mode == "early-enter")
            {
                session.Key(0x0D); now += 2000; session.PollContextEvaluation(now);
                if (output != shown || model.Calls != 0) throw new Exception("Enter started a conversion or changed the shown text");
                continue;
            }
            if (mode == "manual") session.Select(session.View!.Candidates.ToList().IndexOf("箸"), "箸");
            if (mode == "reset") session.Reset();
            now += 149; session.PollContextEvaluation(now);
            if (model.Calls != 0) throw new Exception("Pause review ran before its due time");
            now++; session.PollContextEvaluation(now);
            if (mode is "manual" or "reset" or "partial" or "english" or "off")
            {
                if (model.Calls != 0) throw new Exception("Pause review ignored a protected/manual/incomplete state: " + mode);
                continue;
            }
            if (model.Calls != 1) throw new Exception("Completed pause did not start one whole-reading review: " + mode);
            if (mode == "pending-enter")
            {
                session.Key(0x0D); var committed = output;
                model.Delayed!.SetResult("橋"); now += 500; session.PollContextEvaluation(now);
                if (output != shown || output != committed || session.View is not null) throw new Exception("A late result changed the confirmed text");
            }
            else if (mode == "resume")
            {
                session.Character('a'); var resumed = session.View?.Text;
                model.Delayed!.SetResult("橋"); session.PollContextEvaluation(now);
                if (session.View?.Text != resumed) throw new Exception("Old inference survived resumed typing");
            }
            else
            {
                if (session.View?.Text != "橋") throw new Exception("Pause result did not appear before confirmation");
                session.PollContextEvaluation(now + 2000);
                if (model.Calls != 1) throw new Exception("Unchanged input was reviewed repeatedly");
                if (mode == "ui-snapshot") session.SetInputEvent(now, shown, "hashi");
                session.Key(0x0D);
                if (output != (mode == "ui-snapshot" ? shown : "橋")) throw new Exception("Confirmation did not freeze the displayed snapshot");
            }
        }
        Console.WriteLine("PASS: adaptive typing pause, one pre-commit review, continuous/partial/English/manual protection, resume/reset cancellation and exact displayed confirmation");
    }
    sealed class Model : IContextEvaluator
    {
        public int Calls;
        public TaskCompletionSource<string?>? Delayed;
        public Task<string?> EvaluateAsync(ContextRequest request, CancellationToken cancellation)
        { Calls++; return Delayed?.Task ?? Task.FromResult<string?>("橋"); }
    }
    sealed class Converter : IKanjiConverter
    {
        public string? Convert(string reading) => reading == "はし" ? "箸" : reading;
        public IReadOnlyList<ConversionClause>? ConvertClauses(string reading, string? context = null) => [new(reading, Convert(reading)!)];
    }
}
