using Taller.Core.Processes;

namespace Taller.Core.Data;

/// <summary>Ejecuta SQL con el sqlcmd que viene dentro del contenedor.</summary>
public sealed class SqlCmd(ICommandRunner runner)
{
    /// <summary>Devuelve las filas, con las columnas separadas por «|».</summary>
    public async Task<string> RunAsync(string container, ConnectionInfo connection, string sql, string problem, bool headers = false)
    {
        if (connection.User.Length == 0)
            throw new TallerException("La cadena de conexión no lleva usuario y contraseña.",
                "Taller los necesita para entrar en SQL Server: añádelos en los user secrets del proyecto.");

        var command = new Command("docker",
        [
            // Con -e y solo el nombre, docker toma el valor de su propio entorno: la contraseña no
            // aparece en los argumentos, que cualquiera puede ver en la lista de procesos.
            "exec", "-e", "SQLCMDPASSWORD", container, "/opt/mssql-tools18/bin/sqlcmd",
            "-S", "localhost", "-U", connection.User, "-d", "master",
            "-C",                // Acepta el certificado del contenedor, que es autofirmado.
            "-b",                // Devuelve un código de error si falla el SQL.
            "-x",                // No sustituye $(variables): un nombre podría contenerlas.
            "-l", "15",          // Segundos de espera para entrar.
            "-W", "-s", "|",     // Sin espacios de relleno y con «|» entre columnas.
            .. headers ? Array.Empty<string>() : ["-h", "-1"],
            "-Q", $"SET NOCOUNT ON; {sql}",
        ])
        {
            Environment = new Dictionary<string, string> { ["SQLCMDPASSWORD"] = connection.Password },
        };

        var result = await runner.RunAsync(command).ConfigureAwait(false);
        return result.Success ? result.Output.Trim() : throw Explain(problem, result.Output + "\n" + result.Error);
    }

    private static TallerException Explain(string problem, string output)
    {
        if (output.Contains("Login failed", StringComparison.OrdinalIgnoreCase))
            return new TallerException($"{problem} SQL Server ha rechazado el usuario o la contraseña.",
                "Comprueba la cadena de conexión en los user secrets.");

        // Cada error son dos líneas: «Msg 3201, Level 16…» y el texto. El progreso y el resumen final no aportan nada.
        var lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(x => !x.StartsWith("Msg ") && !x.StartsWith("Processed ") && !x.EndsWith("is terminating abnormally.")).Take(4);
        return new TallerException($"{problem} SQL Server dice: {string.Join(' ', lines)}", "Tienes más detalles en el log de SQL Server.");
    }
}
