// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.Concurrent;
using Meltype.AndroidCore;
using Meltype.Composition;

internal static class NazunaRankingLogTests
{
    private static void Language(bool english)
    {
        var updates = new ConcurrentQueue<Action>();
        using var f = new SessionFixture();
        var text = "";
        var applied = false;
        using var s = new AndroidInputSession(Path.Combine(f.DirectoryPath, "language"),
            MozcCandidateTests.SingleClause("さけ", "酒"), (edits, view) => text = view?.Text ?? edits.LastOrDefault().Text ?? "",
            field: () => new() { Before = english ? "for the " : "冷たい" }, dispatch: updates.Enqueue)
        {
            Nazuna = new AndroidNazunaReview((prompt, options, _) =>
            {
                if (options is not ["sake", "酒"]) return Task.FromResult<double[]?>(null);
                return Task.FromResult<double[]?>(prompt.EndsWith("for the ") ? [10, 0] : [0, 10]);
            }, action => updates.Enqueue(() => { action(); applied = true; }))
        };
        s.SetPreferences(new() { LearningEnabled = false, LocalNazuna = true });
        foreach (var c in "sake") s.Character(c);
        if (!SpinWait.SpinUntil(() =>
        {
            while (updates.TryDequeue(out var action)) action();
            return applied && text == (english ? "sake" : "酒");
        }, 4000)) throw new Exception("No language review: " + text);
        var expected = english ? "sake" : "酒";
        if (s.RawInput != "sake" || text != expected || !s.Key(13) || text != expected)
            throw new Exception($"Language selection: {text} expected {expected}");
    }

    public static void Run()
    {
        Language(true);
        Language(false);
        var view = new CompositionView("駐車", ["駐車", "注射"], 0, true, "");
        var changesBefore = NazunaChangeLog.Recent().Length;
        var updates = new ConcurrentQueue<Action>();
        var applied = 0;
        foreach (var (scores, expected) in new (double[]? Scores, string Status)[]
        {
            ([2, 1], "採点完了・候補順は同じ"),
            (null, "候補の採点結果なし"),
            ([1, 2], "候補順を変更"),
        })
        {
            using var review = new AndroidNazunaReview((_, _, _) => Task.FromResult(scores), updates.Enqueue);
            review.Start(view, "病院で", "", () => true, order =>
            {
                if (!order.SequenceEqual(new[] { 1, 0 })) throw new Exception("Unexpected candidate order");
                applied++;
                return true;
            });
            if (!updates.TryDequeue(out var update)) throw new Exception("No status was dispatched");
            update();
            if (NazunaChangeLog.LatestRankingStatus()?.EndsWith(expected, StringComparison.Ordinal) != true)
                throw new Exception("Wrong ranking status: " + NazunaChangeLog.LatestRankingStatus());
        }
        if (applied != 1 || NazunaChangeLog.Recent().Length != changesBefore + 1)
            throw new Exception("Only an applied reorder should create a change entry");

        using var protectedKana = new AndroidNazunaReview((_, _, _) => Task.FromResult<double[]?>([1, 99, 4, 2]), updates.Enqueue);
        var mixed = new CompositionView("日本語", ["日本語", "ﾆﾎﾝｺﾞ", "にほんご", "ニホンゴ"], 0, true, "");
        protectedKana.Start(mixed, "", "", () => true, order =>
        {
            if (!order.SequenceEqual(new[] { 2, 1, 3, 0 }))
                throw new Exception("Half-width katakana moved during ranking");
            return true;
        });
        if (!updates.TryDequeue(out var ranked)) throw new Exception("No candidate order was dispatched");
        ranked();
        if (NazunaChangeLog.LatestRankingStatus()?.EndsWith("候補順を変更", StringComparison.Ordinal) != true)
            throw new Exception("The normal candidates were not reordered");

        var pending = new TaskCompletionSource<double[]?>();
        using var canceled = new AndroidNazunaReview((_, _, _) => pending.Task, updates.Enqueue);
        canceled.Start(view, "", "", () => true, _ => throw new Exception("Canceled result was applied"));
        canceled.Cancel();
        pending.SetResult([1, 2]);
        if (!updates.TryDequeue(out var stale)) throw new Exception("No result to discard");
        stale();
        if (NazunaChangeLog.LatestRankingStatus()?.Contains("採点を中断", StringComparison.Ordinal) != true)
            throw new Exception("Canceled result replaced the last status");
    }
}
