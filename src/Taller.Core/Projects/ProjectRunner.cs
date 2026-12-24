using Taller.Core.Data;
using Taller.Core.Logs;
using Taller.Core.Processes;

namespace Taller.Core.Projects;

public enum RunState
{
    Stopped,
    Starting,
    Running,
    NotResponding,
    /// <summary>Su puerto lo usa un programa que no ha lanzado Taller, por ejemplo Rider.</summary>
    External,
    Stopping,
    Failed,
}

/// <summary>
/// Arranca y para un proyecto. Sus métodos se llaman siempre desde el mismo hilo (el de la ventana),
/// por eso aquí no se usa ConfigureAwait(false) ni hacen falta bloqueos.
/// </summary>
/// <param name="isResponding">Comprueba si una dirección contesta. Se puede cambiar en los tests.</param>
/// <param name="buildCommand">Orden que se ejecuta. Se puede cambiar en los tests.</param>
public sealed class ProjectRunner(
    ProjectInfo project, ICommandRunner tools, Redactor redactor,
    Func<Uri, CancellationToken, Task<bool>>? isResponding = null, Func<ProjectInfo, RunMode, Command>? buildCommand = null)
{
    private static readonly TimeSpan ProbeInterval = TimeSpan.FromSeconds(10);

    private readonly Func<Uri, CancellationToken, Task<bool>> _isResponding = isResponding ?? WebProbe.IsRespondingAsync;
    private readonly Func<ProjectInfo, RunMode, Command> _buildCommand = buildCommand ?? BuildCommand;
    private RunningProcess? _process;
    private RunMode _mode;
    private DateTime _nextProbe;

    public ProjectInfo Project { get; } = project;
    public LogBuffer Log { get; } = new();
    public RunState State { get; private set; }
    public string Detail { get; private set; } = "";

    /// <summary>Si lo ha lanzado Taller y sigue vivo.</summary>
    public bool IsOwned => _process is not null;

    private IEnumerable<int> UsedPorts => Project.Profile?.Urls.Select(x => x.Port) ?? [];

    internal static Command BuildCommand(ProjectInfo project, RunMode mode)
    {
        // --non-interactive: sin terminal nadie puede contestar a sus preguntas, y así reinicia solo.
        string[] start = mode == RunMode.Watch ? ["watch", "--non-interactive", "run"] : ["run"];
        // Sin indicar el perfil, «dotnet run» usa el primero del archivo, que puede no ser el https.
        string[] profile = project.Profile is { } p ? ["--launch-profile", p.Name] : [];
        return new Command("dotnet", [.. start, .. profile])
        {
            WorkingDirectory = project.Folder,
            Environment = new Dictionary<string, string>
            {
                // El navegador se abre con su botón, no por sorpresa en cada arranque.
                ["DOTNET_WATCH_SUPPRESS_LAUNCH_BROWSER"] = "1",
                // Si un cambio no se puede aplicar en caliente, reinicia en vez de preguntar.
                ["DOTNET_WATCH_RESTART_ON_RUDE_EDIT"] = "1",
            },
        };
    }

    public async Task StartAsync(RunMode mode, CancellationToken ct = default)
    {
        if (_process is not null || State is RunState.Starting or RunState.Stopping)
            return;
        Set(RunState.Starting, "Preparando…");
        try
        {
            var listening = await Ports.GetListeningAsync();
            if (UsedPorts.FirstOrDefault(listening.Contains) is > 0 and var port)
            {
                await SetExternalAsync(port, ct);
                throw new TallerException($"No se ha arrancado {Project.Name}: {Detail}", "Páralo primero donde lo hayas abierto.");
            }

            var command = _buildCommand(Project, mode);
            Log.Add($"▶ {DateTime.Now:HH:mm:ss} {command}");
            _mode = mode;
            _process = await Task.Run(() => RunningProcess.Start(command, x => Log.Add(x.Text), redactor), CancellationToken.None);
            Set(RunState.Starting, "Compilando y arrancando…");
        }
        catch (Exception) when (State != RunState.External)
        {
            Set(RunState.Failed, "No se ha podido arrancar.");
            throw;
        }
    }

    public async Task StopAsync()
    {
        if (_process is not { } process || State == RunState.Stopping)
            return;
        Set(RunState.Stopping, "Cerrando el proyecto y sus procesos…");
        try
        {
            // «dotnet watch» cierra el proyecto con SIGTERM pero él se queda esperando cambios:
            // no compensa darle mucho tiempo.
            await process.StopAsync(TimeSpan.FromSeconds(_mode == RunMode.Watch ? 3 : 8));
            _process = null;
            Log.Add($"■ {DateTime.Now:HH:mm:ss} Parado desde Taller");
            Set(RunState.Stopped, "");
        }
        catch (TallerException)
        {
            Set(RunState.NotResponding, "No se ha podido parar del todo.");
            throw;
        }
    }

    /// <summary>Actualiza el estado. Se llama cada poco tiempo con los puertos en uso en ese momento.</summary>
    public async Task RefreshAsync(IReadOnlySet<int> listening, CancellationToken ct = default)
    {
        if (State == RunState.Stopping || (State == RunState.Starting && _process is null))
            return;

        if (_process is { Completion.IsCompleted: true } finished)
        {
            var code = await finished.Completion;
            _process = null;
            Log.Add($"■ {DateTime.Now:HH:mm:ss} Ha terminado con código {code}");
            if (code == 0)
                Set(RunState.Stopped, "Ha terminado.");
            else
                Set(RunState.Failed, $"Ha terminado con error (código {code}). Mira su log.");
        }

        var process = _process;
        var url = Project.Profile?.BrowserUrl;
        if (process is not null && url is null)
        {
            Set(RunState.Running, "En marcha.");
            return;
        }

        var port = UsedPorts.FirstOrDefault(listening.Contains);
        if (process is null)
        {
            if (port == 0)
            {
                if (State == RunState.External)
                    Set(RunState.Stopped, "");
                return;
            }
            if (State != RunState.External)
                await SetExternalAsync(port, ct);
            return;
        }

        if (!listening.Contains(url!.Port))
        {
            Set(RunState.Starting, _mode == RunMode.Watch
                ? "Compilando, o esperando a que guardes un cambio. Mira su log."
                : "Compilando y arrancando…");
            return;
        }

        // Una vez que responde se pregunta de tarde en tarde, para no llenar su log de peticiones.
        if (State == RunState.Running && DateTime.UtcNow < _nextProbe)
            return;
        var responds = await _isResponding(url, ct);
        _nextProbe = DateTime.UtcNow + ProbeInterval;
        // Mientras se esperaba la respuesta se ha podido parar.
        if (_process != process || State == RunState.Stopping)
            return;
        if (responds)
            Set(RunState.Running, "Responde.");
        else
            Set(RunState.NotResponding, "El puerto está abierto, pero no contesta. Mira su log.");
    }

    private async Task SetExternalAsync(int port, CancellationToken ct)
    {
        var owner = await Ports.FindOwnerAsync(tools, port, ct);
        Set(RunState.External, $"El puerto {port} ya lo usa {owner ?? "otro programa"}.");
    }

    private void Set(RunState state, string detail) => (State, Detail) = (state, detail);
}
