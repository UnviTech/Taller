namespace Taller.Core.Processes;

/// <summary>
/// Al abrir la app desde el menú no se carga la configuración de la terminal y pueden
/// faltar dotnet (mise) y dotnet-ef. Aquí se completa el PATH.
/// </summary>
public static class ToolPath
{
    public static string Build(string? currentPath, string home)
    {
        string[] extra = [Path.Combine(home, ".local/share/mise/shims"), Path.Combine(home, ".dotnet/tools")];
        var current = (currentPath ?? "/usr/local/bin:/usr/bin").Split(':', StringSplitOptions.RemoveEmptyEntries);

        // Los shims van delante: /usr/bin/dotnet existe en Omarchy, pero no trae el SDK.
        return string.Join(':', extra.Concat(current).Distinct());
    }

    public static string Current { get; } = Build(
        Environment.GetEnvironmentVariable("PATH"),
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

    /// <summary>
    /// Ruta completa de un programa. Hace falta porque Process.Start busca con el PATH de
    /// Taller, no con el que le damos al proceso hijo.
    /// </summary>
    public static string Find(string program, string? path = null)
    {
        if (program.Contains('/'))
            return program;

        foreach (var folder in (path ?? Current).Split(':'))
        {
            var file = Path.Combine(folder, program);
            if (File.Exists(file) && (File.GetUnixFileMode(file) & UnixFileMode.UserExecute) != 0)
                return file;
        }

        throw new TallerException($"No se encuentra el programa «{program}».",
            "Comprueba que está instalado y que se puede ejecutar desde la terminal.");
    }
}
