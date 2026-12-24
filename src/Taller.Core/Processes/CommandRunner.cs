using System.Text;
using Taller.Core.Data;

namespace Taller.Core.Processes;

public sealed record CommandResult(int ExitCode, string Output, string Error)
{
    public bool Success => ExitCode == 0;
}

/// <summary>Ejecuta comandos cortos y espera su resultado. Es una interfaz para sustituirla en los tests.</summary>
public interface ICommandRunner
{
    Task<CommandResult> RunAsync(Command command, Action<OutputLine>? onLine = null, CancellationToken ct = default);
}

public sealed class CommandRunner(Redactor redactor) : ICommandRunner
{
    /// <summary>Si se cancela, termina el proceso y sus hijos antes de volver.</summary>
    public async Task<CommandResult> RunAsync(Command command, Action<OutputLine>? onLine = null, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var output = new StringBuilder();
        var error = new StringBuilder();

        // Lanzar un proceso bloquea unos milisegundos: se hace fuera del hilo de la ventana.
        var process = await Task.Run(() => RunningProcess.Start(command, line =>
        {
            var target = line.IsError ? error : output;
            lock (target)
                target.AppendLine(line.Text);
            onLine?.Invoke(line);
        }, redactor), CancellationToken.None).ConfigureAwait(false);

        try
        {
            var exitCode = await process.Completion.WaitAsync(ct).ConfigureAwait(false);
            lock (output)
                lock (error)
                    return new CommandResult(exitCode, output.ToString(), error.ToString());
        }
        catch (OperationCanceledException)
        {
            await process.StopAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
            throw;
        }
    }
}
