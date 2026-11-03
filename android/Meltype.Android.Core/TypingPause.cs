namespace Meltype.AndroidCore;

// Ephemeral rhythm, measured at input receipt rather than worker processing time.
public sealed class TypingPause
{
    readonly Queue<long> intervals = new();
    long? last;
    public long? Due { get; private set; }
    // Device timing: the old 2.5x wait consumed almost the entire pre-commit pause.
    public int DelayMilliseconds => intervals.Count == 0 ? 180 :
        (int)Math.Clamp(intervals.Order().ElementAt(intervals.Count / 2), 150, 350);
    public void Record(long timestamp)
    {
        if (last is { } previous && timestamp - previous is >= 30 and <= 2000)
        {
            intervals.Enqueue(timestamp - previous);
            if (intervals.Count > 8) intervals.Dequeue();
        }
        last = timestamp;
        Due = timestamp + DelayMilliseconds;
    }
    public bool Take(long now)
    {
        if (Due is not { } due || now < due) return false;
        Cancel(); return true;
    }
    public void Cancel() { Due = last = null; }
    public void Reset() { Cancel(); intervals.Clear(); }
}
