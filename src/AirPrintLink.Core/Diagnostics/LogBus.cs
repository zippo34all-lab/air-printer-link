namespace AirPrintLink.Core.Diagnostics;

public sealed record LogLine(DateTimeOffset Time, string Level, string Message);

/// <summary>A small in-memory ring buffer of recent log lines, surfaced in the UI's event log.</summary>
public sealed class LogBus
{
    private readonly object _gate = new();
    private readonly LinkedList<LogLine> _lines = new();
    private readonly int _max;

    public event Action<LogLine>? OnLog;

    public LogBus(int max = 200) => _max = max;

    public void Add(string level, string message)
    {
        var line = new LogLine(DateTimeOffset.Now, level, message);
        lock (_gate)
        {
            _lines.AddLast(line);
            while (_lines.Count > _max) _lines.RemoveFirst();
        }
        OnLog?.Invoke(line);
    }

    public IReadOnlyList<LogLine> Recent(int take = 60)
    {
        lock (_gate)
            return _lines.Reverse().Take(take).Reverse().ToList();
    }
}
