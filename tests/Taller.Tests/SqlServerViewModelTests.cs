using Taller.App.ViewModels;
using Taller.Core;
using Taller.Core.Processes;
using Taller.Core.Sql;

namespace Taller.Tests;

public class SqlServerViewModelTests
{
    /// <summary>Docker de mentira en el que cada test decide cuándo y qué contesta.</summary>
    private sealed class FakeDocker : ICommandRunner
    {
        public string State { get; set; } = "exited";
        public Func<Command, Task<CommandResult>>? OnAction { get; set; }
        public TaskCompletionSource? HoldInspect { get; set; }

        public async Task<CommandResult> RunAsync(Command command, Action<OutputLine>? onLine = null, CancellationToken ct = default)
        {
            if (command.Arguments[0] != "inspect")
                return OnAction is null ? new CommandResult(0, "", "") : await OnAction(command);

            var state = State;
            if (HoldInspect is { } hold)
                await hold.Task;
            return command.Arguments.Contains("{{.State.Status}}")
                ? new CommandResult(0, state, "")
                : new CommandResult(0, $$$"""{"state":"{{{state}}}","ports":{"1433/tcp":[{"HostIp":"","HostPort":"1"}]}}""", "");
        }
    }

    private readonly FakeDocker _docker = new();
    private readonly Settings _settings = new();
    private int _saved;

    private SqlServerViewModel Create() => new(
        new SqlServerContainer(_docker, (_, _) => Task.FromResult(true)), _settings,
        () => { _saved++; return Task.CompletedTask; });

    [Fact]
    public async Task Buttons_match_the_state()
    {
        var vm = Create();
        Assert.Equal("Consultando…", vm.StateText);
        Assert.False(vm.StartCommand.CanExecute(null) || vm.StopCommand.CanExecute(null));

        await vm.RefreshCommand.ExecuteAsync(null);
        Assert.True(vm.StartCommand.CanExecute(null));
        Assert.False(vm.StopCommand.CanExecute(null));

        _docker.State = "running";
        await vm.RefreshCommand.ExecuteAsync(null);
        Assert.True(vm.IsReady && vm.StopCommand.CanExecute(null) && vm.RestartCommand.CanExecute(null));
        Assert.False(vm.StartCommand.CanExecute(null));
    }

    [Fact]
    public async Task While_working_nothing_else_can_be_pressed()
    {
        var finish = new TaskCompletionSource<CommandResult>();
        _docker.OnAction = _ => finish.Task;
        var vm = Create();
        await vm.RefreshCommand.ExecuteAsync(null);

        var start = vm.StartCommand.ExecuteAsync(null);
        Assert.Equal("Arrancando…", vm.StateText);
        Assert.False(vm.StartCommand.CanExecute(null) || vm.StopCommand.CanExecute(null) || vm.SaveNameCommand.CanExecute(null));

        _docker.State = "running";
        finish.SetResult(new CommandResult(0, "", ""));
        await start;
        Assert.Equal("Listo", vm.StateText);
    }

    [Fact]
    public async Task Old_answer_does_not_replace_the_state_after_an_action()
    {
        var vm = Create();
        await vm.RefreshCommand.ExecuteAsync(null);

        // La consulta sale con el contenedor parado y contesta cuando ya se está arrancando.
        var hold = _docker.HoldInspect = new TaskCompletionSource();
        var oldQuery = vm.RefreshCommand.ExecuteAsync(null);
        _docker.HoldInspect = null;
        var finish = new TaskCompletionSource<CommandResult>();
        _docker.OnAction = _ => finish.Task;
        var start = vm.StartCommand.ExecuteAsync(null);
        _docker.State = "running";
        hold.SetResult();
        await oldQuery;
        finish.SetResult(new CommandResult(0, "", ""));
        await start;

        Assert.Equal("Listo", vm.StateText);
    }

    [Fact]
    public async Task Failed_action_shows_the_error_and_can_be_dismissed()
    {
        _docker.OnAction = _ => Task.FromResult(new CommandResult(1, "", "no hay memoria"));
        var vm = Create();
        await vm.RefreshCommand.ExecuteAsync(null);

        await vm.StartCommand.ExecuteAsync(null);

        Assert.Contains("no hay memoria", vm.Error);
        Assert.Equal("Parado", vm.StateText);
        vm.DismissErrorCommand.Execute(null);
        Assert.Null(vm.Error);
    }

    [Fact]
    public async Task Saves_only_valid_names()
    {
        var vm = Create();
        Assert.False(vm.SaveNameCommand.CanExecute(null));

        vm.ContainerName = "--rm";
        await vm.SaveNameCommand.ExecuteAsync(null);
        Assert.NotNull(vm.Error);
        Assert.Equal(("mssql", 0), (_settings.Container, _saved));

        vm.ContainerName = " otro ";
        await vm.SaveNameCommand.ExecuteAsync(null);
        Assert.Null(vm.Error);
        Assert.Equal(("otro", "otro", 1), (_settings.Container, vm.CurrentName, _saved));
        Assert.False(vm.SaveNameCommand.CanExecute(null));
    }
}
