using CommunityToolkit.Mvvm.ComponentModel;

namespace Taller.App.ViewModels;

public sealed class MainWindowViewModel(SqlServerViewModel sqlServer) : ObservableObject
{
    private readonly CancellationTokenSource _closing = new();

    public SqlServerViewModel SqlServer { get; } = sqlServer;

    // Se llaman desde la ventana al abrirse y al cerrarse, como OnInitializedAsync y Dispose en Blazor.
    public Task OpenAsync() => SqlServer.WatchAsync(_closing.Token);

    public void Close() => _closing.Cancel();
}
