using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Taller.App.ViewModels;

namespace Taller.App.Views;

public partial class BackupsView : UserControl
{
    public BackupsView() => InitializeComponent();

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is BackupsViewModel viewModel)
            viewModel.Confirm = async message => await ConfirmDialog.AskAsync(
                (Window)TopLevel.GetTopLevel(this)!, "Restaurar copia", message, "Restaurar", "Cancelar") == 0;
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
