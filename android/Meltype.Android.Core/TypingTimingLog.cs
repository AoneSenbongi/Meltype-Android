using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Meltype.Composition;

namespace Meltype.AndroidCore;

public enum TypingTimingKind { Input = 1, PauseDue = 2, ReviewStart = 3, ReviewEnd = 4, Cancel = 5, Commit = 6, Selection = 7, Reset = 8, ReviewDisplayed = 9 }
public readonly record struct TypingTimingEvent(TypingTimingKind Kind, long TimeMs, long? IntervalMs = null,
    int? DelayMs = null, long? IdleMs = null, long? DurationMs = null, int? Status = null, long? CallId = null, int? Phase = null);

// A bounded one-shot diagnostic sink. It accepts no key, reading, candidate or application strings.
public sealed class TypingTimingLog(string directory, Func<DateTimeOffset>? utcNow = null) : IDisposable
{
    sealed record State(int Version, DateTimeOffset StartedUtc, DateTimeOffset ExpiresUtc, int Run, int ClosedReason = 0);
    readonly object gate = new();
    readonly Func<DateTimeOffset> utc = utcNow ?? (() => DateTimeOffset.UtcNow);
    readonly JsonSerializerOptions options = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
    StreamWriter? writer;
    State? state;
    bool stopped, disposed;
    long epoch, offset, bytes;
    int count;
    string StatePath => Path.Combine(directory, "state.json");
    void SaveState()
    {
        var temporary = StatePath + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(state));
        File.Move(temporary, StatePath, true);
    }
    bool Open(long eventTime)
    {
        if (writer is not null) return true;
        var now = utc();
        var logPath = Path.Combine(directory, "events.jsonl");
        if (File.Exists(StatePath))
        {
            state = JsonSerializer.Deserialize<State>(File.ReadAllText(StatePath));
            if (state is not { Version: 1, ClosedReason: 0 } || state.ExpiresUtc <= state.StartedUtc || state.ExpiresUtc - state.StartedUtc > TimeSpan.FromMinutes(30)) return false;
        }
        else
        {
            if (File.Exists(logPath)) return false;
            state = new(1, now, now.AddMinutes(30), 0);
        }
        if (now >= state.ExpiresUtc) return false;
        bytes = File.Exists(logPath) ? new FileInfo(logPath).Length : 0;
        if (bytes >= 2_000_000) return false;
        count = File.Exists(logPath) ? File.ReadLines(logPath).Take(10001).Count() : 0;
        if (count >= 10000) return false;
        state = state with { Run = state.Run + 1 };
        Directory.CreateDirectory(directory);
        SaveState();
        epoch = eventTime;
        offset = Math.Max(0, (long)(now - state.StartedUtc).TotalMilliseconds);
        writer = new StreamWriter(logPath, append: true, new UTF8Encoding(false)) { NewLine = "\n" };
        return true;
    }
    public bool Record(TypingTimingEvent value)
    {
        lock (gate)
        {
            if (stopped || disposed) return false;
            try
            {
                if (!Open(value.TimeMs)) { stopped = true; return false; }
                if (utc() >= state!.ExpiresUtc || count >= 10000) { Stop(utc() >= state.ExpiresUtc ? 1 : 2); return false; }
                var line = JsonSerializer.Serialize(new
                {
                    version = 1, run = state.Run, sequence = count, elapsedMs = Math.Max(0, offset + value.TimeMs - epoch),
                    kind = (int)value.Kind, intervalMs = value.IntervalMs, delayMs = value.DelayMs, idleMs = value.IdleMs,
                    durationMs = value.DurationMs, status = value.Status, callId = value.CallId, phase = value.Phase
                }, options);
                var size = Encoding.UTF8.GetByteCount(line) + 1;
                if (bytes + size > 2_000_000) { Stop(3); return false; }
                writer!.WriteLine(line); bytes += size; count++;
                if (value.Kind != TypingTimingKind.Input || count % 50 == 0) writer.Flush();
                return true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
            { stopped = true; CloseWriter(); return false; }
        }
    }
    void Stop(int reason)
    {
        CloseWriter(); stopped = true;
        if (state is not null) { state = state with { ClosedReason = reason }; SaveState(); }
    }
    void CloseWriter()
    {
        try { writer?.Dispose(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        finally { writer = null; }
    }
    public void Dispose() { lock (gate) { disposed = true; CloseWriter(); } }
}

internal sealed class TimedContextEvaluator(IContextEvaluator inner, Action<TypingTimingEvent> record, Func<long> clock) : IContextEvaluator
{
    static long nextCall;
    public async Task<string?> EvaluateAsync(ContextRequest request, CancellationToken cancellation)
    {
        var id = Interlocked.Increment(ref nextCall);
        var start = clock();
        var phase = request.KanaConversion ? 1 : 0;
        record(new(TypingTimingKind.ReviewStart, start, CallId: id, Phase: phase));
        try
        {
            var result = await inner.EvaluateAsync(request, cancellation).ConfigureAwait(false);
            var end = clock();
            record(new(TypingTimingKind.ReviewEnd, end, DurationMs: Math.Max(0, end - start),
                Status: cancellation.IsCancellationRequested ? 2 : result is null ? 0 : 1, CallId: id, Phase: phase));
            return result;
        }
        catch
        {
            var end = clock();
            record(new(TypingTimingKind.ReviewEnd, end, DurationMs: Math.Max(0, end - start),
                Status: cancellation.IsCancellationRequested ? 2 : 3, CallId: id, Phase: phase));
            throw;
        }
    }
}
