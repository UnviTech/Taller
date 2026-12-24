using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Taller.Core;
using Taller.Core.Backups;
using Taller.Core.Data;
using Taller.Core.Logs;
using Taller.Core.Migrations;
using Taller.Core.Projects;

namespace Taller.App.ViewModels;

public sealed record MigrationRow(Migration Migration)
{
    public string Name => Migration.Name;
    public string Id => Migration.Id;
    public bool IsApplied => Migration.State == MigrationState.Applied;
    public bool IsPending => Migration.State == MigrationState.Pending;
    public string StateText => Migration.State switch
    {
        MigrationState.Applied => "Aplicada",
        MigrationState.Pending => "Pendiente",
        _ => "Desconocida",
    };
}

public sealed partial class MigrationsViewModel : ObservableObject
{
    private readonly EfMigrations _ef;
    private readonly DatabaseBackups _backups;
    private readonly SqlServerViewModel _sqlServer;
    private readonly Redactor _redactor;
    private readonly Settings _settings;
    private readonly Func<Task> _saveSettings;
    private readonly LogBuffer _output = new();

    private SolutionInfo? _solution;
    private CancellationTokenSource _reading = new();
    private bool _loading;

    public MigrationsViewModel(EfMigrations ef, DatabaseBackups backups, SqlServerViewModel sqlServer, Redactor redactor,
        Settings settings, Func<Task> saveSettings)
    {
        (_ef, _backups, _sqlServer, _redactor, _settings, _saveSettings) = (ef, backups, sqlServer, redactor, settings, saveSettings);
        Output = new LogsViewModel(_output, "dotnet ef");
        sqlServer.PropertyChanged += OnSqlServerChanged;
    }

    public ObservableCollection<ProjectInfo> Projects { get; } = [];
    public ObservableCollection<MigrationRow> Rows { get; } = [];
    public LogsViewModel Output { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Hint))]
    [NotifyCanExecuteChangedFor(nameof(ReadCommand))]
    private ProjectInfo? _migrations;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Hint))]
    [NotifyCanExecuteChangedFor(nameof(ReadCommand))]
    private ProjectInfo? _startup;

    /// <summary>Última consulta, o null si no se ha hecho o ya no vale.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Hint), nameof(TargetText))]
    [NotifyCanExecuteChangedFor(nameof(ApplyCommand))]
    private MigrationList? _list;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBusy), nameof(CanChoose), nameof(Hint))]
    [NotifyCanExecuteChangedFor(nameof(ReadCommand), nameof(ApplyCommand))]
    private string? _action;

    /// <summary>Se están aplicando: no se puede cerrar Taller.</summary>
    public bool IsApplying { get; private set; }

    [ObservableProperty]
    private string? _error;

    [ObservableProperty]
    private string? _done;

    public bool IsBusy => Action is not null;
    public bool CanChoose => !IsBusy;
    public string? TargetText => List is { Target: var target } ? $"Base «{target.Database}» en {target.Server}" : null;

    public string? Hint
    {
        get
        {
            if (IsBusy)
                return null;
            if (Migrations is null || Startup is null)
                return "No se han encontrado los dos proyectos. Elige el que tiene las migraciones y el de inicio.";
            if (List is null)
                return "«Consultar» compila el proyecto de inicio y mira en la base cuáles están aplicadas. No cambia nada.";
            if (List.Migrations.Count == 0)
                return "El proyecto no tiene ninguna migración.";
            if (List.IsUnknown)
                return "La base no responde, y no se sabe cuáles están aplicadas. Arráncala y vuelve a consultar.";
            return List.Pending.Count switch
            {
                0 => "Todas están aplicadas.",
                1 => "Hay 1 pendiente.",
                var count => $"Hay {count} pendientes.",
            };
        }
    }

    /// <summary>Pregunta antes de aplicar. La pone la vista.</summary>
    public Func<string, Task<bool>>? Confirm { get; set; }

    private bool CanRead => !IsBusy && Migrations is not null && Startup is not null;
    // InUse: hay una copia o restauración en marcha, y no se deben mezclar.
    private bool CanApply => !IsBusy && !_sqlServer.InUse && List is { IsUnknown: false, Pending.Count: > 0 };

    public async Task SetSolutionAsync(SolutionInfo? solution)
    {
        await _reading.CancelAsync();
        _solution = solution;
        _loading = true;
        Projects.Clear();
        (Migrations, Startup) = (null, null);
        foreach (var project in solution?.Projects ?? [])
            Projects.Add(project);
        Forget();

        if (solution is not null)
        {
            var (migrations, startup) = await EfProjects.DetectAsync(solution.Projects);
            if (_solution != solution)
                return;
            // Lo elegido a mano manda, si esos proyectos siguen en la solución.
            var saved = _settings.Migrations.GetValueOrDefault(solution.Path);
            Migrations = Projects.FirstOrDefault(x => x.Path == saved?.Migrations) ?? migrations;
            Startup = Projects.FirstOrDefault(x => x.Path == saved?.Startup) ?? startup;
        }
        _loading = false;
    }

    partial void OnMigrationsChanged(ProjectInfo? value) => OnProjectChosen();
    partial void OnStartupChanged(ProjectInfo? value) => OnProjectChosen();

    private void OnProjectChosen()
    {
        if (_loading)
            return;
        Forget();
        if (_solution is not null && Migrations is not null && Startup is not null)
        {
            _settings.Migrations[_solution.Path] = new MigrationProjects(Migrations.Path, Startup.Path);
            _ = SaveAsync();
        }
    }

    private async Task SaveAsync()
    {
        try
        {
            await _saveSettings();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Error = $"No se han podido guardar los ajustes: {ex.Message}";
        }
    }

    // Lo consultado era de otros proyectos.
    private void Forget()
    {
        List = null;
        Rows.Clear();
        (Error, Done) = (null, null);
    }

    [RelayCommand(CanExecute = nameof(CanRead))]
    private async Task ReadAsync()
    {
        (Error, Done) = (null, null);
        _output.Clear();
        await RunAsync("Compilando y consultando…", RefreshAsync);
    }

    private async Task RefreshAsync()
    {
        var solution = _solution!;
        var projects = CurrentProjects();
        _reading = new CancellationTokenSource();
        try
        {
            // Registra las contraseñas antes de ejecutar nada, para que se tapen si salieran en la salida.
            await ProjectConfiguration.FindConnectionsAsync(projects.Startup, _redactor);
            var list = await _ef.ReadAsync(projects, _output.Add, _reading.Token);
            if (_solution != solution)
                return;
            List = list;
            Rows.Clear();
            // Las últimas arriba, que son las que interesan.
            foreach (var migration in list.Migrations.Reverse())
                Rows.Add(new MigrationRow(migration));
        }
        catch (OperationCanceledException)
        {
            // Se ha cambiado de solución o se está cerrando Taller.
        }
        catch
        {
            // Una lista antigua junto a un error confundiría.
            List = null;
            Rows.Clear();
            throw;
        }
    }

    private EfProjects CurrentProjects() => new(Path.GetDirectoryName(_solution!.Path)!, Migrations!, Startup!);

    // AllowConcurrentExecutions: para que el botón no pierda el foco durante la pregunta. Véase BackupsViewModel.
    [RelayCommand(CanExecute = nameof(CanApply), AllowConcurrentExecutions = true)]
    private async Task ApplyAsync()
    {
        var (list, projects) = (List!, CurrentProjects());
        if (Confirm is null || !await Confirm(Question(list)))
            return;
        if (!CanApply || List != list)
        {
            Error = "La situación ha cambiado mientras se preguntaba y no se ha aplicado nada. Vuelve a consultar.";
            return;
        }

        (Error, Done) = (null, null);
        _output.Clear();
        await RunAsync("Preparando…", async () =>
        {
            BackupFile? backup = null;
            (IsApplying, _sqlServer.InUse) = (true, true);
            try
            {
                backup = await BackUpAsync(list.Target, projects.Startup);
                Action = "Aplicando las migraciones…";
                await _ef.ApplyAsync(projects, _output.Add);
            }
            catch (TallerException ex) when (backup is not null)
            {
                throw new TallerException(ex.Problem, $"{ex.Advice} Tienes el estado anterior en la copia de las {backup.CreatedAt:HH:mm:ss}, en la pestaña Copias.", ex);
            }
            finally
            {
                (IsApplying, _sqlServer.InUse) = (false, false);
            }

            Done = (list.Pending.Count == 1 ? "1 migración aplicada" : $"{list.Pending.Count} migraciones aplicadas") + $" en «{list.Target.Database}»."
                + (backup is null ? "" : $" El estado anterior está en la copia de las {backup.CreatedAt:HH:mm:ss}.");
            Action = "Comprobando el resultado…";
            await RefreshAsync();
        });
    }

    private static bool NeedsBackup(EfTarget target) => target.IsSqlServer && target.ToConnection().IsLocal;

    private static string Question(MigrationList list)
    {
        var names = list.Pending.Select(x => $"  · {x.Name}").ToList();
        if (names.Count > 8)
            names = [.. names.Take(7), $"  · y {names.Count - 7} más"];
        return $"Vas a cambiar la base «{list.Target.Database}» del servidor {list.Target.Server}.\n\n"
            + $"Migraciones pendientes:\n{string.Join('\n', names)}\n\n"
            + (NeedsBackup(list.Target)
                ? "Si la base ya existe, antes se guardará una copia. Si la copia falla, no se aplicará nada."
                : "Atención: esta base no es un SQL Server de este equipo y Taller NO puede hacer antes una copia.");
    }

    private async Task<BackupFile?> BackUpAsync(EfTarget target, ProjectInfo startup)
    {
        if (!NeedsBackup(target))
            return null;
        // EF no da la contraseña: se busca en el proyecto la conexión que va a esa misma base.
        var connection = target.FindIn(await ProjectConfiguration.FindConnectionsAsync(startup, _redactor))
            ?? throw new TallerException("No se ha aplicado nada: no se encuentra la cadena de conexión para hacer antes la copia.",
                "Taller la busca en los user secrets y en appsettings del proyecto de inicio.");
        try
        {
            return await _backups.CreateIfExistsAsync(_sqlServer.CurrentName, connection, BackupKind.BeforeMigration,
                new Progress<string>(step =>
                {
                    if (IsBusy && IsApplying)
                        Action = step;
                }));
        }
        catch (TallerException ex)
        {
            throw new TallerException($"No se ha aplicado nada, porque ha fallado la copia previa. {ex.Problem}", ex.Advice, ex);
        }
    }

    private async Task RunAsync(string first, Func<Task> work)
    {
        Action = first;
        try
        {
            await work();
        }
        catch (Exception ex)
        {
            Error = ex.Message;
        }
        finally
        {
            Action = null;
        }
    }

    /// <summary>Corta una consulta en marcha, al cerrar la ventana.</summary>
    public Task CancelReadingAsync() => _reading.CancelAsync();

    private void OnSqlServerChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SqlServerViewModel.InUse))
            ApplyCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private void DismissError() => Error = null;
}
