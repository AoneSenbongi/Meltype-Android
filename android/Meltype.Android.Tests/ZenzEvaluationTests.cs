// SPDX-License-Identifier: GPL-3.0-or-later
using Meltype.AndroidCore;
using Meltype.Composition;
using Meltype.Config;
internal static class ZenzEvaluationTests
{
    sealed class Model : IContextEvaluator, IContextScorer
    {
        public string Generated = "橋を";
        public readonly Dictionary<string, string> GeneratedByReading = new();
        public List<ContextRequest> Requests = [];
        public double[]? Scores;
        public int ScoreCalls;
        public Task<string?> EvaluateAsync(ContextRequest r, CancellationToken c)
        {
            Requests.Add(r);
            return Task.FromResult<string?>(r.Candidates.Count == 1
                ? GeneratedByReading.TryGetValue(r.Reading, out var generated) ? generated : Generated : r.Candidates.Last());
        }
        public Task<IReadOnlyList<double>?> ScoreAsync(ContextRequest r, IReadOnlyList<string> candidates, CancellationToken c)
        {
            ScoreCalls++;
            return Task.FromResult<IReadOnlyList<double>?>(Scores ?? candidates.Select(_ => 0.0).ToArray());
        }
    }
    sealed class Converter : IKanjiConverter
    {
        public string? Convert(string r) => r switch { "はし" => "箸", "はしを" => "箸を", "わたる" => "渡る", "にほんご" => "日本語", _ => r };
        public IReadOnlyList<ConversionClause>? ConvertClauses(string r, string? context = null) =>
            r.StartsWith("はしを") && r.Length > 3 ? [new("はしを", "箸を"), new(r[3..], Convert(r[3..])!)] : [new(r, Convert(r)!)];
    }
    static IReadOnlyList<string> Candidates(string r) => r switch
    {
        "はし" => ["箸", "橋", "端"], "はしを" => ["箸を", "橋を", "端を"], "にほんご" => ["日本語", "にほんご"], _ => []
    };
    static InputPreferences Prefs(bool learning = true) => new() { LocalZenz = true, LearningEnabled = learning, EnterCommitsAsShown = false };

    public static void Run() => RunAsync().GetAwaiter().GetResult();
    static async Task RunAsync()
    {
        var dir = Path.Combine(Path.GetTempPath(), "meltype-zenz-evaluation-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            // そのまま確定した場合は、適用済みのzenz変換の肯定として学習する (確定保留の完了経路)。
            var acceptedDir = Path.Combine(dir, "accepted");
            Directory.CreateDirectory(acceptedDir);
            var acceptedStore = Path.Combine(acceptedDir, "zenz-conversion-preferences.json");
            var acceptedOutput = "";
            var acceptedModel = new Model();
            var accepted = new AndroidInputSession(new Converter(), Candidates, (op, text, _) => { if (op == 1) acceptedOutput += text; },
                () => Prefs(), stateDirectory: acceptedDir, contextEvaluator: acceptedModel);
            foreach (var c in "hashiwowataru") accepted.Character(c);
            accepted.PollContextEvaluation(Environment.TickCount64);
            if (accepted.View?.Text != "橋を渡る" || accepted.LastZenzConversion is null)
                throw new Exception("zenz conversion was not applied before an as-is commit");
            accepted.Key(0x0D);
            if (acceptedOutput != "橋を渡る") throw new Exception("As-is commit changed the applied conversion: " + acceptedOutput);
            var acceptedCounts = Counts(acceptedStore, "はしを", "橋を");
            if (acceptedCounts != (1, 0)) throw new Exception($"As-is commit did not record a positive evaluation: {acceptedCounts}");

            // 肯定の学習は次回の同じ読みで、基準より優先して同じ表記を適用させる。
            var reinforced = new Model();
            var reinforcedSession = new AndroidInputSession(new Converter(), Candidates, (_, _, _) => { },
                () => Prefs(), stateDirectory: acceptedDir, contextEvaluator: reinforced);
            foreach (var c in "hashiwowataru") reinforcedSession.Character(c);
            reinforcedSession.PollContextEvaluation(Environment.TickCount64);
            if (reinforcedSession.View?.Text != "橋を渡る" || reinforcedSession.LastZenzConversion is null)
                throw new Exception("An accepted conversion was not preferred in the next evaluation: " + reinforcedSession.View?.Text);

            // ×で取り消して基準のまま確定した場合は否定だけを記録し、肯定にはしない。
            var store = Path.Combine(dir, "zenz-conversion-preferences.json");
            var output = "";
            var model = new Model();
            var input = new AndroidInputSession(new Converter(), Candidates, (op, text, _) => { if (op == 1) output += text; },
                () => Prefs(), stateDirectory: dir, contextEvaluator: model);
            foreach (var c in "hashiwowataru") input.Character(c);
            input.PollContextEvaluation(Environment.TickCount64);
            if (input.LastZenzConversion is not { } applied || applied.Reading != "はしを" || applied.Text != "橋を" || applied.Baseline != "箸を")
                throw new Exception("The applied zenz conversion was not recorded for evaluation");
            input.RejectZenzConversion();
            if (input.View?.Text != "箸を渡る" || input.LastZenzConversion is not null)
                throw new Exception("Rejection did not restore the baseline conversion");
            input.PollContextEvaluation(Environment.TickCount64);
            if (input.View?.Text != "箸を渡る" || model.Requests.Count != 1)
                throw new Exception("The rejected conversion was applied again without new input");
            input.Key(0x0D);
            if (output != "箸を渡る") throw new Exception("Commit after rejection did not use the restored conversion: " + output);
            var rejectedCounts = Counts(store, "はしを", "橋を");
            if (rejectedCounts != (0, 1)) throw new Exception($"Rejection recorded a wrong evaluation pair: {rejectedCounts}");

            // 学習後は、同じ読みの再評価で否定した表記が基準を押しのけない。
            var learned = new Model();
            var second = new AndroidInputSession(new Converter(), Candidates, (_, _, _) => { },
                () => Prefs(), stateDirectory: dir, contextEvaluator: learned);
            foreach (var c in "hashiwowataru") second.Character(c);
            second.PollContextEvaluation(Environment.TickCount64);
            if (second.View?.Text != "箸を渡る" || second.LastZenzConversion is not null)
                throw new Exception("The rejected surface was applied again after negative learning: " + second.View?.Text);
            if (learned.ScoreCalls == 0) throw new Exception("Negative learning did not enter the scoring path");

            // 入力休止の見直しで適用された変換を、表示のまま確定しても肯定として学習する (実機と同じ経路)。
            var pausedDir = Path.Combine(dir, "paused");
            Directory.CreateDirectory(pausedDir);
            var pausedStore = Path.Combine(pausedDir, "zenz-conversion-preferences.json");
            var pausedOutput = "";
            var pausedModel = new Model();
            pausedModel.GeneratedByReading["にほんご"] = "にほんご";
            var paused = new AndroidInputSession(new Converter(), Candidates, (op, text, _) => { if (op == 1) pausedOutput += text; },
                () => Prefs(), stateDirectory: pausedDir, contextEvaluator: pausedModel, reviewAtTypingPause: true);
            foreach (var c in "nihongo") paused.Character(c);
            paused.PollContextEvaluation(Environment.TickCount64 + 2000);
            if (paused.View?.Text != "にほんご" || paused.LastZenzConversion is null)
                throw new Exception("A typing-pause review did not apply the conversion");
            paused.Key(0x0D);
            if (pausedOutput != "にほんご") throw new Exception("A typing-pause as-is commit changed the display: " + pausedOutput);
            var pausedCounts = Counts(pausedStore, "にほんご", "にほんご");
            if (pausedCounts != (1, 0)) throw new Exception($"The typing-pause as-is commit did not record a positive evaluation: {pausedCounts}");

            // ×の代わりに別の候補を選んでも、適用済みのzenz変換の否定として学習し、肯定にはしない。
            var tappedDir = Path.Combine(dir, "tapped");
            Directory.CreateDirectory(tappedDir);
            var tappedStore = Path.Combine(tappedDir, "zenz-conversion-preferences.json");
            var tapped = new Model();
            var tappedOutput = "";
            var third = new AndroidInputSession(new Converter(), Candidates, (op, text, _) => { if (op == 1) tappedOutput += text; },
                () => Prefs(), stateDirectory: tappedDir, contextEvaluator: tapped);
            foreach (var c in "hashiwowataru") third.Character(c);
            third.PollContextEvaluation(Environment.TickCount64);
            var candidates = third.View!.Candidates.ToList();
            if (!candidates.Contains("渡る")) throw new Exception("Live candidates disappeared while a zenz conversion was applied");
            third.Select(candidates.IndexOf("渡る"));
            if (tappedOutput != "橋を渡る") throw new Exception("Alternative candidate selection changed the applied prefix: " + tappedOutput);
            var tappedCounts = Counts(tappedStore, "はしを", "橋を");
            if (tappedCounts != (0, 1)) throw new Exception($"Alternative candidate selection recorded a wrong evaluation pair: {tappedCounts}");
            if (third.LastZenzConversion is not null) throw new Exception("The evaluation stayed pending after a candidate selection");

            // 誤字訂正の適用 (すみまsね→すみません) も評価の対象になる。入力休止の見直しで適用される。
            var typoDir = Path.Combine(dir, "typo");
            Directory.CreateDirectory(typoDir);
            var typoStore = Path.Combine(typoDir, "zenz-conversion-preferences.json");
            var typo = new Model();
            typo.GeneratedByReading["すみません"] = "すみません";
            var typoOutput = "";
            var typoSession = new AndroidInputSession(new Converter(), Candidates, (op, text, _) => { if (op == 1) typoOutput += text; },
                () => Prefs(), stateDirectory: typoDir, contextEvaluator: typo, reviewAtTypingPause: true);
            foreach (var c in "sumimasne") typoSession.Character(c);
            typoSession.PollContextEvaluation(Environment.TickCount64 + 2000);
            if (typoSession.View?.Text != "すみません" ||
                typoSession.LastZenzConversion is not { } typoFix || typoFix.Reading != "すみません" || typoFix.Text != "すみません" || typoFix.Baseline != "すみまsね")
                throw new Exception("A typo correction was not recorded for evaluation: " + typoSession.View?.Text);
            // 候補欄には基準と訂正案が出て、押せば×なしで表示を直接変更できる。
            var typoCandidates = typoSession.View!.Candidates.ToList();
            if (!typoCandidates.Contains("すみまsね") || !typoCandidates.Contains("すみません"))
                throw new Exception("The applied typo correction did not expose the baseline and the proposal: " + string.Join("|", typoCandidates));
            typoSession.Select(typoCandidates.IndexOf("すみまsね"));
            if (typoOutput != "すみまsね") throw new Exception("Direct change did not commit the selected conversion: " + typoOutput);
            var typoCounts = Counts(typoStore, "すみません", "すみません");
            if (typoCounts != (0, 1)) throw new Exception($"Changing away from the correction did not learn a rejection: {typoCounts}");

            // 基準ではなく適用中の訂正案自身を押した場合は、そのまま確定と同じ肯定になる。
            var typoKeepDir = Path.Combine(dir, "typo-keep");
            Directory.CreateDirectory(typoKeepDir);
            var typoKeepStore = Path.Combine(typoKeepDir, "zenz-conversion-preferences.json");
            var typoKeep = new Model();
            typoKeep.GeneratedByReading["すみません"] = "すみません";
            var typoKeepOutput = "";
            var typoKeepSession = new AndroidInputSession(new Converter(), Candidates, (op, text, _) => { if (op == 1) typoKeepOutput += text; },
                () => Prefs(), stateDirectory: typoKeepDir, contextEvaluator: typoKeep, reviewAtTypingPause: true);
            foreach (var c in "sumimasne") typoKeepSession.Character(c);
            typoKeepSession.PollContextEvaluation(Environment.TickCount64 + 2000);
            var keepCandidates = typoKeepSession.View!.Candidates.ToList();
            typoKeepSession.Select(keepCandidates.IndexOf("すみません"));
            if (typoKeepOutput != "すみません") throw new Exception("Keeping the correction from the candidates changed it: " + typoKeepOutput);
            var keepCounts = Counts(typoKeepStore, "すみません", "すみません");
            if (keepCounts != (1, 0)) throw new Exception($"Keeping the correction from the candidates did not learn an acceptance: {keepCounts}");

            // ×でも誤字訂正を取り消せる。取り消したあとの確定は肯定にならない。
            var typoRejectDir = Path.Combine(dir, "typo-reject");
            Directory.CreateDirectory(typoRejectDir);
            var typoRejectStore = Path.Combine(typoRejectDir, "zenz-conversion-preferences.json");
            var typoReject = new Model();
            typoReject.GeneratedByReading["すみません"] = "すみません";
            var typoRejectOutput = "";
            var typoRejectSession = new AndroidInputSession(new Converter(), Candidates, (op, text, _) => { if (op == 1) typoRejectOutput += text; },
                () => Prefs(), stateDirectory: typoRejectDir, contextEvaluator: typoReject, reviewAtTypingPause: true);
            foreach (var c in "sumimasne") typoRejectSession.Character(c);
            typoRejectSession.PollContextEvaluation(Environment.TickCount64 + 2000);
            typoRejectSession.RejectZenzConversion();
            if (typoRejectSession.View?.Text != "すみまsね" || typoRejectSession.LastZenzConversion is not null)
                throw new Exception("Rejection did not restore the text before the correction");
            typoRejectSession.Key(0x0D);
            if (typoRejectOutput != "すみまsね") throw new Exception("Commit after rejecting the correction changed the text: " + typoRejectOutput);
            var typoRejectCounts = Counts(typoRejectStore, "すみません", "すみません");
            if (typoRejectCounts != (0, 1)) throw new Exception($"Rejection of the correction recorded a wrong pair: {typoRejectCounts}");

            // 否定した訂正案は、次に同じ誤字を打っても基準を押しのけない。
            var suppressed = new Model();
            suppressed.GeneratedByReading["すみません"] = "すみません";
            var suppressedSession = new AndroidInputSession(new Converter(), Candidates, (_, _, _) => { },
                () => Prefs(), stateDirectory: typoRejectDir, contextEvaluator: suppressed, reviewAtTypingPause: true);
            foreach (var c in "sumimasne") suppressedSession.Character(c);
            suppressedSession.PollContextEvaluation(Environment.TickCount64 + 2000);
            if (suppressedSession.View?.Text != "すみまsね" || suppressedSession.LastZenzConversion is not null)
                throw new Exception("The rejected correction was applied again after negative learning: " + suppressedSession.View?.Text);
            if (suppressed.ScoreCalls == 0) throw new Exception("The negative evaluation did not enter the correction scoring path");

            // 確定した変換への否定は、学習OFFでは保存しない。表示の復帰は行う。
            var offline = new Model();
            var offlineStore = Path.Combine(dir, "offline");
            Directory.CreateDirectory(offlineStore);
            var fourth = new AndroidInputSession(new Converter(), Candidates, (_, _, _) => { },
                () => Prefs(learning: false), stateDirectory: offlineStore, contextEvaluator: offline);
            foreach (var c in "hashiwowataru") fourth.Character(c);
            fourth.PollContextEvaluation(Environment.TickCount64);
            fourth.RejectZenzConversion();
            if (fourth.View?.Text != "箸を渡る") throw new Exception("Rejection with learning disabled did not restore the baseline");
            if (File.Exists(Path.Combine(offlineStore, "zenz-conversion-preferences.json")))
                throw new Exception("Rejection with learning disabled wrote a preference file");

            // 学習の単体検査: 否定の不利は文脈の弱い差を覆し、強い文脈には負け、読みが違えば出ない。
            var unitPath = Path.Combine(dir, "unit.json");
            var unit = new Model();
            var learning = new SemanticConversionLearning(unitPath, unit, unit, () => true, Candidates);
            learning.Disprefer("はし", "橋");
            unit.Scores = [0, 0.5, 0];
            var request = new ContextRequest("はし", "食事には", "を使う", ["箸"], KanaConversion: true);
            if (await learning.EvaluateAsync(request, default) != "箸") throw new Exception("A rejected surface still won a weak contextual edge");
            learning = new SemanticConversionLearning(unitPath, unit, unit, () => true, Candidates);
            if (await learning.EvaluateAsync(request, default) != "箸") throw new Exception("A negative evaluation was lost after reopening");
            unit.Scores = [0, 5, 0];
            if (await learning.EvaluateAsync(request, default) != "橋") throw new Exception("A single rejection overrode strong contextual evidence");
            var calls = unit.ScoreCalls;
            unit.Scores = null;
            if (await learning.EvaluateAsync(request with { Reading = "わたる", Candidates = ["渡る"], Left = "", Right = "" }, default) != "橋を" ||
                unit.ScoreCalls != calls)
                throw new Exception("Negative learning leaked into a different reading or skipped the plain conversion");
            learning.Disprefer("はし", "橋");
            learning.Observe(new([new("はし", "橋")], true, true));
            var document = File.ReadAllText(unitPath);
            if (!document.Contains("\"Negative\":2") || !document.Contains("\"Count\":1"))
                throw new Exception("An accepted choice did not keep its earlier rejections: " + document);
            Console.WriteLine("PASS: applied zenz conversion recording, as-is commit learns acceptance, rejection and alternative candidates learn rejection without acceptance, typing-pause commit learns acceptance, learning-off revert, bounded penalty");
        }
        finally { Directory.Delete(dir, true); }
    }
    static (int Count, int Negative) Counts(string path, string reading, string text)
    {
        using var document = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
        foreach (var entry in document.RootElement.GetProperty("Entries").EnumerateArray())
            if (entry.GetProperty("Reading").GetString() == reading && entry.GetProperty("Text").GetString() == text)
                return (entry.GetProperty("Count").GetInt32(), entry.GetProperty("Negative").GetInt32());
        return (0, 0);
    }
}
