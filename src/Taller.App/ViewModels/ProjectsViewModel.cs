using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Taller.Core;
using Taller.Core.Data;
using Taller.Core.Processes;
using Taller.Core.Projects;

namespace Taller.App.ViewModels;

public sealed record SolutionChoice(string Path)
{
    public string Name => System.IO.Path.GetFileNameWithoutExtension(Path);
    public string Folder => System.IO.Path.GetDirectoryName(Path)!
        .Replace(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "~");
}

public sealed partial class ProjectsViewModel(ICommandRunner tools, Redactor redactor, Settings settings, Func<Task> saveSettings) : ObservableObject
{
    private bool _loading;

    /// <summary>ObservableCollection avisa a la vista cuando se añade o quita algo.</summary>
    public ObservableCollection<SolutionChoice> Solutions { get; } = [];
    public ObservableCollection<ProjectRowViewModel> Projects { get; } = [];

    public SolutionInfo? Solution { get; private set; }
    /// <summary>Bases de datos que usan los proyectos de la solución.</summary>
    public List<DatabaseChoice> Databases { get; } = [];

    [ObservableProperty]
    private SolutionChoice? _selected;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProjects))]
    private string? _message = "Buscando soluciones…";

    [ObservableProperty]
    private string? _error;

    public bool HasProjects => Projects.Count > 0;
    /// <summary>Cambiar de solución con proyectos en marcha los dejaría sin control.</summary>
    public bool CanChangeSolution => !Projects.Any(x => x.Runner.IsOwned || x.IsStarting);
    public IReadOnlyList<ProjectRowViewModel> Owned => [.. Projects.Where(x => x.Runner.IsOwned)];

    public Action<ProjectRowViewModel>? OnShowLog { get; set; }
    public Action? OnProjectsChanged { get; set; }

    /// <summary>Busca las soluciones, abre la última y vigila los proyectos hasta que se cancela.</summary>
    public async Task WatchAsync(CancellationToken ct)
    {
        try
        {
            var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "RiderProjects");
            foreach (var path in await SolutionInfo.FindAsync(root, ct: ct))
                Solutions.Add(new SolutionChoice(path));

            var last = settings.LastSolution is { } saved && File.Exists(saved) ? saved : Solutions.FirstOrDefault()?.Path;
            if (last is not null)
                await OpenSolutionAsync(last);
            else
                Message = "No hay soluciones en ~/RiderProjects. Pulsa «Elegir…» para abrir la tuya.";

            while (true)
            {
                await RefreshAsync(ct);
                await Task.Delay(TimeSpan.FromSeconds(1), ct);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task RefreshAsync(CancellationToken ct)
    {
        try
        {
            var listening = await Ports.GetListeningAsync();
            // A la vez: que uno tarde en contestar no retrasa a los demás.
            await Task.WhenAll(Projects.ToList().Select(async row =>
            {
                var before = (row.Runner.State, row.Runner.Detail);
                await row.Runner.RefreshAsync(listening, ct);
                if (before != (row.Runner.State, row.Runner.Detail))
                    Notify(row);
            }));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Error = ex.Message;
        }
    }

    // Lo llama el generador cuando se elige otra solución en el desplegable.
    partial void OnSelectedChanged(SolutionChoice? value)
    {
        if (!_loading && value is not null)
            _ = OpenSolutionAsync(value.Path);
    }

    public async Task OpenSolutionAsync(string path)
    {
        if (_loading || !CanChangeSolution)
            return;
        _loading = true;
        try
        {
            if (Solutions.FirstOrDefault(x => x.Path == path) is not { } choice)
                Solutions.Add(choice = new SolutionChoice(path));
            Selected = choice;
            Error = null;
            Projects.Clear();
            Databases.Clear();
            Solution = null;
            Message = "Leyendo la solución…";

            var solution = await SolutionInfo.ReadAsync(path);
            Solution = solution;
            var warnings = solution.Warnings.ToList();
            foreach (var project in solution.Projects.Where(x => x.IsRunnable))
            {
                try
                {
                    // Además de encontrarlas, registra sus contraseñas para taparlas en el log.
                    AddDatabases(project, await ProjectConfiguration.FindConnectionsAsync(project, redactor));
                }
                catch (TallerException ex)
                {
                    warnings.Add(ex.Message);
                }
                var mode = settings.RunModes.GetValueOrDefault(project.Path);
                Projects.Add(new ProjectRowViewModel(new ProjectRunner(project, tools, redactor), mode, this));
            }

            Message = Projects.Count == 0 ? "Esta solución no tiene proyectos que se puedan ejecutar." : null;
            Error = warnings.Count > 0 ? string.Join('\n', warnings) : null;
            settings.LastSolution = path;
            await SaveAsync();
        }
        catch (TallerException ex)
        {
            Message = "No se ha podido abrir la solución.";
            Error = ex.Message;
        }
        finally
        {
            _loading = false;
            OnProjectsChanged?.Invoke();
        }
    }

    private void AddDatabases(ProjectInfo project, IEnumerable<FoundConnection> connections)
    {
        foreach (var connection in connections)
        {
            try
            {
                Databases.Add(new DatabaseChoice(connection.Parse(), project.Name));
            }
            catch (TallerException)
            {
                // No es de SQL Server (Redis, SQLite…): aquí no pinta nada.
            }
        }
    }

    internal async Task RunAsync(ProjectRowViewModel row, Func<Task> action)
    {
        Error = null;
        try
        {
            var task = action();
            Notify(row); // Para que se vea «Arrancando» o «Parando» desde el primer momento.
            await task;
        }
        catch (TallerException ex)
        {
            Error = ex.Message;
        }
        Notify(row);
    }

    public Task StopAllAsync() => Task.WhenAll(Owned.Select(x => RunAsync(x, x.Runner.StopAsync)));

    internal void RememberMode(ProjectRowViewModel row)
    {
        settings.RunModes[row.Runner.Project.Path] = row.Mode;
        _ = SaveAsync();
    }

    private async Task SaveAsync()
    {
        try
        {
            await saveSettings();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Error = $"No se han podido guardar los ajustes: {ex.Message}";
        }
    }

    private void Notify(ProjectRowViewModel row)
    {
        row.NotifyChanged();
        OnPropertyChanged(nameof(CanChangeSolution));
    }

    [RelayCommand]
    private void DismissError() => Error = null;
}
