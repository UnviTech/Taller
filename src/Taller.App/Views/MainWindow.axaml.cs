using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Taller.App.ViewModels;

namespace Taller.App.Views;

public partial class MainWindow : Window
{
    private readonly MainWindowViewModel? _viewModel;
    private Button? _lastPressed;
    private bool _closingAsked;
    private bool _readyToClose;

    public MainWindow() => InitializeComponent();

    // El DataContext es el objeto al que se refieren los {Binding} de la vista: su ViewModel.
    public MainWindow(MainWindowViewModel viewModel) : this()
    {
        DataContext = _viewModel = viewModel;
        // async void solo es aceptable en eventos como este. OpenAsync ya trata sus errores.
        Opened += async (_, _) => await viewModel.OpenAsync();
        AddHandler(KeyDownEvent, OnShortcut, RoutingStrategies.Tunnel);
        AddHandler(KeyDownEvent, OnTab, RoutingStrategies.Tunnel);
        AddHandler(Button.ClickEvent, (_, e) => _lastPressed = e.Source as Button, handledEventsToo: true);
    }

    // «Arrancar» se desactiva al pulsarlo y pierde el foco. El tabulador sigue desde allí, por ejemplo
    // en «Parar», en vez de empezar otra vez por el principio de la ventana.
    private void OnTab(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Tab && _lastPressed is { } button && button.IsFocusOutside() && button.FindUsable() is { } next)
            e.Handled = next.Focus(NavigationMethod.Tab);
        if (e.Key == Key.Tab)
            _lastPressed = null;
    }

    private void OnShortcut(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.Control || _viewModel is null)
            return;
        if (e.Key is >= Key.D1 and <= Key.D5)
        {
            _viewModel.SelectedTab = e.Key - Key.D1;
            e.Handled = true;
        }
        else if (e.Key == Key.F)
        {
            _viewModel.SelectedTab = MainWindowViewModel.LogsTab;
            // La pestaña se crea al mostrarse: el foco se pide cuando ya está colocada.
            Dispatcher.UIThread.Post(LogsPanel.FocusSearch, DispatcherPriority.Loaded);
            e.Handled = true;
        }
    }

    /// <summary>
    /// El cierre no puede esperar a una pregunta: se cancela, se pregunta y, si procede, se vuelve a cerrar.
    /// </summary>
    protected override async void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (_readyToClose || _viewModel is null)
            return;
        e.Cancel = true;
        if (_closingAsked)
            return;
        _closingAsked = true;
        try
        {
            if (_viewModel.Backups.IsBusy || _viewModel.Migrations.IsApplying)
            {
                await ConfirmDialog.AskAsync(this, "Cerrar Taller",
                    "Hay una copia, una restauración o una migración en marcha. Espera a que termine para cerrar Taller.", "Volver");
                return;
            }
            var running = _viewModel.Projects.Owned;
            // Al apagar el equipo no se pregunta: bloquearía el apagado.
            if (running.Count > 0 && e.CloseReason != WindowCloseReason.OSShutdown)
            {
                var answer = await ConfirmDialog.AskAsync(this, "Cerrar Taller",
                    $"Siguen en marcha: {string.Join(", ", running.Select(x => x.Name))}.\n\nSi los dejas, seguirán funcionando, pero Taller ya no podrá pararlos ni ver su log.",
                    "Pararlos y cerrar", "Dejarlos en marcha", "Cancelar");
                if (answer is null)
                    return;
                if (answer == 0)
                {
                    await _viewModel.Projects.StopAllAsync();
                    if (_viewModel.Projects.Owned.Count > 0)
                        return; // Alguno no se ha podido parar: el error está en la pestaña Proyectos.
                }
            }
            await _viewModel.CloseAsync();
            _readyToClose = true;
            Close();
        }
        finally
        {
            _closingAsked = false;
        }
    }
}
