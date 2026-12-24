using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Taller.Core;
using Taller.Core.Sql;

namespace Taller.App.ViewModels;

/// <summary>
/// Estado y acciones del panel de SQL Server. Un ViewModel es como el @code de un componente de
/// Blazor, pero separado de la vista y sin StateHasChanged: [ObservableProperty] crea una propiedad
/// que avisa sola al cambiar, y [RelayCommand] crea el comando al que se enlaza un botón.
/// </summary>
public sealed partial class SqlServerViewModel(SqlServerContainer container, Settings settings, Func<Task> saveSettings) : ObservableObject
{
    /// <summary>Null mientras no se ha consultado por primera vez.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StateText), nameof(Detail), nameof(Address), nameof(IsReady), nameof(IsStarting), nameof(HasProblem))]
    [NotifyCanExecuteChangedFor(nameof(StartCommand), nameof(StopCommand), nameof(RestartCommand))]
    private ContainerStatus? _status;

    /// <summary>Lo que se está haciendo ahora («Parando…»), o null.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StateText), nameof(Detail), nameof(Address), nameof(IsReady), nameof(IsStarting), nameof(HasProblem))]
    [NotifyCanExecuteChangedFor(nameof(StartCommand), nameof(StopCommand), nameof(RestartCommand), nameof(SaveNameCommand))]
    private string? _action;

    /// <summary>Hay una copia o restauración en marcha: no se puede parar ni cambiar de contenedor.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StopCommand), nameof(RestartCommand), nameof(SaveNameCommand))]
    private bool _inUse;

    [ObservableProperty]
    private string? _error;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveNameCommand))]
    private string _containerName = settings.Container;

    /// <summary>Nombre en uso; ContainerName es lo que hay escrito en la casilla.</summary>
    public string CurrentName => settings.Container;

    public string StateText => Action ?? Status?.State switch
    {
        null => "Consultando…",
        ContainerState.NoDocker => "Sin Docker",
        ContainerState.Missing => "No existe",
        ContainerState.Stopped => "Parado",
        ContainerState.Starting => "Arrancando",
        _ => "Listo",
    };

    public string? Detail => Action is null ? Status?.Detail : "Puede tardar unos segundos.";
    public string? Address => Action is null ? Status?.Address : null;
    public bool IsReady => Action is null && Status?.State == ContainerState.Ready;
    public bool IsStarting => Action is not null || Status?.State == ContainerState.Starting;
    public bool HasProblem => Action is null && Status?.State is ContainerState.NoDocker or ContainerState.Missing;

    private bool CanStart => Action is null && Status?.State == ContainerState.Stopped;
    private bool CanStop => Action is null && !InUse && Status?.State is ContainerState.Starting or ContainerState.Ready;
    private bool CanSaveName => Action is null && !InUse && ContainerName.Trim() != settings.Container;

    /// <summary>Actualiza el estado hasta que se cancela, al cerrar la ventana.</summary>
    public async Task WatchAsync(CancellationToken ct)
    {
        try
        {
            while (true)
            {
                await RefreshAsync(ct);
                // Mientras arranca se mira más a menudo, para que «Listo» aparezca pronto.
                await Task.Delay(TimeSpan.FromSeconds(Status?.State == ContainerState.Starting ? 1 : 3), ct);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    [RelayCommand]
    private async Task RefreshAsync(CancellationToken ct)
    {
        if (Action is not null)
            return;
        var name = settings.Container;
        ContainerStatus status;
        try
        {
            status = await container.GetStatusAsync(name, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            status = new ContainerStatus(ContainerState.NoDocker, ex.Message);
        }
        // Si mientras tanto se ha pulsado un botón o cambiado el nombre, esta respuesta ya no vale.
        if (Action is null && name == settings.Container)
            Status = status;
    }

    [RelayCommand(CanExecute = nameof(CanStart))]
    private Task StartAsync(CancellationToken ct) => ActAsync("Arrancando…", container.StartAsync, ct);

    [RelayCommand(CanExecute = nameof(CanStop))]
    private Task StopAsync(CancellationToken ct) => ActAsync("Parando…", container.StopAsync, ct);

    [RelayCommand(CanExecute = nameof(CanStop))]
    private Task RestartAsync(CancellationToken ct) => ActAsync("Reiniciando…", container.RestartAsync, ct);

    private async Task ActAsync(string text, Func<string, CancellationToken, Task> action, CancellationToken ct)
    {
        Error = null;
        Action = text;
        try
        {
            await action(settings.Container, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Error = ex.Message;
        }
        finally
        {
            Action = null;
        }
        await RefreshAsync(ct);
    }

    [RelayCommand(CanExecute = nameof(CanSaveName))]
    private async Task SaveNameAsync()
    {
        var name = ContainerName.Trim();
        if (!SqlServerContainer.IsValidName(name))
        {
            Error = "El nombre del contenedor no es válido. Usa letras sin acento, números, guiones, puntos o guiones bajos.";
            return;
        }

        Error = null;
        ContainerName = settings.Container = name;
        Status = null;
        OnPropertyChanged(nameof(CurrentName));
        SaveNameCommand.NotifyCanExecuteChanged();
        try
        {
            await saveSettings();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Error = $"No se han podido guardar los ajustes: {ex.Message} El nombre vale hasta que cierres Taller.";
        }
        await RefreshAsync(CancellationToken.None);
    }

    [RelayCommand]
    private void DismissError() => Error = null;
}
