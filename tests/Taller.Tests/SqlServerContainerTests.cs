using System.Net;
using System.Net.Sockets;
using Taller.Core;
using Taller.Core.Processes;
using Taller.Core.Sql;

namespace Taller.Tests;

public class SqlServerContainerTests
{
    private const string Published = """{"1433/tcp":[{"HostIp":"127.0.0.1","HostPort":"1433"}]}""";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Sustituye a docker: apunta las órdenes y contesta lo que diga el test.</summary>
    private sealed class FakeRunner(Func<Command, CommandResult> answer) : ICommandRunner
    {
        public List<string> Commands { get; } = [];

        public Task<CommandResult> RunAsync(Command command, Action<OutputLine>? onLine = null, CancellationToken ct = default)
        {
            Commands.Add(command.ToString());
            return Task.FromResult(answer(command));
        }
    }

    private static CommandResult Inspect(string state, string ports = "{}") =>
        new(0, $$"""{"state":"{{state}}","ports":{{ports}}}""", "");

    private static CommandResult Error(string text) => new(1, "", text);

    private static Task<ContainerStatus> StatusAsync(CommandResult answer, bool listening = false) =>
        new SqlServerContainer(new FakeRunner(_ => answer), (_, _) => Task.FromResult(listening)).GetStatusAsync("mssql", Ct);

    [Theory]
    [InlineData("exited", false, ContainerState.Stopped)]
    [InlineData("created", false, ContainerState.Stopped)]
    [InlineData("paused", false, ContainerState.Stopped)]
    [InlineData("restarting", false, ContainerState.Starting)]
    [InlineData("running", false, ContainerState.Starting)]
    [InlineData("running", true, ContainerState.Ready)]
    public async Task Translates_state(string docker, bool listening, ContainerState expected) =>
        Assert.Equal(expected, (await StatusAsync(Inspect(docker, Published), listening)).State);

    [Theory]
    [InlineData("permission denied while trying to connect to the docker API at unix:///var/run/docker.sock", ContainerState.NoDocker, "Sudoless Docker")]
    [InlineData("Cannot connect to the Docker daemon at unix:///var/run/docker.sock.", ContainerState.NoDocker, "systemctl start docker")]
    [InlineData("error: no such object: mssql", ContainerState.Missing, "docker ps -a")]
    [InlineData("Error response from daemon: No such container: mssql", ContainerState.Missing, "mssql")]
    [InlineData("algo raro", ContainerState.NoDocker, "algo raro")]
    public async Task Explains_errors(string error, ContainerState expected, string advice)
    {
        var status = await StatusAsync(Error(error));
        Assert.Equal(expected, status.State);
        Assert.Contains(advice, status.Detail);
    }

    [Theory]
    [InlineData("0.0.0.0", "127.0.0.1:1500")]
    [InlineData("", "127.0.0.1:1500")]
    [InlineData("::1", "[::1]:1500")]
    public async Task Finds_published_address(string hostIp, string expected)
    {
        var ports = $$"""{"1433/tcp":[{"HostIp":"{{hostIp}}","HostPort":"1500"}]}""";
        Assert.Equal(expected, (await StatusAsync(Inspect("running", ports), true)).Address);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("""{"1433/tcp":null}""")]
    public async Task Running_without_published_port_is_never_ready(string ports) =>
        Assert.Equal(ContainerState.Starting, (await StatusAsync(Inspect("running", ports), true)).State);

    [Theory]
    [InlineData("--privileged")]
    [InlineData("a b")]
    [InlineData("")]
    [InlineData("contraseña")]
    public async Task Invalid_name_never_reaches_docker(string name)
    {
        var runner = new FakeRunner(_ => Inspect("exited"));
        var container = new SqlServerContainer(runner);

        await Assert.ThrowsAsync<TallerException>(() => container.GetStatusAsync(name, Ct));
        await Assert.ThrowsAsync<TallerException>(() => container.StopAsync(name, Ct));
        Assert.Empty(runner.Commands);
    }

    [Fact]
    public async Task Actions_run_the_expected_commands()
    {
        var paused = false;
        var runner = new FakeRunner(_ => new CommandResult(0, paused ? "paused\n" : "exited\n", ""));
        var container = new SqlServerContainer(runner);

        await container.StartAsync("mssql", Ct);
        paused = true;
        await container.StartAsync("mssql", Ct);
        await container.StopAsync("mssql", Ct);
        await container.RestartAsync("mssql", Ct);

        Assert.Equal(["docker start mssql", "docker unpause mssql", "docker stop -t 30 mssql", "docker restart -t 30 mssql"],
            runner.Commands.Where(x => !x.Contains("inspect") && !x.Contains("exec")));
    }

    [Fact]
    public async Task Stop_also_signals_sql_server_after_ordering_it_to_docker()
    {
        // Que falle la señal no impide parar.
        var runner = new FakeRunner(x => x.Arguments[0] == "exec" ? Error("fallo") : new CommandResult(0, "", ""));

        await new SqlServerContainer(runner).StopAsync("mssql", Ct);

        Assert.Equal("docker stop -t 30 mssql", runner.Commands[0]);
        Assert.StartsWith("docker exec mssql bash -c", runner.Commands[1]);
        Assert.Contains("kill -TERM", runner.Commands[1]);
    }

    [Fact]
    public async Task Failed_action_explains_the_problem()
    {
        var container = new SqlServerContainer(new FakeRunner(_ => Error("port is already allocated")));
        Assert.EndsWith("already allocated.", (await Assert.ThrowsAsync<TallerException>(() => container.RestartAsync("mssql", Ct))).Problem);
    }

    [Theory]
    [InlineData(true, true)]   // Contesta como SQL Server
    [InlineData(false, false)] // Acepta la conexión y la cierra, como Docker cuando SQL Server aún no está
    public async Task Probe_needs_an_answer_and_not_just_an_open_port(bool answers, bool expected)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var probe = SqlServerProbe.IsListeningAsync((IPEndPoint)listener.LocalEndpoint, Ct);
        using (var client = await listener.AcceptTcpClientAsync(Ct))
        {
            var request = new byte[26];
            await client.GetStream().ReadExactlyAsync(request, Ct);
            Assert.Equal((0x12, request.Length), (request[0], request[3]));
            if (answers)
                await client.GetStream().WriteAsync(new byte[] { 0x04, 0x01 }, Ct);
        }

        Assert.Equal(expected, await probe);
    }

    [Fact]
    public async Task Probe_on_a_closed_port_is_false() =>
        Assert.False(await SqlServerProbe.IsListeningAsync(new IPEndPoint(IPAddress.Loopback, 1), Ct));
}
