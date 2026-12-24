using System.Text.RegularExpressions;

namespace Taller.Core.Logs;

public enum LogLevel
{
    Normal,
    Warning,
    Error,
}

/// <summary>Number identifica la línea aunque se borren las anteriores.</summary>
public sealed partial record LogLine(long Number, string Text)
{
    // «fail:» y «warn:» son de ASP.NET Core, «error CS0103:» del compilador y «Error: 18456, Severity» de SQL Server.
    // No se mira si la línea vino por la salida de errores: «dotnet watch» escribe ahí todos sus mensajes.
    [GeneratedRegex(@"^\s*(fail|crit):|\berror [A-Z]{2,}\d+\s*:|^Unhandled exception|\bError: \d+, Severity")]
    private static partial Regex ErrorPattern();

    [GeneratedRegex(@"^\s*warn:|\bwarning [A-Z]{2,}\d+\s*:")]
    private static partial Regex WarningPattern();

    public LogLevel Level { get; } =
        ErrorPattern().IsMatch(Text) ? LogLevel.Error : WarningPattern().IsMatch(Text) ? LogLevel.Warning : LogLevel.Normal;
}

/// <summary>Guarda las últimas líneas de un log. Se puede usar desde varios hilos a la vez.</summary>
public sealed class LogBuffer(int capacity = 5000)
{
    private readonly Queue<LogLine> _lines = new();
    private readonly Lock _lock = new();
    private long _next;

    public void Add(string text)
    {
        lock (_lock)
        {
            _lines.Enqueue(new LogLine(_next++, text));
            if (_lines.Count > capacity)
                _lines.Dequeue();
        }
    }

    public void Clear()
    {
        lock (_lock)
            _lines.Clear();
    }

    /// <summary>
    /// Líneas a partir de un número, para pedir solo las nuevas. First es la más antigua que se conserva
    /// y Next el número que habrá que pedir la próxima vez.
    /// </summary>
    public (IReadOnlyList<LogLine> Lines, long First, long Next) ReadFrom(long number)
    {
        lock (_lock)
        {
            var first = _lines.Count > 0 ? _lines.Peek().Number : _next;
            return (number >= _next ? [] : [.. _lines.Where(x => x.Number >= number)], first, _next);
        }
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
