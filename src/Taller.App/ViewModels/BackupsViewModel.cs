using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Taller.Core.Backups;
using Taller.Core.Data;

namespace Taller.App.ViewModels;

/// <param name="Origin">Proyecto del que ha salido la conexión.</param>
public sealed record DatabaseChoice(ConnectionInfo Connection, string Origin)
{
    public string Name => Connection.Database.Length == 0 ? "(sin base)" : Connection.Database;
    public string Detail => $"{Connection.Server} · {Origin}";
}

public sealed record BackupRow(BackupFile File)
{
    private static readonly CultureInfo Spanish = CultureInfo.GetCultureInfo("es-ES");

    public string Date => File.CreatedAt.ToString("dd/MM/yyyy HH:mm:ss", CultureInfo.InvariantCulture);
    public string Size => File.Size < 1024 * 1024
        ? $"{Math.Max(1, File.Size / 1024)} KB"
        : (File.Size / 1024d / 1024d).ToString("N1", Spanish) + " MB";
    public string Kind => File.Kind switch
    {
        BackupKind.BeforeRestore => "Automática, antes de restaurar",
        BackupKind.BeforeMigration => "Automática, antes de migrar",
        _ => "",
    };
}

public sealed partial class BackupsViewModel : ObservableObject
{
    private readonly DatabaseBackups _backups;
    private readonly SqlServerViewModel _sqlServer;

    public BackupsViewModel(DatabaseBackups backups, SqlServerViewModel sqlServer)
    {
        (_backups, _sqlServer) = (backups, sqlServer);
        // Los botones dependen de que SQL Server esté listo, y eso lo sabe el otro ViewModel.
        sqlServer.PropertyChanged += OnSqlServerChanged;
    }

    public ObservableCollection<DatabaseChoice> Databases { get; } = [];
    public ObservableCollection<BackupRow> Rows { get; } = [];
    public string Folder => _backups.Folder;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Hint))]
    [NotifyCanExecuteChangedFor(nameof(CreateCommand), nameof(RestoreCommand))]
    private DatabaseChoice? _selected;

    /// <summary>Paso que se está haciendo («Creando la copia…»), o null.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBusy), nameof(CanChoose), nameof(Hint))]
    [NotifyCanExecuteChangedFor(nameof(CreateCommand), nameof(RestoreCommand))]
    private string? _action;

    [ObservableProperty]
    private string? _error;

    /// <summary>Resultado de la última operación que ha ido bien.</summary>
    [ObservableProperty]
    private string? _done;

    public bool IsBusy => Action is not null;
    public bool CanChoose => !IsBusy;

    /// <summary>Por qué no se puede usar la base elegida, o qué falta.</summary>
    public string? Hint
    {
        get
        {
            if (IsBusy)
                return null;
            if (Selected is null)
                return "La solución abierta en Proyectos no tiene ninguna conexión a SQL Server.";
            if (DatabaseBackups.WhyNotAllowed(Selected.Connection) is { } reason)
                return reason;
            if (!_sqlServer.IsReady)
                return "Para crear o restaurar copias, SQL Server tiene que estar listo.";
            return Rows.Count == 0 ? "Todavía no hay copias de esta base." : null;
        }
    }

    /// <summary>Pregunta antes de restaurar. La pone la vista, que es quien puede abrir una ventana.</summary>
    public Func<string, Task<bool>>? Confirm { get; set; }

    // InUse: se están aplicando migraciones, y no se deben mezclar.
    private bool CanCreate => !IsBusy && !_sqlServer.InUse && _sqlServer.IsReady && Selected is not null
        && DatabaseBackups.WhyNotAllowed(Selected.Connection) is null;
    private bool CanRestore(BackupRow? row) => CanCreate;

    public void SetDatabases(IEnumerable<DatabaseChoice> databases)
    {
        Databases.Clear();
        // Varios proyectos suelen compartir la misma base.
        foreach (var database in databases.DistinctBy(x => (x.Connection.Server.ToLowerInvariant(), x.Connection.Database.ToLowerInvariant())))
            Databases.Add(database);
        Selected = Databases.FirstOrDefault();
    }

    partial void OnSelectedChanged(DatabaseChoice? value)
    {
        (Error, Done) = (null, null);
        _ = ReloadAsync();
    }

    /// <summary>Vuelve a leer la carpeta.</summary>
    public async Task ReloadAsync()
    {
        var selected = Selected;
        IReadOnlyList<BackupFile> files = [];
        try
        {
            if (selected is not null)
                files = await BackupFile.ListAsync(Folder, selected.Connection.Database);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Error = $"No se puede leer la carpeta de copias: {ex.Message}";
        }
        // Si mientras tanto se ha elegido otra base, esta lista ya no vale.
        if (selected != Selected)
            return;
        Rows.Clear();
        foreach (var file in files)
            Rows.Add(new BackupRow(file));
        OnPropertyChanged(nameof(Hint));
    }

    [RelayCommand(CanExecute = nameof(CanCreate))]
    private Task CreateAsync()
    {
        var connection = Selected!.Connection;
        return RunAsync("Creando la copia…", async progress =>
        {
            var backup = await _backups.CreateAsync(_sqlServer.CurrentName, connection, progress: progress);
            return $"Copia de «{connection.Database}» creada y comprobada ({new BackupRow(backup).Size}).";
        });
    }

    // Por defecto el botón se desactiva mientras dura el método, también durante la pregunta, y al cancelar
    // se habría perdido el foco. De que no se repita ya se encarga CanCreate.
    [RelayCommand(CanExecute = nameof(CanRestore), AllowConcurrentExecutions = true)]
    private async Task RestoreAsync(BackupRow row)
    {
        // Se guarda antes de preguntar: se restaura lo que se ha confirmado, pase lo que pase detrás.
        var connection = Selected!.Connection;
        if (Confirm is null || !await Confirm(
                $"Vas a sustituir la base «{connection.Database}» de {connection.Server} por su copia del {row.Date}.\n\n"
                + "Se perderán los cambios hechos después de esa fecha y se cortarán las conexiones abiertas. "
                + "Antes se guardará una copia automática del estado actual."))
            return;
        if (!CanCreate)
        {
            Error = "SQL Server ha dejado de estar disponible y no se ha restaurado nada.";
            return;
        }

        await RunAsync("Comprobando la copia…", async progress =>
        {
            var result = await _backups.RestoreAsync(_sqlServer.CurrentName, connection, row.File, progress);
            return $"«{connection.Database}» restaurada con la copia del {row.Date}."
                + (result.Backup is { } saved ? $" El estado anterior está en la copia de las {saved.CreatedAt:HH:mm:ss}." : "");
        });
    }

    private async Task RunAsync(string first, Func<IProgress<string>, Task<string>> work)
    {
        (Error, Done, Action) = (null, null, first);
        _sqlServer.InUse = true; // Parar SQL Server a medias estropearía la operación.
        try
        {
            // Progress lleva cada aviso al hilo de la ventana. Uno que llegue tarde ya no cuenta.
            Done = await work(new Progress<string>(step =>
            {
                if (IsBusy)
                    Action = step;
            }));
        }
        catch (Exception ex)
        {
            Error = ex.Message;
        }
        finally
        {
            _sqlServer.InUse = false;
            Action = null;
        }
        await ReloadAsync();
    }

    private void OnSqlServerChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(SqlServerViewModel.IsReady) or nameof(SqlServerViewModel.InUse)))
            return;
        OnPropertyChanged(nameof(Hint));
        CreateCommand.NotifyCanExecuteChanged();
        RestoreCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private void DismissError() => Error = null;
}
