namespace Taller.Core.Data;

/// <summary>Escapado de nombres y textos para las órdenes que no admiten parámetros (BACKUP, RESTORE…).</summary>
public static class SqlText
{
    private static readonly string[] SystemDatabases = ["master", "model", "msdb", "tempdb", "resource", "mssqlsystemresource", "distribution"];

    /// <summary>Nombre de un objeto: [nombre], con cada ] duplicado.</summary>
    public static string Name(string name)
    {
        // 128 es el máximo de SQL Server.
        if (string.IsNullOrWhiteSpace(name) || name.Length > 128 || name.Any(char.IsControl))
            throw new TallerException("El nombre de la base de datos no es válido.",
                "Revisa el valor de Database en la cadena de conexión.");
        return $"[{name.Replace("]", "]]")}]";
    }

    /// <summary>Texto literal: N'texto', con cada ' duplicada.</summary>
    public static string Literal(string text) => $"N'{text.Replace("'", "''")}'";

    /// <summary>Sin nombre SQL Server usaría master, así que un nombre vacío también cuenta como de sistema.</summary>
    public static bool IsSystemDatabase(string name) =>
        string.IsNullOrWhiteSpace(name) || SystemDatabases.Contains(name.Trim(), StringComparer.OrdinalIgnoreCase);
}
