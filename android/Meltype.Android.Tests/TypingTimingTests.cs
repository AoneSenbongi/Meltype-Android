using System.Text.Json;
using Meltype.AndroidCore;
using Meltype.Composition;
using Meltype.Config;

internal static class TypingTimingTests
{
    public static void Run()
    {
        var folder = Path.Combine(Path.GetTempPath(), "meltype-timing-" + Guid.NewGuid().ToString("N"));
        var utc = DateTimeOffset.Parse("2026-11-01T00:00:00Z");
        try
        {
            using (var log = new TypingTimingLog(folder, () => utc))
            {
                if (Directory.Exists(folder)) throw new Exception("Measurement started before the first input");
                log.Record(new(TypingTimingKind.Input, 1000, IntervalMs: 120, DelayMs: 350));
                log.Record(new(TypingTimingKind.PauseDue, 1350, IdleMs: 350, DelayMs: 350));
            }
            var file = Path.Combine(folder, "events.jsonl");
            using (var log = new TypingTimingLog(folder, () => utc)) log.Record(new(TypingTimingKind.Commit, 1400, IdleMs: 400));
            var saved = File.ReadAllText(file);
            foreach (var line in File.ReadLines(file))
            {
                using var json = JsonDocument.Parse(line);
                if (json.RootElement.EnumerateObject().Any(p => p.Value.ValueKind is not (JsonValueKind.Number or JsonValueKind.Null)))
                    throw new Exception("Measurement contains a non-numeric payload");
            }
            utc += TimeSpan.FromMinutes(31);
            using (var log = new TypingTimingLog(folder, () => utc)) log.Record(new(TypingTimingKind.Input, 2000));
            if (File.ReadAllText(file) != saved) throw new Exception("Expired measurement restarted or wrote more input");
            var bounded = Path.Combine(folder, "bounded");
            using (var log = new TypingTimingLog(bounded, () => utc))
                for (var i = 0; i < 10010; i++) log.Record(new(TypingTimingKind.Input, i));
            using (var log = new TypingTimingLog(bounded, () => utc)) log.Record(new(TypingTimingKind.Input, 20000));
            if (File.ReadLines(Path.Combine(bounded, "events.jsonl")).Count() != 10000) throw new Exception("Event limit was exceeded or restarted");

            long now = Environment.TickCount64 + 1000000;
            var events = new List<TypingTimingEvent>();
            var input = new AndroidInputSession(new Converter(), _ => ["箸", "橋"], (_, _, _) => { },
                () => new InputPreferences { LocalZenz = true }, contextEvaluator: new Model(),
                coherentRomanReview: true, reviewAtTypingPause: true, clock: () => now, timing: events.Add);
            foreach (var c in "hashi") { now += 80; input.Character(c); }
            now += 350; input.PollContextEvaluation(now); input.Key(0x0D);
            if (events.Count(e => e.Kind == TypingTimingKind.Input) != 5 ||
                !events.Any(e => e.Kind == TypingTimingKind.PauseDue && e.IdleMs == 350) ||
                !events.Any(e => e.Kind == TypingTimingKind.ReviewStart) ||
                !events.Any(e => e.Kind == TypingTimingKind.ReviewEnd) ||
                !events.Any(e => e.Kind == TypingTimingKind.Commit)) throw new Exception("Actual input/review/commit path did not produce timing events");
            events.Clear();
            var privateInput = new AndroidInputSession(new Converter(), _ => [], (_, _, _) => { }, learningAllowed: false,
                contextEvaluator: new Model(), reviewAtTypingPause: true, timing: events.Add);
            foreach (var c in "hashi") privateInput.Character(c);
            privateInput.Key(0x0D);
            if (events.Count != 0) throw new Exception("A protected field recorded timing events");
            Console.WriteLine("PASS: numeric-only timing, lazy start, persistence, automatic expiry and real input/review/commit instrumentation with private-field exclusion");
        }
        finally
        {
            var resolved = Path.GetFullPath(folder);
            var tempRoot = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!resolved.StartsWith(tempRoot, StringComparison.OrdinalIgnoreCase) || !Path.GetFileName(resolved).StartsWith("meltype-timing-", StringComparison.Ordinal))
                throw new Exception("Unexpected timing test cleanup path");
            if (Directory.Exists(resolved)) Directory.Delete(resolved, true);
        }
    }
    sealed class Model : IContextEvaluator
    {
        public Task<string?> EvaluateAsync(ContextRequest request, CancellationToken cancellation) => Task.FromResult<string?>("橋");
    }
    sealed class Converter : IKanjiConverter
    {
        public string? Convert(string reading) => reading == "はし" ? "箸" : reading;
        public IReadOnlyList<ConversionClause>? ConvertClauses(string reading, string? context = null) => [new(reading, Convert(reading)!)];
    }
}
