// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.Concurrent;
using Meltype.AndroidCore;
using Meltype.Composition;

internal sealed class ZenzReviewFixture : IDisposable
{
    private readonly ConcurrentQueue<Action> _updates = new();
    public readonly TaskCompletionSource<ContextRequest> Request = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public readonly TaskCompletionSource<string?> Answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public CancellationToken Cancellation { get; private set; }
    public AndroidZenzReview Review { get; }
    public CompositionView Baseline { get; } = new("お願いしmsu", ["候補甲", "候補乙"], 0, false, "") { Clauses = ["お願いしmsu"] };

    public ZenzReviewFixture()
    {
        var mozc = new AndroidMozcConverter(MozcCandidateTests.SingleClause("おねがいします", "お願いします"), learning: false);
        Review = new AndroidZenzReview(new Reviewer(this), mozc, _updates.Enqueue, () => { }, null);
    }

    public void Start() => Review.Observe("onegaishimsu", Baseline, ("おねがいします", true), "前文", "後文");

    public void Drain()
    {
        Action? update = null;
        if (!SpinWait.SpinUntil(() => _updates.TryDequeue(out update), TimeSpan.FromSeconds(5)))
            throw new Exception("Zenz review did not complete");
        update!();
    }

    private sealed class Reviewer(ZenzReviewFixture owner) : IContextEvaluator
    {
        public Task<string?> EvaluateAsync(ContextRequest request, CancellationToken cancellation)
        {
            owner.Cancellation = cancellation;
            owner.Request.TrySetResult(request);
            return owner.Answer.Task;
        }
    }

    public void Dispose() => Review.Dispose();
}
