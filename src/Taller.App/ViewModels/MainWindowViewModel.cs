using CommunityToolkit.Mvvm.ComponentModel;
using Taller.Core.Sql;

namespace Taller.App.ViewModels;

public sealed partial class MainWindowViewModel : ObservableObject
{
    public const int LogsTab = 2;
    public const int BackupsTab = 3;

    private readonly CancellationTokenSource _closing = new();
    private readonly SqlServerLog _sqlLog;
    private Task _sqlLogTask = Task.CompletedTask;

    public MainWindowViewModel(SqlServerViewModel sqlServer, ProjectsViewModel projects, BackupsViewModel backups, MigrationsViewModel migrations,
        SqlServerLog sqlLog)
    {
        (SqlServer, Projects, Backups, Migrations, _sqlLog, Logs) = (sqlServer, projects, backups, migrations, sqlLog, new LogsViewModel(sqlLog.Log));

        Projects.OnProjectsChanged = () =>
        {
            Logs.SetProjects(Projects.Projects.Select(x => new LogSource(x.Name, x.Runner.Log)));
            Backups.SetDatabases(Projects.Databases);
            _ = Migrations.SetSolutionAsync(Projects.Solution);
        };
        Projects.OnShowLog = row =>
        {
            Logs.Selected = Logs.Sources.FirstOrDefault(x => x.Buffer == row.Runner.Log);
            SelectedTab = LogsTab;
        };
    }

    public SqlServerViewModel SqlServer { get; }
    public ProjectsViewModel Projects { get; }
    public BackupsViewModel Backups { get; }
    public MigrationsViewModel Migrations { get; }
    public LogsViewModel Logs { get; }

    [ObservableProperty]
    private int _selectedTab;

    // Los archivos se pueden haber cambiado desde fuera: se releen al entrar.
    partial void OnSelectedTabChanged(int value)
    {
        if (value == BackupsTab)
            _ = Backups.ReloadAsync();
    }

    // Se llaman desde la ventana al abrirse y al cerrarse, como OnInitializedAsync y Dispose en Blazor.
    public Task OpenAsync()
    {
        _sqlLogTask = FollowSqlLogAsync();
        return Task.WhenAll(SqlServer.WatchAsync(_closing.Token), Projects.WatchAsync(_closing.Token));
    }

    /// <summary>Si se cambia el nombre del contenedor, pasa a seguir el log del nuevo.</summary>
    private async Task FollowSqlLogAsync()
    {
        while (!_closing.IsCancellationRequested)
        {
            using var changed = CancellationTokenSource.CreateLinkedTokenSource(_closing.Token);
            void OnChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
            {
                if (e.PropertyName == nameof(SqlServerViewModel.CurrentName))
                    changed.Cancel();
            }
            SqlServer.PropertyChanged += OnChanged;
            await _sqlLog.FollowAsync(SqlServer.CurrentName, changed.Token);
            SqlServer.PropertyChanged -= OnChanged;
            if (!_closing.IsCancellationRequested)
                _sqlLog.Log.Clear();
        }
    }

    /// <summary>Deja de vigilar y espera a que termine «docker logs», para no dejarlo suelto.</summary>
    public async Task CloseAsync()
    {
        await _closing.CancelAsync();
        await Migrations.CancelReadingAsync();
        await _sqlLogTask;
    }
}
