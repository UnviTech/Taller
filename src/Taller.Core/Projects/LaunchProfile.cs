using System.Text.Json;

namespace Taller.Core.Projects;

/// <summary>Perfil de Properties/launchSettings.json con el que se arranca un proyecto.</summary>
public sealed record LaunchProfile(string Name, IReadOnlyList<Uri> Urls)
{
    /// <summary>Dirección para abrir en el navegador: la https si la hay.</summary>
    public Uri? BrowserUrl => Urls.FirstOrDefault(x => x.Scheme == Uri.UriSchemeHttps) ?? Urls.FirstOrDefault();

    /// <summary>
    /// Elige el perfil con https. «dotnet run» usaría el primero del archivo, que puede ser
    /// el http, así que al arrancar hay que indicarle siempre este nombre.
    /// </summary>
    public static async Task<LaunchProfile?> ReadAsync(string projectFolder, CancellationToken ct = default)
    {
        var path = Path.Combine(projectFolder, "Properties", "launchSettings.json");
        if (!File.Exists(path))
            return null;

        try
        {
            using var json = JsonDocument.Parse(await File.ReadAllTextAsync(path, ct).ConfigureAwait(false), JsonFiles.Tolerant);
            return Choose(json.RootElement);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            throw new TallerException($"No se puede leer launchSettings.json de {Path.GetFileName(projectFolder)}.",
                "Comprueba en Rider que el archivo es correcto.", ex);
        }
    }

    private static LaunchProfile? Choose(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("profiles", out var profiles) || profiles.ValueKind != JsonValueKind.Object)
            return null;

        // Solo los de tipo «Project»: los de IIS Express o Docker no valen para «dotnet run».
        var candidates = profiles.EnumerateObject()
            .Where(x => Text(x.Value, "commandName") == "Project")
            .Select(x => new LaunchProfile(x.Name, ParseUrls(Text(x.Value, "applicationUrl"))))
            .ToList();

        return candidates.FirstOrDefault(x => x.Name.Equals("https", StringComparison.OrdinalIgnoreCase))
            ?? candidates.FirstOrDefault(x => x.Urls.Any(u => u.Scheme == Uri.UriSchemeHttps))
            ?? candidates.FirstOrDefault();
    }

    private static string? Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static List<Uri> ParseUrls(string? urls)
    {
        var result = new List<Uri>();
        foreach (var url in (urls ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            // «Todas las interfaces» no es una dirección que se pueda abrir: se cambia por localhost.
            var usable = url.Replace("://*", "://localhost").Replace("://+", "://localhost")
                .Replace("://0.0.0.0", "://localhost").Replace("://[::]", "://localhost");
            if (Uri.TryCreate(usable, UriKind.Absolute, out var uri))
                result.Add(uri);
        }
        return result;
    }
}
