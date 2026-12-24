using Taller.Core.Processes;

namespace Taller.Tests;

/// <summary>Sustituye a docker: apunta las órdenes y contesta lo que diga el test.</summary>
public sealed class FakeRunner(Func<Command, CommandResult> answer) : ICommandRunner
{
    public List<string> Commands { get; } = [];

    public Task<CommandResult> RunAsync(Command command, Action<OutputLine>? onLine = null, CancellationToken ct = default)
    {
        Commands.Add(command.ToString());
        return Task.FromResult(answer(command));
    }
}
