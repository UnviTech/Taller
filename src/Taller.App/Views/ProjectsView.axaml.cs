using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Taller.App.ViewModels;

namespace Taller.App.Views;

/// <summary>Aquí solo está lo que necesita la ventana: el selector de archivos y abrir el navegador.</summary>
public partial class ProjectsView : UserControl
{
    public ProjectsView() => InitializeComponent();

    private async void PickSolution(object? sender, RoutedEventArgs e)
    {
        var files = await TopLevel.GetTopLevel(this)!.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Elegir una solución",
            FileTypeFilter = [new FilePickerFileType("Soluciones de .NET") { Patterns = ["*.sln", "*.slnx"] }],
        });
        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path && DataContext is ProjectsViewModel viewModel)
            await viewModel.OpenSolutionAsync(path);
    }

    private async void OpenInBrowser(object? sender, RoutedEventArgs e)
    {
        // Cada fila tiene como DataContext su propio ViewModel.
        if (sender is Button { DataContext: ProjectRowViewModel { Url: { } url } } && DataContext is ProjectsViewModel viewModel
            && !await TopLevel.GetTopLevel(this)!.Launcher.LaunchUriAsync(url))
            viewModel.Error = $"No se ha podido abrir el navegador. Copia la dirección: {url}";
    }
}
