using System.Data.Common;
using System.Net;

namespace Taller.Core.Data;

/// <summary>Datos de una cadena de conexión de SQL Server. La contraseña no sale nunca en ToString.</summary>
public sealed class ConnectionInfo
{
    public string Server { get; }
    public string Host { get; }
    public int Port { get; } = 1433;
    /// <summary>Nombre de instancia (servidor\INSTANCIA) o null.</summary>
    public string? Instance { get; }
    public string Database { get; }
    public string User { get; }
    public string Password { get; }

    /// <summary>Si apunta a este equipo. Ante la duda, no: las copias solo se permiten en local.</summary>
    public bool IsLocal { get; }

    private ConnectionInfo(string server, string database, string user, string password)
    {
        (Server, Database, User, Password) = (server, database, user, password);

        // Formatos: «tcp:servidor,puerto», «servidor\instancia», «(local)» o «.»
        var address = server.StartsWith("tcp:", StringComparison.OrdinalIgnoreCase) ? server[4..] : server;
        if (address.Split(',', 2) is [var left, var port])
        {
            address = left;
            Port = int.TryParse(port.Trim(), out var number) && number is > 0 and <= 65535
                ? number
                : throw Invalid("el puerto del servidor no es un número válido");
        }
        if (address.Split('\\', 2) is [var name, var instance])
            (address, Instance) = (name, instance.Trim());

        Host = address.Trim();
        IsLocal = IsLocalHost(Host);
    }

    public static ConnectionInfo Parse(string connectionString)
    {
        var values = new DbConnectionStringBuilder();
        try
        {
            values.ConnectionString = connectionString;
        }
        catch (ArgumentException)
        {
            // Sin la excepción original: su mensaje podría repetir trozos de la cadena.
            throw Invalid("no tiene el formato «Clave=valor;Clave=valor»");
        }

        var server = Get(values, "Server", "Data Source", "Addr", "Address", "Network Address");
        if (server.Length == 0)
            throw Invalid("no indica el servidor");

        return new ConnectionInfo(server,
            Get(values, "Database", "Initial Catalog"),
            Get(values, "User Id", "UID", "User"),
            Get(values, "Password", "PWD"));
    }

    // Cada dato admite varios nombres, los mismos que acepta SqlClient.
    private static string Get(DbConnectionStringBuilder values, params string[] names)
    {
        foreach (var name in names)
            if (values.TryGetValue(name, out var value))
                return value.ToString()!.Trim();
        return "";
    }

    private static bool IsLocalHost(string host)
    {
        if (host is "." || new[] { "(local)", "localhost", Environment.MachineName }.Contains(host, StringComparer.OrdinalIgnoreCase))
            return true;
        return IPAddress.TryParse(host.Trim('[', ']'), out var ip) && IPAddress.IsLoopback(ip);
    }

    private static TallerException Invalid(string reason) =>
        new($"La cadena de conexión no es válida: {reason}.",
            "Revísala en los user secrets o en appsettings del proyecto de inicio.");

    public override string ToString() => $"{Server} / {Database}";
}
