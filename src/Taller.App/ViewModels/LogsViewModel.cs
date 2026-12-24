using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Taller.Core.Logs;

namespace Taller.App.ViewModels;

public sealed record LogSource(string Name, LogBuffer Buffer);

/// <summary>
/// Muestra uno de los logs. Mientras se sigue el final se van añadiendo las líneas nuevas; si se
/// sube a leer, la lista se congela y así nada se mueve. Lo nuevo no se pierde: queda en el LogBuffer.
/// </summary>
public sealed partial class LogsViewModel : ObservableObject
{
    private long _next;

    /// <param name="onlyName">Si solo va a tener este log, su nombre: así no se ofrece elegir.</param>
    public LogsViewModel(LogBuffer first, string? onlyName = null)
    {
        Sources = [new LogSource(onlyName ?? "SQL Server", first)];
        CanChoose = onlyName is null;
        _selected = Sources[0];
    }

    public bool CanChoose { get; }

    public ObservableCollection<LogSource> Sources { get; }

    [ObservableProperty]
    private LogSource? _selected;

    [ObservableProperty]
    private string _filter = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FollowText))]
    private bool _isFollowing = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FollowText))]
    private long _pending;

    [ObservableProperty]
    private ObservableCollection<LogLine> _lines = [];

    public string FollowText => IsFollowing || Pending == 0 ? "Seguir el final" : $"Seguir el final ({Pending} nuevas)";

    /// <summary>Se han añadido líneas y toca bajar al final.</summary>
    public event Action? ScrollToEndRequested;

    public void SetProjects(IEnumerable<LogSource> projects)
    {
        while (Sources.Count > 1)
            Sources.RemoveAt(1);
        foreach (var source in projects)
            Sources.Add(source);
        Selected ??= Sources[0];
    }

    partial void OnSelectedChanged(LogSource? value)
    {
        IsFollowing = true;
        Rebuild();
    }

    partial void OnFilterChanged(string value) => Rebuild();

    partial void OnIsFollowingChanged(bool value)
    {
        if (value)
            Update();
    }

    /// <summary>La vista lo llama varias veces por segundo mientras se ve. Agrupar evita repintar por cada línea.</summary>
    public void Update()
    {
        if (Selected is not { } source)
            return;
        var (added, first, next) = source.Buffer.ReadFrom(_next);
        if (!IsFollowing)
        {
            Pending = next - _next;
            return;
        }

        Pending = 0;
        if (added.Count > 500)
        {
            Rebuild();
            return;
        }
        while (Lines.Count > 0 && Lines[0].Number < first)
            Lines.RemoveAt(0);
        foreach (var line in added.Where(Matches))
            Lines.Add(line);
        _next = next;
        ScrollToEndRequested?.Invoke();
    }

    private void Rebuild()
    {
        var (all, _, next) = Selected?.Buffer.ReadFrom(0) ?? ([], 0, 0);
        Lines = new ObservableCollection<LogLine>(all.Where(Matches));
        _next = next;
        Pending = 0;
        if (IsFollowing)
            ScrollToEndRequested?.Invoke();
    }

    private bool Matches(LogLine line) =>
        Filter.Length == 0 || line.Text.Contains(Filter, StringComparison.CurrentCultureIgnoreCase);

    /// <summary>Texto para copiar: las líneas elegidas, en su orden, o todas si no hay ninguna.</summary>
    public string GetText(IEnumerable<LogLine> selected)
    {
        var chosen = selected.OrderBy(x => x.Number).ToList();
        return string.Join('\n', (chosen.Count > 0 ? chosen : [.. Lines]).Select(x => x.Text));
    }

    [RelayCommand]
    private void Clear()
    {
        Selected?.Buffer.Clear();
        Rebuild();
        IsFollowing = true;
    }
}
