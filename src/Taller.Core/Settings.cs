using System.Text.Json;
using System.Text.Json.Serialization;

namespace Taller.Core;

public enum RunMode
{
    Normal,
    Watch,
}

/// <summary>Proyectos de EF Core elegidos a mano para una solución.</summary>
public sealed record MigrationProjects(string Migrations, string Startup);

/// <summary>Lo que recuerda la app entre usos. Aquí nunca se guarda una contraseña.</summary>
public sealed class Settings
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    // DoNotVerify: sin él, .NET devuelve una ruta vacía cuando ~/.config todavía no existe.
    public static string DefaultFile { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.DoNotVerify),
        "taller", "ajustes.json");

    // Dos cambios seguidos no deben escribir el archivo a la vez.
    private readonly SemaphoreSlim _saving = new(1);

    public string Container { get; set; } = "mssql";
    public string? LastSolution { get; set; }
    /// <summary>Último modo de arranque, por ruta de proyecto.</summary>
    public Dictionary<string, RunMode> RunModes { get; set; } = [];
    /// <summary>Por ruta de solución.</summary>
    public Dictionary<string, MigrationProjects> Migrations { get; set; } = [];

    public static async Task<Settings> LoadAsync(string? path = null, CancellationToken ct = default)
    {
        path ??= DefaultFile;
        try
        {
            if (!File.Exists(path))
                return new Settings();
            return JsonSerializer.Deserialize<Settings>(await File.ReadAllTextAsync(path, ct).ConfigureAwait(false), Options) ?? new Settings();
        }
        catch (JsonException)
        {
            // Unos ajustes dañados no deben impedir abrir la app. Se aparta el archivo por si se quiere revisar.
            File.Move(path, path + ".dañado", overwrite: true);
            return new Settings();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Sin permiso de lectura se sigue con los valores por defecto.
            return new Settings();
        }
    }

    public async Task SaveAsync(string? path = null, CancellationToken ct = default)
    {
        path ??= DefaultFile;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await _saving.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            // Se escribe aparte y se cambia de golpe: si algo falla a medias, queda el anterior.
            var temporary = path + ".tmp";
            await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(this, Options), ct).ConfigureAwait(false);
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            _saving.Release();
        }
    }
}
