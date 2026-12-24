using Taller.App.ViewModels;
using Taller.Core;
using Taller.Core.Backups;
using Taller.Core.Data;
using Taller.Core.Processes;
using Taller.Core.Sql;

namespace Taller.Tests;

public sealed class BackupsViewModelTests : IDisposable
{
    private readonly TempFolder _folder = new();
    private readonly FakeRunner _runner;
    private readonly SqlServerViewModel _sqlServer;
    private readonly BackupsViewModel _viewModel;
    private string _state = "running";

    public BackupsViewModelTests()
    {
        _runner = new FakeRunner(command => command.Arguments[0] == "inspect"
            ? new CommandResult(0, $$$"""{"state":"{{{_state}}}","ports":{"1433/tcp":[{"HostIp":"","HostPort":"1433"}]}}""", "")
            : new CommandResult(1, "Msg 1\nFallo inventado", ""));
        var container = new SqlServerContainer(_runner, (_, _) => Task.FromResult(true));
        _sqlServer = new SqlServerViewModel(container, new Settings(), () => Task.CompletedTask);
        _viewModel = new BackupsViewModel(new DatabaseBackups(_runner, container, _folder.Path), _sqlServer);
        _folder.Write("Prueba_20261224_100000.bak", "x");
    }

    public void Dispose() => _folder.Dispose();

    private static DatabaseChoice Database(string name, string server = "localhost", string origin = "Web") =>
        new(ConnectionInfo.Parse($"Server={server};Database={name};User Id=sa;Password=x"), origin);

    private async Task OpenAsync(params DatabaseChoice[] databases)
    {
        await _sqlServer.RefreshCommand.ExecuteAsync(null);
        _viewModel.SetDatabases(databases);
        await _viewModel.ReloadAsync();
    }

    [Fact]
    public async Task Shared_databases_appear_once_and_list_their_backups()
    {
        await OpenAsync(Database("Prueba"), Database("prueba", origin: "API"), Database("Otra"));
        Assert.Equal(["Prueba", "Otra"], _viewModel.Databases.Select(x => x.Name));
        Assert.Equal("24/12/2026 10:00:00", Assert.Single(_viewModel.Rows).Date);
        Assert.Null(_viewModel.Hint);
    }

    [Theory]
    [InlineData("Prueba", "10.0.0.5")]
    [InlineData("master", "localhost")]
    public async Task Forbidden_databases_disable_the_buttons_and_say_why(string name, string server)
    {
        await OpenAsync(Database(name, server));
        Assert.False(_viewModel.CreateCommand.CanExecute(null));
        Assert.NotNull(_viewModel.Hint);
    }

    [Fact]
    public async Task Needs_sql_server_ready()
    {
        _state = "exited";
        await OpenAsync(Database("Prueba"));
        Assert.False(_viewModel.CreateCommand.CanExecute(null) || _viewModel.RestoreCommand.CanExecute(_viewModel.Rows[0]));

        _state = "running";
        await _sqlServer.RefreshCommand.ExecuteAsync(null);
        Assert.True(_viewModel.CreateCommand.CanExecute(null) && _viewModel.RestoreCommand.CanExecute(_viewModel.Rows[0]));
    }

    [Fact]
    public async Task Restore_shows_database_and_date_and_does_nothing_if_refused()
    {
        await OpenAsync(Database("Prueba"));
        var before = _runner.Commands.Count;
        string? question = null;
        _viewModel.Confirm = text => { question = text; return Task.FromResult(false); };

        await _viewModel.RestoreCommand.ExecuteAsync(_viewModel.Rows[0]);

        Assert.Contains("«Prueba»", question);
        Assert.Contains("24/12/2026 10:00:00", question);
        Assert.Equal(before, _runner.Commands.Count);
    }

    [Fact]
    public async Task Failure_is_shown_and_everything_is_unlocked_again()
    {
        await OpenAsync(Database("Prueba"));
        var locked = false;
        _viewModel.PropertyChanged += (_, _) => locked |= _viewModel.IsBusy && _sqlServer.InUse && !_sqlServer.StopCommand.CanExecute(null);
        _sqlServer.PropertyChanged += (_, _) => locked |= _viewModel.IsBusy && _sqlServer.InUse;

        await _viewModel.CreateCommand.ExecuteAsync(null);

        Assert.True(locked);
        Assert.Contains("Fallo inventado", _viewModel.Error);
        Assert.False(_viewModel.IsBusy || _sqlServer.InUse);
        Assert.True(_sqlServer.StopCommand.CanExecute(null));
    }
}
