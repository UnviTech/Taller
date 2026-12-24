using Taller.Core.Data;
using Taller.Core.Logs;
using Taller.Core.Processes;

namespace Taller.Core.Sql;

/// <summary>Copia en un log lo que va escribiendo SQL Server, con «docker logs».</summary>
public sealed class SqlServerLog(Redactor redactor)
{
    public LogBuffer Log { get; } = new();

    /// <summary>Sigue el log hasta que se cancela. «docker logs» acaba al pararse el contenedor, así que se vuelve a lanzar.</summary>
    public async Task FollowAsync(string container, CancellationToken ct)
    {
        string? since = null;
        string? lastError = null;
        while (!ct.IsCancellationRequested)
        {
            // La primera vez, las últimas líneas; después, solo lo escrito desde que se cortó.
            string[] range = since is null ? ["--tail", "1000"] : ["--since", since];
            RunningProcess? process = null;
            try
            {
                process = await Task.Run(() => RunningProcess.Start(
                    new Command("docker", ["logs", "--follow", .. range, container]), Add, redactor), CancellationToken.None).ConfigureAwait(false);
                var code = await process.Completion.WaitAsync(ct).ConfigureAwait(false);
                if (code == 0)
                    since = DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'");
            }
            catch (TallerException ex)
            {
                Add(new OutputLine(ex.Message, true));
            }
            catch (OperationCanceledException)
            {
                await process!.StopAsync(TimeSpan.FromSeconds(1)).ConfigureAwait(false);
                return;
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(2), ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }

        void Add(OutputLine line)
        {
            // SQL Server deja una línea en blanco entre mensajes: sin ellas cabe el doble.
            if (string.IsNullOrWhiteSpace(line.Text))
                return;
            // Si Docker falla se reintenta sin parar: el mismo aviso se escribe una sola vez.
            if (line.IsError && line.Text == lastError)
                return;
            lastError = line.IsError ? line.Text : null;
            Log.Add(line.Text);
        }
    }
}
