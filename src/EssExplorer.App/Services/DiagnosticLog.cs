namespace EssExplorer.App.Services;

/// <summary>One problem the app met: when, in which part (such as "saves folder" or "decode"), and what.</summary>
public sealed record DiagnosticEvent(DateTimeOffset At, string Area, string Message);

/// <summary>
/// Problems met since the app started (unreadable saves, decode failures, missing files, settings
/// that could not be read or written), for the diagnostics report. Keeps the latest
/// <see cref="Capacity"/>; an event equal to the previous one is counted, not repeated. Thread-safe,
/// since saves are read on worker threads; no lock is held across an await.
/// </summary>
public sealed class DiagnosticLog(int capacity = 200)
{
    private readonly Lock gate = new();
    private readonly LinkedList<(DiagnosticEvent Event, int Count)> events = new();

    public int Capacity { get; } = capacity;

    /// <summary>Events dropped because the log was full.</summary>
    public int Dropped { get; private set; }

    public void Add(string area, string message, DateTimeOffset? at = null)
    {
        var e = new DiagnosticEvent(at ?? DateTimeOffset.Now, area, message);
        lock (gate)
        {
            if (events.Last is { } last && last.Value.Event.Area == area && last.Value.Event.Message == message)
            {
                last.Value = (last.Value.Event, last.Value.Count + 1);
                return;
            }

            events.AddLast((e, 1));
            if (events.Count > Capacity)
            {
                events.RemoveFirst();
                Dropped++;
            }
        }
    }

    /// <summary>The events kept, oldest first, each with how many times in a row it happened.</summary>
    public IReadOnlyList<(DiagnosticEvent Event, int Count)> Snapshot()
    {
        lock (gate)
        {
            return [.. events];
        }
    }
}
