using System.Net;
using System.Text.Json;
using Taller.Core.Processes;

namespace Taller.Core.Sql;

/// <summary>
/// Consulta y maneja el contenedor con el programa docker. Solo lo arranca, para y reinicia:
/// no hay ninguna orden que lo cree o lo borre.
/// </summary>
/// <param name="isListening">Comprueba si SQL Server responde. Se puede cambiar en los tests.</param>
public sealed class SqlServerContainer(ICommandRunner runner, Func<IPEndPoint, CancellationToken, Task<bool>>? isListening = null)
{
    // Solo se piden estos dos datos: el inspect completo incluye las variables, y en ellas la contraseña.
    private const string InspectFormat = """{"state":{{json .State.Status}},"ports":{{json .NetworkSettings.Ports}}}""";
    private static readonly TimeSpan QueryLimit = TimeSpan.FromSeconds(10);

    private readonly Func<IPEndPoint, CancellationToken, Task<bool>> _isListening = isListening ?? SqlServerProbe.IsListeningAsync;

    /// <summary>Mismas reglas que Docker. Además impide que un nombre como «--algo» se tome por una opción.</summary>
    public static bool IsValidName(string name) =>
        name.Length is > 1 and <= 128 && char.IsAsciiLetterOrDigit(name[0])
        && name.All(x => char.IsAsciiLetterOrDigit(x) || x is '_' or '.' or '-');

    public async Task<ContainerStatus> GetStatusAsync(string name, CancellationToken ct = default)
    {
        CheckName(name);
        CommandResult result;
        try
        {
            result = await RunAsync(QueryLimit, ct, "inspect", "--type", "container", "--format", InspectFormat, name).ConfigureAwait(false);
        }
        catch (TallerException ex)
        {
            return new ContainerStatus(ContainerState.NoDocker, ex.Message);
        }

        if (!result.Success)
            return Explain(result.Error, name) is var (state, problem, advice)
                ? new ContainerStatus(state, $"{problem} {advice}")
                : new ContainerStatus(ContainerState.NoDocker, $"Docker ha dado un error: {result.Error.Trim()}");

        using var json = JsonDocument.Parse(result.Output);
        switch (json.RootElement.GetProperty("state").GetString())
        {
            case "running":
                return await GetRunningStatusAsync(json.RootElement.GetProperty("ports"), ct).ConfigureAwait(false);
            case "restarting":
                return new ContainerStatus(ContainerState.Starting,
                    $"Docker lo está reiniciando. Si no sale de aquí, mira por qué falla con: docker logs {name}");
            case "paused":
                return new ContainerStatus(ContainerState.Stopped, "Está en pausa. Al arrancarlo seguirá donde estaba.");
            default:
                return new ContainerStatus(ContainerState.Stopped, "Al pararlo no se pierden los datos.");
        }
    }

    private async Task<ContainerStatus> GetRunningStatusAsync(JsonElement ports, CancellationToken ct)
    {
        if (FindAddress(ports) is not { } address)
            return new ContainerStatus(ContainerState.Starting,
                "Está en marcha, pero no publica el puerto 1433 en este equipo y no se puede comprobar si responde.");

        // Que el contenedor esté en marcha no basta: SQL Server tarda unos segundos más en aceptar conexiones.
        return await _isListening(address, ct).ConfigureAwait(false)
            ? new ContainerStatus(ContainerState.Ready, "Acepta conexiones.", address.ToString())
            : new ContainerStatus(ContainerState.Starting, "El contenedor está en marcha y SQL Server aún no responde.", address.ToString());
    }

    // Formato: { "1433/tcp": [ { "HostIp": "127.0.0.1", "HostPort": "1433" } ] }
    private static IPEndPoint? FindAddress(JsonElement ports)
    {
        if (ports.ValueKind != JsonValueKind.Object || !ports.TryGetProperty("1433/tcp", out var bindings)
            || bindings.ValueKind != JsonValueKind.Array)
            return null;

        foreach (var binding in bindings.EnumerateArray())
        {
            if (!int.TryParse(binding.GetProperty("HostPort").GetString(), out var port))
                continue;
            // Vacío, 0.0.0.0 o :: significan «todas las interfaces»: se entra por la local.
            var ip = IPAddress.TryParse(binding.GetProperty("HostIp").GetString(), out var parsed)
                && !parsed.Equals(IPAddress.Any) && !parsed.Equals(IPAddress.IPv6Any) ? parsed : IPAddress.Loopback;
            return new IPEndPoint(ip, port);
        }
        return null;
    }

    public async Task StartAsync(string name, CancellationToken ct = default)
    {
        CheckName(name);
        var state = await RunAsync(QueryLimit, ct, "inspect", "--type", "container", "--format", "{{.State.Status}}", name).ConfigureAwait(false);
        // «docker start» no saca a un contenedor de la pausa.
        await ActAsync(state.Output.Trim() == "paused" ? "unpause" : "start", name, [], ct).ConfigureAwait(false);
    }

    // Se dan 30 segundos (Docker da 10) para que SQL Server cierre bien las bases antes de forzarlo.
    public Task StopAsync(string name, CancellationToken ct = default) => ShutDownAsync("stop", name, ct);

    public Task RestartAsync(string name, CancellationToken ct = default) => ShutDownAsync("restart", name, ct);

    // En la imagen de SQL Server 2025 el proceso 1 es un script que no reenvía SIGTERM, así que
    // «docker stop» agota el plazo y mata a SQL Server. Se le envía la señal directamente a él. Si el
    // proceso 1 ya es sqlservr no hace falta: la recibe de Docker.
    private const string SignalSqlServer = """[ "$(cat /proc/1/comm)" = sqlservr ] || kill -TERM $(cat /proc/1/task/1/children)""";

    private async Task ShutDownAsync(string action, string name, CancellationToken ct)
    {
        CheckName(name);
        // Primero la orden a Docker y, sin esperarla, la señal. Al revés, Docker podría creer que SQL Server
        // ha terminado por su cuenta y volver a arrancarlo (política «unless-stopped»).
        var order = ActAsync(action, name, ["-t", "30"], ct);
        try
        {
            await RunAsync(QueryLimit, ct, "exec", name, "bash", "-c", SignalSqlServer).ConfigureAwait(false);
        }
        catch (TallerException)
        {
            // Sin la señal, Docker lo para igualmente al acabar el plazo.
        }
        await order.ConfigureAwait(false);
    }

    private async Task ActAsync(string action, string name, string[] options, CancellationToken ct)
    {
        CheckName(name);
        var result = await RunAsync(TimeSpan.FromSeconds(60), ct, [action, .. options, name]).ConfigureAwait(false);
        if (result.Success)
            return;
        throw Explain(result.Error, name) is var (_, problem, advice)
            ? new TallerException(problem, advice)
            : new TallerException($"Docker no ha podido completar la orden «{action}»: {result.Error.Trim().TrimEnd('.')}.",
                $"Prueba en la terminal con: docker {action} {name}");
    }

    private async Task<CommandResult> RunAsync(TimeSpan limit, CancellationToken ct, params string[] arguments)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(limit);
        try
        {
            return await runner.RunAsync(new Command("docker", arguments), ct: timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TallerException($"Docker no ha respondido en {limit.TotalSeconds:0} segundos.",
                "Comprueba su estado con: systemctl status docker");
        }
    }

    private static (ContainerState State, string Problem, string Advice)? Explain(string error, string name)
    {
        bool Has(string text) => error.Contains(text, StringComparison.OrdinalIgnoreCase);

        if (Has("permission denied"))
            return (ContainerState.NoDocker, "Tu usuario no tiene permiso para usar Docker.",
                "Puedes dárselo en el menú de Omarchy: Setup > Security > Sudoless Docker, y después reiniciar.");
        if (Has("cannot connect to the docker daemon") || Has("failed to connect to the docker api"))
            return (ContainerState.NoDocker, "Docker no está en marcha.", "Arráncalo con: sudo systemctl start docker");
        if (Has("no such container") || Has("no such object"))
            return (ContainerState.Missing, $"No hay ningún contenedor llamado «{name}».",
                "Revisa el nombre: puedes ver los que tienes con docker ps -a");
        return null;
    }

    private static void CheckName(string name)
    {
        if (!IsValidName(name))
            throw new TallerException("El nombre del contenedor no es válido.",
                "Usa letras sin acento, números, guiones, puntos o guiones bajos.");
    }
}
