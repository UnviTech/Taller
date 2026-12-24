using System.Data.Common;
using System.Net;
using System.Text.Json;
using Taller.Core.Data;
using Taller.Core.Processes;
using Taller.Core.Sql;

namespace Taller.Core.Migrations;

public enum MigrationState
{
    Pending,
    Applied,
    /// <summary>La base no responde y no se puede saber.</summary>
    Unknown,
}

public sealed record Migration(string Id, string Name, MigrationState State);

/// <summary>Base de datos que usaría EF, según el propio EF. No incluye usuario ni contraseña.</summary>
public sealed record EfTarget(string Provider, string Server, string Database)
{
    public bool IsSqlServer => Provider.EndsWith(".SqlServer", StringComparison.OrdinalIgnoreCase);

    /// <summary>Para saber si es local. No sirve para entrar, porque no lleva contraseña.</summary>
    public ConnectionInfo ToConnection() =>
        ConnectionInfo.Parse(new DbConnectionStringBuilder { ["Server"] = Server, ["Database"] = Database }.ConnectionString);

    /// <summary>La conexión completa del proyecto que va a esta misma base, o null.</summary>
    public ConnectionInfo? FindIn(IEnumerable<FoundConnection> connections)
    {
        foreach (var found in connections)
        {
            try
            {
                var connection = found.Parse();
                if (connection.Server.Equals(Server, StringComparison.OrdinalIgnoreCase)
                    && connection.Database.Equals(Database, StringComparison.OrdinalIgnoreCase))
                    return connection;
            }
            catch (TallerException)
            {
                // Es de otro motor.
            }
        }
        return null;
    }
}

public sealed record MigrationList(EfTarget Target, IReadOnlyList<Migration> Migrations)
{
    public IReadOnlyList<Migration> Pending => [.. Migrations.Where(x => x.State == MigrationState.Pending)];
    public bool IsUnknown => Migrations.Any(x => x.State == MigrationState.Unknown);
}

/// <summary>Consulta y aplica migraciones con el programa dotnet ef.</summary>
/// <param name="isListening">Comprueba si SQL Server responde. Se puede cambiar en los tests.</param>
public sealed class EfMigrations(ICommandRunner runner, Func<IPEndPoint, CancellationToken, Task<bool>>? isListening = null)
{
    // Si la base no responde, EF puede tardar minutos en rendirse.
    private static readonly TimeSpan ListLimit = TimeSpan.FromSeconds(30);

    private readonly Func<IPEndPoint, CancellationToken, Task<bool>> _isListening = isListening ?? SqlServerProbe.IsListeningAsync;

    /// <param name="onLine">Recibe la salida, para enseñarla mientras trabaja.</param>
    public async Task<MigrationList> ReadAsync(EfProjects projects, Action<string> onLine, CancellationToken ct = default)
    {
        // Se compila aparte porque dotnet ef no restaura los paquetes ni explica los errores de compilación.
        var build = await RunAsync(projects, onLine, ct, "build", projects.Startup.Path, "-nologo", "-v", "quiet").ConfigureAwait(false);
        if ((build.Output + build.Error).Contains("No .NET SDKs were found", StringComparison.OrdinalIgnoreCase))
            throw new TallerException("No se encuentra el SDK de .NET.", "Comprueba en la terminal que «mise ls dotnet» lo muestra instalado.");
        if (!build.Success)
            throw new TallerException($"{projects.Startup.Name} no compila.", "Los errores están en la salida: corrígelos y vuelve a consultar.");

        // Esto no se conecta a la base: solo pregunta a EF cuál usaría.
        var info = await EfAsync(projects, onLine, ct, "dbcontext", "info", "--json").ConfigureAwait(false);
        using var json = ReadData(info, "No se ha podido averiguar qué base usa el proyecto.");
        string Get(string name) => json.RootElement.TryGetProperty(name, out var value) ? value.GetString() ?? "" : "";
        var target = new EfTarget(Get("providerName"), Get("dataSource"), Get("databaseName"));

        return new MigrationList(target, await ListAsync(projects, target, onLine, ct).ConfigureAwait(false));
    }

    private async Task<IReadOnlyList<Migration>> ListAsync(EfProjects projects, EfTarget target, Action<string> onLine, CancellationToken ct)
    {
        string[] arguments = ["migrations", "list", "--json"];
        CommandResult? result = null;
        if (await MayAnswerAsync(target, ct).ConfigureAwait(false))
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(ListLimit);
            try
            {
                result = await EfAsync(projects, onLine, limit.Token, arguments).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                onLine("La base no ha respondido a tiempo.");
            }
        }
        // Sin conectar, EF da la lista pero no dice cuáles están aplicadas.
        result ??= await EfAsync(projects, onLine, ct, [.. arguments, "--no-connect"]).ConfigureAwait(false);

        using var json = ReadData(result, "No se ha podido leer la lista de migraciones.");
        return [.. json.RootElement.EnumerateArray().Select(x => new Migration(
            x.GetProperty("id").GetString()!,
            x.GetProperty("name").GetString()!,
            x.GetProperty("applied").ValueKind switch
            {
                JsonValueKind.True => MigrationState.Applied,
                JsonValueKind.False => MigrationState.Pending,
                _ => MigrationState.Unknown,
            }))];
    }

    // En local se comprueba al momento. Un servidor remoto se deja a EF, con su límite de tiempo.
    private async Task<bool> MayAnswerAsync(EfTarget target, CancellationToken ct)
    {
        if (!target.IsSqlServer || target.ToConnection() is not { IsLocal: true, Instance: null } connection)
            return true;
        return await _isListening(new IPEndPoint(IPAddress.Loopback, connection.Port), ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Aplica las pendientes. Usa lo que ya compiló ReadAsync, para que sea lo mismo que se ha confirmado.
    /// No se puede cancelar: cortar una migración a medias es peor que esperar.
    /// </summary>
    public async Task ApplyAsync(EfProjects projects, Action<string> onLine)
    {
        // Sin indicar hasta cuál: así EF solo avanza. Con una concreta podría deshacer otras posteriores.
        var result = await EfAsync(projects, onLine, CancellationToken.None, "database", "update").ConfigureAwait(false);
        if (!result.Success)
            throw Explain(result, "No se han podido aplicar las migraciones.");
    }

    private Task<CommandResult> EfAsync(EfProjects projects, Action<string> onLine, CancellationToken ct, params string[] arguments) =>
        RunAsync(projects, onLine, ct,
        [
            "ef", .. arguments, "--project", projects.Migrations.Path, "--startup-project", projects.Startup.Path,
            "--no-build", "--prefix-output", "--no-color",
        ]);

    private Task<CommandResult> RunAsync(EfProjects projects, Action<string> onLine, CancellationToken ct, params string[] arguments)
    {
        onLine($"▶ dotnet {string.Join(' ', arguments.Where(x => x is not ("--prefix-output" or "--no-color")).Select(ShortName))}");
        // En la carpeta de la solución valen su global.json y sus herramientas locales.
        return runner.RunAsync(new Command("dotnet", arguments) { WorkingDirectory = projects.Folder }, line =>
        {
            // «data:» es el JSON, que ya se enseña como lista.
            if (Prefix(line.Text) is not "data" && line.Text.Trim().Length > 0)
                onLine(Content(line.Text));
        }, ct);

        string ShortName(string argument) => argument.StartsWith('/') ? Path.GetFileNameWithoutExtension(argument) : argument;
    }

    // Con --prefix-output cada línea empieza por «info:    », «error:   »… Los avisos de ASP.NET Core
    // («warn: Microsoft…») llevan un solo espacio y se dejan como están.
    private static string? Prefix(string line) =>
        line.Length > 9 && line[..9].TrimEnd() is ("data:" or "info:" or "warn:" or "error:" or "verbose:") and var prefix
            ? prefix.TrimEnd(':') : null;

    private static string Content(string line) => Prefix(line) switch
    {
        "info" or "verbose" => line[9..],
        "error" => "fail: " + line[9..], // Así el log la pinta en rojo.
        _ => line,
    };

    private static JsonDocument ReadData(CommandResult result, string problem)
    {
        if (!result.Success)
            throw Explain(result, problem);
        try
        {
            return JsonDocument.Parse(string.Concat(result.Output.Split('\n').Where(x => Prefix(x) == "data").Select(x => x[9..])));
        }
        catch (JsonException)
        {
            throw new TallerException($"{problem} dotnet ef ha contestado algo que Taller no entiende.", "Mira la salida.");
        }
    }

    private static TallerException Explain(CommandResult result, string problem)
    {
        var all = result.Output + "\n" + result.Error;
        bool Has(string text) => all.Contains(text, StringComparison.OrdinalIgnoreCase);

        if (Has("dotnet-ef does not exist") || Has("specified command or file was not found"))
            return new TallerException("No está instalada la herramienta dotnet-ef.", "Instálala con: dotnet tool install --global dotnet-ef");
        if (Has("More than one DbContext was found"))
            return new TallerException("El proyecto tiene varios DbContext, y Taller solo maneja uno.", "Aplica esas migraciones desde la terminal con --context.");
        if (Has("doesn't reference Microsoft.EntityFrameworkCore.Design"))
            return new TallerException("El proyecto de inicio elegido no usa el paquete Microsoft.EntityFrameworkCore.Design.", "Elige otro proyecto de inicio.");

        // La última: las anteriores son la orden SQL que ha fallado y la traza.
        var reason = all.Split('\n').LastOrDefault(x => Prefix(x) == "error")?[9..].Trim();
        return new TallerException(reason is null ? problem : $"{problem} EF dice: {reason.TrimEnd('.')}.", "Tienes el resto en la salida.");
    }
}
