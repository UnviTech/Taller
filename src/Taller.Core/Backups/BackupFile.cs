using System.Globalization;
using System.Text.RegularExpressions;

namespace Taller.Core.Backups;

public enum BackupKind
{
    Manual,
    BeforeRestore,
    BeforeMigration,
}

/// <summary>
/// Una copia guardada. Todo se sabe por el nombre del archivo, «Base_20261224_173005.bak», así que
/// la lista funciona también con SQL Server parado.
/// </summary>
public sealed partial record BackupFile(string Path, string Database, DateTime CreatedAt, BackupKind Kind, long Size)
{
    private const string DateFormat = "yyyyMMdd_HHmmss";
    private static readonly Dictionary<BackupKind, string> Suffixes = new()
    {
        [BackupKind.Manual] = "",
        [BackupKind.BeforeRestore] = "_antes-de-restaurar",
        [BackupKind.BeforeMigration] = "_antes-de-migrar",
    };

    public static string DefaultFolder { get; } =
        System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Copias-SQL");

    [GeneratedRegex(@"^(.+)_(\d{8}_\d{6})(|_antes-de-restaurar|_antes-de-migrar)\.bak$")]
    private static partial Regex FileName();

    // El nombre de una base admite barras y otros caracteres que un archivo no: se codifican como en una URL.
    public static string BuildName(string database, DateTime createdAt, BackupKind kind) =>
        $"{Uri.EscapeDataString(database)}_{createdAt.ToString(DateFormat, CultureInfo.InvariantCulture)}{Suffixes[kind]}.bak";

    public static BackupFile? TryRead(FileInfo file)
    {
        if (FileName().Match(file.Name) is not { Success: true } match
            || !DateTime.TryParseExact(match.Groups[2].Value, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            return null;
        var kind = Suffixes.First(x => x.Value == match.Groups[3].Value).Key;
        return new BackupFile(file.FullName, Uri.UnescapeDataString(match.Groups[1].Value), date, kind, file.Length);
    }

    /// <summary>Copias de una base, de la más reciente a la más antigua.</summary>
    public static Task<IReadOnlyList<BackupFile>> ListAsync(string folder, string database) => Task.Run<IReadOnlyList<BackupFile>>(() =>
    {
        var directory = new DirectoryInfo(folder);
        if (!directory.Exists)
            return [];
        return [.. directory.EnumerateFiles("*.bak").Select(TryRead).OfType<BackupFile>()
            // SQL Server no distingue mayúsculas en los nombres de las bases.
            .Where(x => x.Database.Equals(database, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(x => x.CreatedAt)];
    });
}
