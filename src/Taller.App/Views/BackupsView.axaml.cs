using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Taller.App.ViewModels;

namespace Taller.App.Views;

public partial class BackupsView : UserControl
{
    public BackupsView() => InitializeComponent();

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is not BackupsViewModel viewModel)
            return;
        viewModel.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == nameof(BackupsViewModel.IsBusy) && !viewModel.IsBusy)
                Dispatcher.UIThread.Post(RecoverFocus, DispatcherPriority.Loaded);
        };
        viewModel.Confirm = async message => await ConfirmDialog.AskAsync(
            (Window)TopLevel.GetTopLevel(this)!, "Restaurar copia", message, "Restaurar", "Cancelar") == 0;
    }

    // Un botón que se desactiva pierde el foco, y al terminar habría que recorrer la ventana con el tabulador.
    private void RecoverFocus()
    {
        if (IsEffectivelyVisible && TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is null or Window)
            CreateButton.Focus();
    }

    private async void OpenFolder(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not BackupsViewModel viewModel)
            return;
        var folder = new DirectoryInfo(viewModel.Folder);
        if (!folder.Exists)
            viewModel.Error = $"La carpeta {folder} todavía no existe: se crea con la primera copia.";
        else if (!await TopLevel.GetTopLevel(this)!.Launcher.LaunchDirectoryInfoAsync(folder))
            viewModel.Error = $"No se ha podido abrir la carpeta {folder}.";
    }
}
