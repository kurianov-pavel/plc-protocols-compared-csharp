using System.Diagnostics;

namespace Bench;

/// <summary>
/// Everything one protocol saw in one run: when the driver wrote each step, and when the reader first saw it.
/// All times are Stopwatch ticks of this one process, so the driver and the readers share one clock.
/// </summary>
public sealed class Recorder(string protocol)
{
    private readonly object _sync = new();
    private readonly Dictionary<uint, long> _written = [];
    private readonly Dictionary<uint, long> _seen = [];
    private long _messages;
    private int _reconnects;

    public string Protocol { get; } = protocol;

    /// <summary>The step that the device holds now, as far as the driver knows.</summary>
    public uint LastWritten { get; private set; }

    public void Written(uint step, long ticks)
    {
        lock (_sync)
        {
            _written[step] = ticks;
            LastWritten = step;
        }
    }

    /// <summary>A value of the sequence tag reached the reader. Only the first arrival of a step counts.</summary>
    public void Seen(uint step)
    {
        long ticks = Stopwatch.GetTimestamp();
        lock (_sync) _seen.TryAdd(step, ticks);
    }

    /// <summary>One poll, or one notification message from the device.</summary>
    public void Message() => Interlocked.Increment(ref _messages);

    public void Reconnected() => Interlocked.Increment(ref _reconnects);

    public long Messages => Interlocked.Read(ref _messages);
    public int Reconnects => Volatile.Read(ref _reconnects);

    public bool HasSeen(uint step)
    {
        lock (_sync) return _seen.ContainsKey(step);
    }

    public void Reset()
    {
        lock (_sync)
        {
            _written.Clear();
            _seen.Clear();
        }
        Interlocked.Exchange(ref _messages, 0);
        Interlocked.Exchange(ref _reconnects, 0);
    }

    public (Dictionary<uint, long> Written, Dictionary<uint, long> Seen) Snapshot()
    {
        lock (_sync) return (new(_written), new(_seen));
    }
}

public static class Clock
{
    public static double Ms(long fromTicks, long toTicks) => (toTicks - fromTicks) * 1000.0 / Stopwatch.Frequency;
}

public static class Log
{
    public static void Write(string text) => Console.WriteLine($"{DateTime.Now:HH:mm:ss.fff} {text}");
}
