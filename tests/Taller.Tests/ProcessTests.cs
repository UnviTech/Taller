using System.Collections.Concurrent;
using System.Diagnostics;
using Taller.Core;
using Taller.Core.Data;
using Taller.Core.Processes;

namespace Taller.Tests;

public class ProcessTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly CommandRunner Runner = new(new Redactor());

    [Fact]
    public async Task Arguments_are_not_interpreted_by_a_shell()
    {
        var result = await Runner.RunAsync(new Command("printf", "%s\n", "a b", "$(id)", "; ls", "'\"*"), ct: Ct);

        Assert.True(result.Success);
        Assert.Equal("a b\n$(id)\n; ls\n'\"*\n", result.Output);
    }

    [Fact]
    public async Task Separates_error_output_and_returns_exit_code()
    {
        var result = await Runner.RunAsync(new Command("sh", "-c", "echo bien; echo mal >&2; exit 3"), ct: Ct);

        Assert.Equal((3, "bien\n", "mal\n"), (result.ExitCode, result.Output, result.Error));
    }

    [Fact]
    public async Task Password_goes_in_the_environment_and_is_hidden_in_output()
    {
        const string secret = "Fals@-de-prueba'1";
        var redactor = new Redactor();
        redactor.Register(secret);
        var command = new Command("sh", "-c", "echo \"valor: $SQLCMDPASSWORD\"")
        {
            Environment = new Dictionary<string, string> { ["SQLCMDPASSWORD"] = secret },
        };

        var result = await new CommandRunner(redactor).RunAsync(command, ct: Ct);

        Assert.Equal($"valor: {Redactor.Mask}\n", result.Output);
        Assert.DoesNotContain(secret, command.ToString());
    }

    [Fact]
    public async Task Stop_ends_children_and_kills_those_that_ignore_sigterm()
    {
        // Imita a «dotnet watch»: un hijo normal, otro que ignora SIGTERM y otro en su propio grupo.
        const string script = """
            sleep 300 &
            sh -c 'trap "" TERM; echo terco; while :; do sleep 1; done' &
            set -m; sleep 301 & set +m
            echo listo; wait
            """;
        var lines = new ConcurrentQueue<string>();
        var process = RunningProcess.Start(new Command("sh", "-c", script), x => lines.Enqueue(x.Text), new Redactor());
        await WaitUntilAsync(() => lines.Contains("listo") && lines.Contains("terco"));
        Assert.True(ProcessSession.Members(process.Id).Count >= 4);

        await process.StopAsync(TimeSpan.FromSeconds(1));

        Assert.Empty(ProcessSession.Members(process.Id));
        await process.Completion.WaitAsync(TimeSpan.FromSeconds(5), Ct);
    }

    [Fact]
    public async Task Finishes_even_if_a_child_keeps_the_output_open()
    {
        var watch = Stopwatch.StartNew();
        var process = RunningProcess.Start(new Command("sh", "-c", "sleep 60 & exit 0"), _ => { }, new Redactor());

        Assert.Equal(0, await process.Completion.WaitAsync(TimeSpan.FromSeconds(20), Ct));

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(15));
        await process.StopAsync(TimeSpan.FromSeconds(1));
    }

    [Fact]
    public async Task Cancelling_stops_the_process()
    {
        using var cancel = new CancellationTokenSource();
        var pid = 0;
        var run = Runner.RunAsync(new Command("sh", "-c", "echo $$; exec sleep 300"), x =>
        {
            pid = int.Parse(x.Text);
            cancel.Cancel();
        }, cancel.Token);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);

        Assert.NotEqual(0, pid);
        Assert.Empty(ProcessSession.Members(pid));
    }

    [Fact]
    public void Missing_program_and_missing_folder_explain_the_problem()
    {
        Assert.Contains("no-existe", Assert.Throws<TallerException>(() => ToolPath.Find("no-existe")).Message);
        Assert.Throws<TallerException>(() => RunningProcess.Start(
            new Command("ls") { WorkingDirectory = "/no/existe" }, _ => { }, new Redactor()));
    }

    [Fact]
    public void Path_puts_mise_first_without_repeating()
    {
        Assert.Equal("/h/.local/share/mise/shims:/h/.dotnet/tools:/usr/bin",
            ToolPath.Build("/usr/bin:/h/.dotnet/tools", "/h"));
    }

    [Fact]
    public void Reads_stat_when_the_name_has_spaces_and_parentheses()
    {
        Assert.Equal(('S', 77), ProcessSession.ParseStat("12 (raro ) (x) S 1 12 77 0 -1"));
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (var i = 0; i < 100 && !condition(); i++)
            await Task.Delay(50, Ct);
        Assert.True(condition(), "No ha ocurrido a tiempo");
    }
}
