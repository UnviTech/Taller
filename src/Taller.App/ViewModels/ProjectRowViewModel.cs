using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Taller.Core;
using Taller.Core.Projects;

namespace Taller.App.ViewModels;

/// <summary>Una fila de la lista de proyectos.</summary>
public sealed partial class ProjectRowViewModel : ObservableObject
{
    private readonly ProjectsViewModel _parent;

    public ProjectRowViewModel(ProjectRunner runner, RunMode mode, ProjectsViewModel parent)
    {
        (Runner, _mode, _parent) = (runner, mode, parent);
    }

    public ProjectRunner Runner { get; }
    public string Name => Runner.Project.Name;
    public Uri? Url => Runner.Project.Profile?.BrowserUrl;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ModeIndex))]
    private RunMode _mode;

    /// <summary>Posición en el desplegable: 0 normal, 1 con recarga.</summary>
    public int ModeIndex
    {
        get => (int)Mode;
        // Al vaciarse la lista el desplegable avisa con -1, que no es una elección.
        set => Mode = value == 1 ? RunMode.Watch : RunMode.Normal;
    }

    public string StateText => Runner.State switch
    {
        RunState.Stopped => "Parado",
        RunState.Starting => "Arrancando",
        RunState.Running => "En marcha",
        RunState.NotResponding => "No responde",
        RunState.External => "Abierto fuera de Taller",
        RunState.Stopping => "Parando…",
        _ => "Error",
    };

    public string Detail => Runner.Detail;
    public bool IsReady => Runner.State is RunState.Running or RunState.External;
    public bool IsStarting => Runner.State is RunState.Starting or RunState.Stopping;
    public bool HasProblem => Runner.State is RunState.NotResponding or RunState.Failed;
    public bool CanOpen => Url is not null && Runner.State is RunState.Running or RunState.External or RunState.NotResponding;
    public bool CanChangeMode => !Runner.IsOwned && Runner.State != RunState.Starting;

    private bool CanStart => Runner.State is RunState.Stopped or RunState.Failed && !Runner.IsOwned;
    private bool CanStop => Runner.IsOwned && Runner.State != RunState.Stopping;

    partial void OnModeChanged(RunMode value) => _parent.RememberMode(this);

    [RelayCommand(CanExecute = nameof(CanStart))]
    private Task StartAsync() => _parent.RunAsync(this, () => Runner.StartAsync(Mode));

    [RelayCommand(CanExecute = nameof(CanStop))]
    private Task StopAsync() => _parent.RunAsync(this, Runner.StopAsync);

    [RelayCommand]
    private void ShowLog() => _parent.OnShowLog?.Invoke(this);

    /// <summary>El Core no sabe nada de la ventana: tras cada cambio hay que avisarla. Vacío = todas las propiedades.</summary>
    public void NotifyChanged()
    {
        OnPropertyChanged(string.Empty);
        StartCommand.NotifyCanExecuteChanged();
        StopCommand.NotifyCanExecuteChanged();
    }
}
