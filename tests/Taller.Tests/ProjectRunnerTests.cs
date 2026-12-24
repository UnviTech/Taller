using System.Net;
using System.Net.Sockets;
using Taller.Core;
using Taller.Core.Data;
using Taller.Core.Processes;
using Taller.Core.Projects;

namespace Taller.Tests;

public class ProjectRunnerTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly HashSet<int> None = [];

    // El puerto 1 no lo usa nadie sin ser administrador.
    private static ProjectInfo Project(int port = 1) => new("Web", "/tmp/Web.csproj")
    {
        IsRunnable = true,
        Profile = new LaunchProfile("https", [new Uri($"https://localhost:{port}")]),
    };

    private static ProjectRunner Create(string script, bool responds = true, ProjectInfo? project = null) => new(
        project ?? Project(), new CommandRunner(new Redactor()), new Redactor(),
        (_, _) => Task.FromResult(responds), (_, _) => new Command("sh", "-c", script));

    [Fact]
    public void Builds_the_command_with_the_https_profile()
    {
        Assert.Equal("dotnet run --launch-profile https", ProjectRunner.BuildCommand(Project(), RunMode.Normal).ToString());
        var watch = ProjectRunner.BuildCommand(Project(), RunMode.Watch);
        Assert.Equal("dotnet watch --non-interactive run --launch-profile https", watch.ToString());
        Assert.Equal("/tmp", watch.WorkingDirectory);
        Assert.Equal("dotnet run", ProjectRunner.BuildCommand(Project() with { Profile = null }, RunMode.Normal).ToString());
    }

    [Fact]
    public async Task Goes_from_starting_to_running_and_stops()
    {
        var runner = Create("echo hola; exec sleep 300");
        await runner.StartAsync(RunMode.Normal, Ct);
        await runner.RefreshAsync(None, Ct);
        Assert.Equal((RunState.Starting, true), (runner.State, runner.IsOwned));

        await runner.RefreshAsync(new HashSet<int> { 1 }, Ct);
        Assert.Equal(RunState.Running, runner.State);

        await runner.StopAsync();
        Assert.Equal((RunState.Stopped, false), (runner.State, runner.IsOwned));
        Assert.Contains(runner.Log.Snapshot(), x => x.Text == "hola");
    }

    [Fact]
    public async Task Open_port_that_does_not_answer_is_shown()
    {
        var runner = Create("exec sleep 300", responds: false);
        await runner.StartAsync(RunMode.Normal, Ct);
        await runner.RefreshAsync(new HashSet<int> { 1 }, Ct);
        Assert.Equal(RunState.NotResponding, runner.State);
        await runner.StopAsync();
    }

    [Theory]
    [InlineData("exit 0", RunState.Stopped)]
    [InlineData("exit 134", RunState.Failed)]
    public async Task Notices_when_it_ends_by_itself(string script, RunState expected)
    {
        var runner = Create(script);
        await runner.StartAsync(RunMode.Normal, Ct);
        for (var i = 0; i < 60 && runner.IsOwned; i++)
        {
            await Task.Delay(50, Ct);
            await runner.RefreshAsync(None, Ct);
        }
        Assert.Equal((expected, false), (runner.State, runner.IsOwned));
    }

    [Fact]
    public async Task Does_not_start_if_the_port_is_taken_and_says_by_whom()
    {
        using var other = new TcpListener(IPAddress.Loopback, 0);
        other.Start();
        var port = ((IPEndPoint)other.LocalEndpoint).Port;
        var runner = Create("echo no debería", project: Project(port));

        var error = await Assert.ThrowsAsync<TallerException>(() => runner.StartAsync(RunMode.Normal, Ct));

        Assert.Contains($"{port}", error.Message);
        Assert.Contains($"proceso {Environment.ProcessId}", error.Message);
        Assert.Equal((RunState.External, false), (runner.State, runner.IsOwned));
        Assert.Empty(runner.Log.Snapshot());

        // Al liberarse el puerto se puede volver a arrancar.
        await runner.RefreshAsync(None, Ct);
        Assert.Equal(RunState.Stopped, runner.State);
    }

    [Fact]
    public async Task Project_without_address_is_running_as_soon_as_it_starts()
    {
        var runner = Create("exec sleep 300", project: Project() with { Profile = null });
        await runner.StartAsync(RunMode.Normal, Ct);
        await runner.RefreshAsync(None, Ct);
        Assert.Equal(RunState.Running, runner.State);
        await runner.StopAsync();
    }
}
