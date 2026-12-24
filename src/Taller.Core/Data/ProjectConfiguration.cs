using System.Text.Json;
using Taller.Core.Projects;

namespace Taller.Core.Data;

/// <summary>Una cadena de conexión y el archivo del que ha salido. ToString no la enseña.</summary>
public sealed class FoundConnection(string name, string source, string connectionString)
{
    public string Name { get; } = name;
    public string Source { get; } = source;

    public ConnectionInfo Parse() => ConnectionInfo.Parse(connectionString);

    public override string ToString() => $"{Name} ({Source})";
}

/// <summary>
/// Lee las cadenas de conexión de un proyecto con la misma prioridad que ASP.NET Core:
/// user secrets, después appsettings.Development.json y por último appsettings.json.
/// </summary>
public static class ProjectConfiguration
{
    private const string Prefix = "ConnectionStrings:";
    private static readonly string[] SecretWords = ["password", "pwd", "secret", "key", "token"];

    public static async Task<IReadOnlyList<FoundConnection>> FindConnectionsAsync(
        ProjectInfo project, Redactor redactor, string? home = null, CancellationToken ct = default)
    {
        home ??= Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        // De menor a mayor prioridad: cada archivo pisa lo que repita de los anteriores.
        var files = new List<(string Source, string Path)>
        {
            ("appsettings.json", Path.Combine(project.Folder, "appsettings.json")),
            ("appsettings.Development.json", Path.Combine(project.Folder, "appsettings.Development.json")),
        };
        if (project.UserSecretsId is { } id)
            files.Add(("user secrets", Path.Combine(home, ".microsoft/usersecrets", id, "secrets.json")));

        var found = new Dictionary<string, FoundConnection>(StringComparer.OrdinalIgnoreCase);
        foreach (var (source, path) in files)
        {
            foreach (var (key, value) in await ReadAsync(path, source, ct).ConfigureAwait(false))
            {
                if (key.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
                {
                    var name = key[Prefix.Length..];
                    found[name] = new FoundConnection(name, source, value);
                    RegisterPassword(value, redactor);
                }
                // Los muy cortos no se registran: taparían trozos de texto normal.
                else if (value.Length >= 6 && SecretWords.Any(x => key.Contains(x, StringComparison.OrdinalIgnoreCase)))
                {
                    redactor.Register(value);
                }
            }
        }
        return [.. found.Values.OrderBy(x => x.Name)];
    }

    private static void RegisterPassword(string connectionString, Redactor redactor)
    {
        try
        {
            redactor.Register(ConnectionInfo.Parse(connectionString).Password);
        }
        catch (TallerException)
        {
            // No se entiende (puede ser de otro motor): por seguridad se tapa entera.
            redactor.Register(connectionString);
        }
    }

    private static async Task<Dictionary<string, string>> ReadAsync(string path, string source, CancellationToken ct)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (!File.Exists(path))
                return values;
            using var json = JsonDocument.Parse(await File.ReadAllTextAsync(path, ct).ConfigureAwait(false), JsonFiles.Tolerant);
            Flatten(json.RootElement, "", values);
        }
        catch (JsonException ex)
        {
            // No se adjunta la excepción: podría citar el contenido del archivo.
            throw new TallerException($"El archivo de {source} no es un JSON válido (línea {ex.LineNumber + 1}).",
                "Corrígelo desde Rider y vuelve a intentarlo.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new TallerException($"No se puede leer el archivo de {source}.", "Comprueba sus permisos.", ex);
        }
        return values;
    }

    // Convierte { "A": { "B": "x" } } en «A:B» = «x», para tratar igual las dos formas de escribirlo.
    private static void Flatten(JsonElement element, string key, Dictionary<string, string> values)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
                Flatten(property.Value, key.Length == 0 ? property.Name : $"{key}:{property.Name}", values);
        }
        else if (element.ValueKind == JsonValueKind.String)
        {
            values[key] = element.GetString()!;
        }
    }
}
