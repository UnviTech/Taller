using System.Diagnostics;
using Taller.Core.Data;

namespace Taller.Core.Processes;

/// <summary>
/// Proceso en marcha que va entregando su salida línea a línea.
/// onLine se llama desde hilos secundarios: la ventana tiene que pasar al suyo.
/// </summary>
public sealed class RunningProcess
{
    private readonly Process _process;
    private readonly TaskCompletionSource _exited = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Termina cuando acaba el proceso, con su código de salida.</summary>
    public Task<int> Completion { get; }

    public int Id { get; }

    private RunningProcess(Command command, Action<OutputLine> onLine, Redactor redactor)
    {
        _process = new Process { StartInfo = command.ToStartInfo(ownSession: true), EnableRaisingEvents = true };
        _process.Exited += (_, _) => _exited.TrySetResult();

        try
        {
            _process.Start();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException)
        {
            throw new TallerException($"No se ha podido ejecutar «{command.Program}».",
                "Comprueba que el programa y la carpeta de trabajo existen.", ex);
        }

        Id = _process.Id;
        // Nadie va a escribir: se cierra la entrada para que ningún programa espere una respuesta.
        _process.StandardInput.Close();
        Completion = WaitAsync(
            ReadAsync(_process.StandardOutput, false, onLine, redactor),
            ReadAsync(_process.StandardError, true, onLine, redactor));
    }

    public static RunningProcess Start(Command command, Action<OutputLine> onLine, Redactor? redactor = null) =>
        new(command, onLine, redactor ?? Redactor.Default);

    /// <summary>Para el proceso y todos sus hijos.</summary>
    public Task StopAsync(TimeSpan? grace = null) => ProcessSession.StopAsync(Id, grace ?? TimeSpan.FromSeconds(6));

    private async Task<int> WaitAsync(Task output, Task error)
    {
        // Se espera al proceso y no al final de la salida: un nieto que siga vivo
        // podría mantenerla abierta para siempre.
        await _exited.Task.ConfigureAwait(false);
        await Task.WhenAny(Task.WhenAll(output, error), Task.Delay(TimeSpan.FromSeconds(2))).ConfigureAwait(false);
        return _process.ExitCode;
    }

    private static async Task ReadAsync(StreamReader reader, bool isError, Action<OutputLine> onLine, Redactor redactor)
    {
        try
        {
            while (await reader.ReadLineAsync().ConfigureAwait(false) is { } line)
                onLine(new OutputLine(redactor.Clean(Logs.TerminalText.Strip(line)), isError));
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            // Se ha cerrado la salida al parar el proceso.
        }
    }
}

public readonly record struct OutputLine(string Text, bool IsError);
