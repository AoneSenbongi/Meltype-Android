// SPDX-License-Identifier: GPL-3.0-or-later
using Meltype.AndroidCore;
using Meltype.Composition;
using Meltype.Config;

internal static class CorrectedWordBoundaryTests
{
    public static void Run()
    {
        var keys = new[] { new TouchKey('v', 0, 0, 40, 54), new TouchKey('b', 40, 0, 40, 54) };
        var touch = AdaptiveKeyTarget.Capture(keys, 38, 27, _ => 0);
        foreach (var boundary in new[] { "enter", "punctuation" })
        foreach (var generated in new[] { "場合", "無関係な文章" })
        foreach (var cached in new[] { false, true })
        {
            var output = "";
            var model = new Model();
            var session = new AndroidInputSession(new Converter(), Candidates,
                (op, text, _) => { if (op == 1) output += text; },
                () => new InputPreferences { LearningEnabled = true, LocalZenz = true, EnterCommitsAsShown = false },
                contextEvaluator: cached ? new CachedContextEvaluator(model) : model, coherentRomanReview: true);
            foreach (var c in "vaai") session.Character(c, c == 'v' ? touch : null);
            if (boundary == "enter") session.Key(0x0D);
            else session.Character(',');
            session.PollContextEvaluation(Environment.TickCount64);
            if (!model.SawCorrectedSurface) throw new Exception("Fixture did not reach the accepted ば愛 correction");
            if (session.View?.Text != "ば愛" + (boundary == "enter" ? "" : "，"))
                throw new Exception("Fixture did not show ば愛 before the second conversion: " + session.View?.Text);
            model.Generation.SetResult(generated);
            session.PollContextEvaluation(Environment.TickCount64);
            var expected = generated == "場合" ? "場合" : "ば愛";
            if (boundary == "punctuation")
            {
                if (session.View?.Text != expected + "，") throw new Exception("Corrected live text disagrees with accepted conversion");
                if (generated == "場合")
                {
                    session.SelectPosition(0);
                    var index = session.View!.Candidates.ToList().IndexOf("場合");
                    if (index < 0 || session.View.Clauses?.First() != "場合")
                        throw new Exception("Corrected clauses/candidates still use ば|愛 or ヴァ|愛");
                    session.Select(index);
                }
                session.Commit();
                expected += "，";
            }
            if (output != expected) throw new Exception("Accepted correction kept split ば|愛 or accepted an unsupported result: " + output);
        }
        Console.WriteLine("PASS: accepted ば愛 correction converts across clauses as 場合; live candidates/selection, commit and unsupported-result rejection");
    }
    static IReadOnlyList<string> Candidates(string reading) => reading == "ばあい" ? ["場合", "ば愛"] : [];
    sealed class Converter : IKanjiConverter
    {
        public string? Convert(string reading) => string.Concat(ConvertClauses(reading)!.Select(c => c.Text));
        public IReadOnlyList<ConversionClause>? ConvertClauses(string reading, string? context = null) => reading switch
        {
            "ゔぁあい" => [new("ゔぁ", "ヴァ"), new("あい", "愛")],
            "ばあい" => [new("ば", "ば"), new("あい", "愛")],
            _ => [new(reading, reading)]
        };
    }
    sealed class Model : IContextEvaluator
    {
        public bool SawCorrectedSurface;
        public TaskCompletionSource<string?> Generation = new();
        public Task<string?> EvaluateAsync(ContextRequest request, CancellationToken cancellation)
        {
            if (request.KanaConversion) return Generation.Task;
            SawCorrectedSurface = request.Candidates.Contains("ば愛");
            return Task.FromResult<string?>("ば愛");
        }
    }
}
