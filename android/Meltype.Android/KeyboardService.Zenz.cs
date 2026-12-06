// SPDX-License-Identifier: GPL-3.0-or-later
using Meltype.AndroidCore;
using Meltype.Composition;
namespace Meltype.Mobile;

public sealed partial class KeyboardService
{
    private CachedContextEvaluator? _zenzEvaluator;
    private Java.Lang.Runnable? _zenzPoll;
    private long _zenzPollDue;
#if TYPING_TIMING_DIAGNOSTICS
    private bool _jobIsZenzPoll;
#endif
    private IContextEvaluator? ContextEvaluatorForEditor(bool allowLearning)
    {
        _zenzEvaluator?.ClearCaches();
        if (_preferences?.Current.LocalZenz != true)
        {
            _zenzEvaluator?.Dispose(); _zenzEvaluator = null; return null;
        }
        if (!allowLearning) return null;
        if (_zenzEvaluator is null)
        {
            if (!LocalZenz.Available(this)) return null;
            var native = LocalZenz.Create(this);
            _zenzEvaluator = new CachedContextEvaluator(native);
            _ = native.WarmUpAsync();
        }
        return _zenzEvaluator;
    }
    private void ScheduleZenzPoll()
    {
        if (_worker is null) return;
        var now = Environment.TickCount64;
        var delay = _session?.ContextPollDelay(now);
        if (delay is null)
        {
            if (_zenzPoll is not null) _worker.RemoveCallbacks(_zenzPoll);
            _zenzPoll = null; return;
        }
        var due = now + delay.Value;
        if (_zenzPoll is not null && _zenzPollDue <= due) return;
        if (_zenzPoll is not null) _worker.RemoveCallbacks(_zenzPoll);
        _zenzPollDue = due;
        var generation = Volatile.Read(ref _generation);
        _zenzPoll = new Java.Lang.Runnable(() =>
        {
            _zenzPoll = null;
            if (generation != Volatile.Read(ref _generation)) { ScheduleZenzPoll(); return; }
            _jobGeneration = generation;
            // zenzのポーリングはQueueを通らないため、出力が古い入力として破棄されないように揃える。
            _jobInputRevision = Volatile.Read(ref _inputRevision);
#if TYPING_TIMING_DIAGNOSTICS
            _jobIsZenzPoll = true;
            try { if (_session?.PollContextEvaluation(Environment.TickCount64) == true)
                global::Android.Util.Log.Info("MeltypeGodanZenz", "Candidate priority updated"); }
            finally { _jobIsZenzPoll = false; }
#else
            if (_session?.PollContextEvaluation(Environment.TickCount64) == true)
                global::Android.Util.Log.Info("MeltypeGodanZenz", "Candidate priority updated");
#endif
            ScheduleZenzPoll();
        });
        _worker.PostDelayed(_zenzPoll, delay.Value);
    }
}
