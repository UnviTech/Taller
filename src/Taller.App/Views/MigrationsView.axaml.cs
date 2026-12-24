using Avalonia.Controls;
using Avalonia.Threading;
using Taller.App.ViewModels;

namespace Taller.App.Views;

public partial class MigrationsView : UserControl
{
    public MigrationsView() => InitializeComponent();

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is not MigrationsViewModel viewModel)
            return;
        viewModel.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == nameof(MigrationsViewModel.IsBusy) && !viewModel.IsBusy)
                Dispatcher.UIThread.Post(() => ReadButton.FocusIfLost(), DispatcherPriority.Loaded);
        };
        viewModel.Confirm = async message => await ConfirmDialog.AskAsync(
            (Window)TopLevel.GetTopLevel(this)!, "Aplicar migraciones", message, "Aplicar", "Cancelar") == 0;
    }
}
