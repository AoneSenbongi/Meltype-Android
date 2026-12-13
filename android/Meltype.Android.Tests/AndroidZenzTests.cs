// SPDX-License-Identifier: GPL-3.0-or-later
using Meltype.AndroidCore;
using Meltype.Composition;
using Meltype.Config;
using System.Diagnostics;
using System.Runtime.InteropServices;

internal static class AndroidZenzTests
{
    private static void Equal(string? expected, string? actual)
    {
        if (expected != actual) throw new Exception($"Zenz expected {expected}, got {actual}");
    }

    public static void Run()
    {
        foreach (var result in new[] { "お願いします", "候補にない文章" })
        {
            using var fixture = new ZenzReviewFixture();
            fixture.Start();
            var request = fixture.Request.Task.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
            if (!request.RomanTypo || request.Left != "前文" || request.Right != "後文" ||
                !request.Candidates.Contains("お願いします"))
                throw new Exception("Zenz did not receive the bounded candidate set and editor context");
            fixture.Answer.SetResult(result);
            fixture.Drain();
            Equal(result == "お願いします" ? result : null, fixture.Review.Replacement);
        }
        using (var literal = new ZenzReviewFixture())
        {
            literal.Review.Observe("a7f1s", literal.Baseline with { Text = "a7f1s" }, null, "", "");
            if (literal.Request.Task.Wait(TimeSpan.FromMilliseconds(250)))
                throw new Exception("A protected literal reached Zenz review");
        }

        using (var stale = new ZenzReviewFixture())
        {
            stale.Start();
            stale.Request.Task.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
            stale.Review.Reset();
            if (!stale.Cancellation.IsCancellationRequested)
                throw new Exception("Reset left a stale Zenz request active");
            stale.Answer.SetResult("お願いします");
            Equal(null, stale.Review.Replacement);
        }
        Console.WriteLine("PASS: Zenz bounded candidates and context, protected literals, and cancellation");
    }

    public static void RunNative(string model, string runtime)
    {
        NativeLibrary.SetDllImportResolver(typeof(NativeZenzEvaluator).Assembly, (name, _, _) =>
            name == "meltype_zenz" ? NativeLibrary.Load(Path.GetFullPath(runtime)) : IntPtr.Zero);
        using var evaluator = new NativeZenzEvaluator(Path.GetFullPath(model));
        var elapsed = Stopwatch.StartNew();
        evaluator.WarmUpAsync().GetAwaiter().GetResult();
        Console.WriteLine($"PASS: asynchronous native model warmup ({elapsed.ElapsedMilliseconds}ms)");
        elapsed.Restart();
        var japanese = evaluator.EvaluateAsync(new("にほんご", "", "", ["日本語", "ニホンゴ"]), CancellationToken.None).GetAwaiter().GetResult();
        Equal("日本語", japanese);
        Console.WriteLine($"PASS: native managed Japanese generation ({elapsed.ElapsedMilliseconds}ms after warmup)");
        elapsed.Restart();
        var correction = evaluator.EvaluateAsync(new("おねがいします", "", "", ["onegaishimsu", "お願いします", "おねがいします"], RomanTypo: true), CancellationToken.None).GetAwaiter().GetResult();
        if (correction is not ("onegaishimsu" or "お願いします" or "おねがいします")) throw new Exception("Native candidate constraint failed");
        Console.WriteLine($"PASS: native bounded typo choice = {correction} ({elapsed.ElapsedMilliseconds}ms)");
        using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
        Equal(null, evaluator.EvaluateAsync(new("にほんご", "", "", ["日本語", "ニホンゴ"]), cancelled.Token).GetAwaiter().GetResult());
    }
}
