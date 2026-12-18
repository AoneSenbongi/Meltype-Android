// SPDX-License-Identifier: GPL-3.0-or-later
using Meltype.AndroidCore;
using Meltype.Ime;
using Meltype.Config;
using Meltype.Composition;

internal static class PersonalTypoLearningTests
{
    private static void Choices()
    {
        using var f = new SessionFixture(MozcCandidateTests.SingleClause("ごじ", "五時", "誤字"));
        var s = f.Session;
        s.SetPreferences(new() { LearningEnabled = true });
        void Convert()
        {
            foreach (var c in "goji") s.Character(c);
            s.Space(false);
            if (!f.WaitFor(() => s.View?.Candidates.Contains("誤字") == true && s.View.Candidates.Contains("五時")))
                throw new Exception("Missing candidates: " + s.View?.Text);
        }
        foreach (var choice in new[] { "誤字", "誤字", "誤字", "五時" })
        {
            Convert();
            s.SelectCandidateText(choice, s.View!.Text, s.View.SelectedClause);
            if (s.View != null || f.Edits.Last().Text != choice) throw new Exception("Wrong explicit choice");
        }
        LearningSaves.FlushAll();
        var data = new LearningData(f.DirectoryPath);
        if (data.History.Repeated("ごじ") != "誤字") throw new Exception("Missing repeated conversion after restart");
        Convert();
        if (s.View!.Text != "誤字") throw new Exception("One exception displaced three choices: " + s.View.Text);
    }

    private static void Boundaries()
    {
        using var f = new SessionFixture(MozcCandidateTests.TwoClauses);
        var s = f.Session;
        s.SetPreferences(new() { LearningEnabled = true });
        for (int i = 0; i < 4; i++)
        {
            foreach (var c in "nihongogaku") s.Character(c);
            if (!f.WaitFor(() => s.View?.Text == "日本語学" || s.View?.Text == "にほんごがく")) throw new Exception("Missing reading");
            s.Key(0x25);
            if (i < 3)
            {
                if (s.View?.Clauses is not ["日本", "語学"]) throw new Exception("Weak evidence displaced the engine");
                s.Key(0x27, shift: true);
            }
            if (s.View?.Clauses is not [var first, var second] || first == "日本" || second == "語学")
                throw new Exception($"Expected 日本語|学 after resize or recall: {i} {string.Join("|", s.View?.Clauses ?? [])}");
            s.Key(13);
        }
        LearningSaves.FlushAll();
        var data = new LearningData(f.DirectoryPath);
        if (data.Boundaries.Repeated("にほんごがく") != "にほんご がく")
            throw new Exception("Missing resized boundary after restart");
        data.ForgetBoundary("にほんごがく");
        if (data.ClauseBoundaries().Count != 0) throw new Exception("Failed to forget resize");
    }

    private static void Typos(bool enabled, bool sensitive)
    {
        using var f = new SessionFixture(field: () => new() { Traits = sensitive ? [Meltype.Ime.ImeTrait.Private] : [] });
        var s = f.Session;
        s.SetPreferences(new() { LearningEnabled = enabled });
        for (int i = 0; i < 2; i++)
        {
            foreach (var c in "chinamoni") s.Character(c);
            s.Key(8); s.Key(8);
            foreach (var c in "mini") s.Character(c);
            if (s.RawInput != "chinamini") throw new Exception("Unexpected edit: " + s.RawInput);
            s.Key(13);
            LearningSaves.FlushAll();
            var data = new LearningData(f.DirectoryPath);
            if (data.SpellingCorrections().Count != (enabled && !sensitive ? 1 : 0) ||
                (data.Corrections.Repeated("chinamoni") != null) != (i == 1 && enabled && !sensitive))
                throw new Exception("Learning threshold or privacy violation");
        }
        foreach (var c in "chinamoni") s.Character(c);
        s.Space(false);
        if (!enabled || sensitive)
        {
            if (s.View?.Candidates.Contains("ちなみに") == true) throw new Exception("Private suggestion");
            return;
        }
        void Check(int rank)
        {
            if (s.View is not { Converting: true } v || v.Candidates.ToList().IndexOf("ちなみに") != rank)
                throw new Exception($"Expected rank {rank + 1}: {string.Join("|", s.View?.Candidates ?? [])}");
        }
        void Open()
        {
            foreach (var c in "chinamoni") s.Character(c);
            s.Space(false);
        }
        Check(1);
        if (s.View!.Text == "ちなみに") throw new Exception("Manual edits counted as selections");
        s.Key(13);
        Open();
        Check(2);
        for (int i = 0; i < 2; i++)
        {
            var v = s.View!;
            s.SelectCandidateText("ちなみに", v.Text, v.SelectedClause);
            if (f.Edits.Last().Text != "ちなみに") throw new Exception("Wrong selected spelling");
            Open();
            Check(i == 0 ? 1 : 0);
        }
        if (s.View!.Text != "ちなみに") throw new Exception("Missing automatic spelling");
        s.Key(13);
        LearningSaves.FlushAll();
        if (new LearningData(f.DirectoryPath).Corrections.Correction("chinamoni")?.Index != 0)
            throw new Exception("Automatic correction lost on reload");
        Open();
        Check(0);
        var automatic = s.View!;
        s.SelectCandidateText(automatic.Candidates[1], automatic.Text, automatic.SelectedClause);
        Open();
        Check(1);
    }

    private sealed class TestZenz : IContextEvaluator
    {
        public Task<string?> EvaluateAsync(ContextRequest request, CancellationToken token) =>
            Task.FromResult<string?>(request.Reading == "ちなみに" && request.Left == "前" && request.Right == "後" &&
                request.Candidates.Contains("ちなみに") ? "因みに" : null);
    }

    private static void CheckModel(bool nazuna)
    {
        var queue = new System.Collections.Concurrent.ConcurrentQueue<Action>();
        IContextEvaluator evaluator = nazuna
            ? new NazunaTypoEvaluator((prompt, completions, _) => Task.FromResult<double[]?>(
                completions.Select(c => prompt.EndsWith("前") && c == "因みに後" ? 10d : 0d).ToArray()))
            : new TestZenz();
        using var review = new AndroidZenzReview(evaluator, new AndroidMozcConverter(
            MozcCandidateTests.SingleClause("ちなみに", "因みに"), learning: false), queue.Enqueue,
            () => throw new Exception("AI overwrote a pending suggestion"), null);
        review.Observe("chinamoni", new CompositionView("ちなもに", [], -1, false, ""),
            ("ちなみに", true), "前", "後", learned: true);
        if (!SpinWait.SpinUntil(() =>
        {
            while (queue.TryDequeue(out var action)) action();
            return review.Spelling == "因みに";
        }, 3000) || review.Replacement != null || review.AcceptedReading != null)
            throw new Exception("AI failed to rank learned spellings: " + nazuna);
    }

    public static void Run()
    {
        CheckModel(false);
        CheckModel(true);
        var history = new Meltype.Learning.ConversionHistory(null);
        for (int i = 0; i < 40; i++) history.Remember("はし", "橋", countChoice: true);
        history.Remember("はし", "箸", countChoice: true);
        if (history.Get("はし") != "橋") throw new Exception("Strong preference lost");
        for (int i = 0; i < 20; i++) history.Remember("はし", "箸", countChoice: true);
        if (history.Get("はし") != "箸") throw new Exception("Old preference never adapts");
        var splits = new Meltype.Learning.ConversionHistory(null);
        for (int i = 0; i < 4; i++) splits.Remember("にほんごがく", "にほんご がく", true);
        for (int i = 0; i < 3; i++) splits.Remember("にほんごがく", "にほん ごがく", true);
        if (splits.PreferredSplit("にほんごがく", "にほん ごがく", 2) != null)
            throw new Exception("Engine preference ignored competing evidence");
        Choices();
        Boundaries();
        Typos(true, false);
        Typos(false, false);
        Typos(true, true);
        using var fixture = new SessionFixture();
        foreach (var key in "chinamoni") fixture.Session.Character(key);
        fixture.Session.Reset();
        foreach (var key in "chinamini") fixture.Session.Character(key);
        fixture.Session.Commit();
        if (File.Exists(Path.Combine(fixture.DirectoryPath, "zenz-personal-typos.json")))
            throw new Exception("Retired personal typo acquisition wrote a file");
    }
}
