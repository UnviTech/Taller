namespace Taller.Core.Logs;

/// <summary>Number identifica la línea aunque se borren las anteriores.</summary>
public readonly record struct LogLine(long Number, string Text, bool IsError);

/// <summary>Guarda las últimas líneas de un log. Se puede usar desde varios hilos a la vez.</summary>
public sealed class LogBuffer(int capacity = 5000)
{
    private readonly Queue<LogLine> _lines = new();
    private readonly Lock _lock = new();
    private long _next;

    public void Add(string text, bool isError = false)
    {
        lock (_lock)
        {
            _lines.Enqueue(new LogLine(_next++, text, isError));
            if (_lines.Count > capacity)
                _lines.Dequeue();
        }
    }

    public void Clear()
    {
        lock (_lock)
            _lines.Clear();
    }

    /// <summary>Copia de las líneas; con un filtro, solo las que lo contienen (sin distinguir mayúsculas).</summary>
    public IReadOnlyList<LogLine> Snapshot(string? filter = null)
    {
        lock (_lock)
            return string.IsNullOrEmpty(filter)
                ? [.. _lines]
                : [.. _lines.Where(x => x.Text.Contains(filter, StringComparison.CurrentCultureIgnoreCase))];
    }
}
