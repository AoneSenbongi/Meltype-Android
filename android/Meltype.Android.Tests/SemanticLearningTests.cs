using Meltype.AndroidCore;
using Meltype.Composition;
using Meltype.Config;
using System.Runtime.InteropServices;

internal static class SemanticLearningTests
{
    public static void RunNative(string modelPath, string runtimePath)
    {
        NativeLibrary.SetDllImportResolver(typeof(NativeZenzEvaluator).Assembly, (name, _, _) =>
            name == "meltype_zenz" ? NativeLibrary.Load(Path.GetFullPath(runtimePath)) : IntPtr.Zero);
        using var native = new NativeZenzEvaluator(Path.GetFullPath(modelPath));
        if (!native.WarmUpAsync().GetAwaiter().GetResult()) throw new Exception("Native warmup failed");
        var folder = Path.Combine(Path.GetTempPath(), "meltype-semantic-native-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            IReadOnlyList<string> Candidates(string reading) => reading switch
            {
                "つくばごう" => ["つくば号", "筑波号"],
                "つくばだいがく" => ["筑波大学", "つくば大学"],
                "はし" => ["橋", "箸"], _ => []
            };
            using var cached = new CachedContextEvaluator(native);
            var learning = new SemanticConversionLearning(Path.Combine(folder, "preferences.json"), cached, cached, () => true, Candidates);
            learning.Observe(new([new("つくばごう", "つくば号")], true, true));
            for (var i = 0; i < 100; i++)
            {
                learning.Observe(new([new("つくばだいがく", "つくば大学")], true, true));
                learning.Observe(new([new("はし", "橋")], true, true));
            }
            foreach (var item in new[]
            {
                (Reading: "つくばごう", Left: "東京駅からバスの", Right: "に乗った", Baseline: "筑波号", Expected: "つくば号"),
                (Reading: "つくばだいがく", Left: "進学先として", Right: "を志望しています", Baseline: "筑波大学", Expected: "筑波大学"),
                (Reading: "はし", Left: "食事で使う", Right: "を持つ", Baseline: "箸", Expected: "箸")
            })
            {
                var request = new ContextRequest(item.Reading, item.Left, item.Right, [item.Baseline], KanaConversion: true);
                var start = System.Diagnostics.Stopwatch.StartNew();
                using var deadline = new CancellationTokenSource(1500);
                var actual = learning.EvaluateAsync(request, deadline.Token).GetAwaiter().GetResult();
                Console.WriteLine($"NATIVE: {item.Reading}: {actual} expected={item.Expected} elapsed_ms={start.ElapsedMilliseconds}");
                if (actual != item.Expected) throw new Exception("Native semantic preference chose the wrong surface");
            }
            var duplicateRequest = new ContextRequest("にほんご", "", "", ["日本語"], KanaConversion: true);
            var duplicate = native.ScoreAsync(duplicateRequest, ["日本語", "日本語"], default).GetAwaiter().GetResult();
            if (duplicate is not { Count: 2 } || Math.Abs(duplicate[0] - duplicate[1]) > 1e-6) throw new Exception("Native scoring depends on candidate order/state");
            using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
            if (native.ScoreAsync(duplicateRequest, ["日本語"], cancelled.Token).GetAwaiter().GetResult() is not null)
                throw new Exception("Cancelled native score returned a usable result");
            Console.WriteLine("PASS: real zenz generation/scoring, cached managed bridge, learned name separation, semantic evidence over 100 contrary selections, duplicate scores and cancellation");
        }
        finally { Directory.Delete(folder, true); }
    }

    public static void Run() => RunAsync().GetAwaiter().GetResult();
    static async Task RunAsync()
    {
        var folder = Path.Combine(Path.GetTempPath(), "meltype-semantic-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var path = Path.Combine(folder, "preferences.json");
            var enabled = true;
            var model = new Model();
            IReadOnlyList<string> Candidates(string reading) => reading switch
            {
                "つくばごう" => ["筑波号", "つくば号"],
                "つくばだいがく" => ["筑波大学", "つくば大学"],
                "はし" => ["箸", "橋"], _ => []
            };
            SemanticConversionLearning Create() => new(path, model, model, () => enabled, Candidates);
            var learning = Create();
            learning.Observe(new([new("つくばごう", "つくば号")], true, true));
            var request = new ContextRequest("つくばごう", "バスに乗る。", "", ["筑波号"], KanaConversion: true);
            model.Scores = [-1, -1.4];
            if (await learning.EvaluateAsync(request, default) != "つくば号") throw new Exception("Explicit full-name preference was not applied");
            learning = Create();
            if (await learning.EvaluateAsync(request, default) != "つくば号") throw new Exception("Preference was lost after reopening");
            var calls = model.ScoreCalls;
            if (await learning.EvaluateAsync(request with { Reading = "つくばだいがく", Candidates = ["筑波大学"] }, default) != "筑波大学" || model.ScoreCalls != calls)
                throw new Exception("Partial name learning leaked into a different full name");
            learning.Observe(new([new("はし", "橋")], true, true));
            for (var i = 0; i < 30; i++) learning.Observe(new([new("はし", "橋")], true, true));
            model.Scores = [-1, -8];
            request = new("はし", "食事には", "を使う", ["箸"], KanaConversion: true);
            if (await learning.EvaluateAsync(request, default) != "箸") throw new Exception("Repeated history overrode strong semantic evidence");
            if (model.LastScored?.Left != request.Left || model.LastScored.Right != request.Right || model.LastScored.Reading != "はし")
                throw new Exception("Semantic scoring lost the current sentence or reading");
            var saved = File.ReadAllBytes(path);
            learning.Observe(new([new("はし", "箸")], false, true));
            learning.Observe(new([new("つくば", "つくば")], true, false));
            if (!saved.SequenceEqual(File.ReadAllBytes(path))) throw new Exception("Automatic output or an unfinished name fragment was learned");
            enabled = false;
            learning.Observe(new([new("はし", "箸")], true, true));
            calls = model.ScoreCalls;
            if (await learning.EvaluateAsync(request, default) != "箸" || calls != model.ScoreCalls || !saved.SequenceEqual(File.ReadAllBytes(path)))
                throw new Exception("Disabled learning read/scored/changed personal preferences");
            enabled = true; model.Scores = null;
            if (await learning.EvaluateAsync(request, default) != "箸") throw new Exception("Failed scoring changed the normal conversion");
            using var cancel = new CancellationTokenSource(); cancel.Cancel();
            if (await learning.EvaluateAsync(request, cancel.Token) is not null) throw new Exception("Cancelled result was applied");
            if (File.ReadAllText(path).Contains("食事") || File.ReadAllText(path).Contains("バスに乗る")) throw new Exception("Surrounding sentences were persisted");

            var integratedPath = Path.Combine(folder, "session");
            var converter = new Converter();
            var session = new AndroidInputSession(converter, Candidates, (_, _, _) => { },
                () => new InputPreferences { LocalZenz = true, LearningEnabled = true },
                stateDirectory: integratedPath, contextEvaluator: model, coherentRomanReview: true);
            foreach (var c in "tsukubagou") session.Character(c);
            session.Select(session.View!.Candidates.ToList().IndexOf("つくば号"));
            if (!File.Exists(Path.Combine(integratedPath, "zenz-conversion-preferences.json")) || converter.Learned != 0)
                throw new Exception("Manual selection did not enter semantic learning or also reinforced unscoped native history");
            Console.WriteLine("PASS: complete-name learning, contextual model scores, bounded history influence, manual-only persistence, privacy, cancellation and session routing");
        }
        finally { Directory.Delete(folder, true); }
    }
    sealed class Model : IContextEvaluator, IContextScorer
    {
        public double[]? Scores;
        public int ScoreCalls;
        public ContextRequest? LastScored;
        public Task<string?> EvaluateAsync(ContextRequest request, CancellationToken cancellation) => Task.FromResult<string?>(request.Candidates[0]);
        public Task<IReadOnlyList<double>?> ScoreAsync(ContextRequest request, IReadOnlyList<string> candidates, CancellationToken cancellation)
        { ScoreCalls++; LastScored = request; return Task.FromResult<IReadOnlyList<double>?>(Scores); }
    }
    sealed class Converter : IKanjiConverter, ILearningConverter
    {
        public int Learned;
        public string? Convert(string reading) => reading == "つくばごう" ? "筑波号" : reading;
        public IReadOnlyList<ConversionClause>? ConvertClauses(string reading, string? context = null) => [new(reading, Convert(reading)!)];
        public void Learn(string? context, IReadOnlyList<ConversionClause> clauses) => Interlocked.Increment(ref Learned);
    }
}
