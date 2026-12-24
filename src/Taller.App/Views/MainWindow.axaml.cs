using Avalonia.Controls;
using Taller.App.ViewModels;

namespace Taller.App.Views;

public partial class MainWindow : Window
{
    public MainWindow() => InitializeComponent();

    // El DataContext es el objeto al que se refieren los {Binding} de la vista: su ViewModel.
    public MainWindow(MainWindowViewModel viewModel) : this()
    {
        DataContext = viewModel;
        // async void solo es aceptable en eventos como este. OpenAsync ya trata sus errores.
        Opened += async (_, _) => await viewModel.OpenAsync();
        Closed += (_, _) => viewModel.Close();
    }
}
