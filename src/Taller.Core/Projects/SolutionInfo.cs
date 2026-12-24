using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Taller.Core.Projects;

/// <param name="Warnings">Proyectos que no se han podido leer; el resto de la solución sigue sirviendo.</param>
public sealed partial record SolutionInfo(string Path, IReadOnlyList<ProjectInfo> Projects, IReadOnlyList<string> Warnings)
{
    private static readonly string[] ProjectExtensions = [".csproj", ".fsproj", ".vbproj"];
    private static readonly string[] IgnoredFolders = ["bin", "obj", "node_modules"];

    // Project("{tipo}") = "Nombre", "Carpeta\Nombre.csproj", "{id}"
    [GeneratedRegex("""^\s*Project\("[^"]*"\)\s*=\s*"[^"]*"\s*,\s*"([^"]+)"\s*,""", RegexOptions.Multiline)]
    private static partial Regex SlnProject();

    public static async Task<SolutionInfo> ReadAsync(string path, CancellationToken ct = default)
    {
        IEnumerable<string> paths;
        try
        {
            var text = await File.ReadAllTextAsync(path, ct).ConfigureAwait(false);
            paths = path.EndsWith(".slnx", StringComparison.OrdinalIgnoreCase)
                ? XDocument.Parse(text).Descendants("Project").Select(x => (string?)x.Attribute("Path") ?? "").ToList()
                : SlnProject().Matches(text).Select(x => x.Groups[1].Value).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or XmlException)
        {
            throw new TallerException($"No se puede leer la solución {System.IO.Path.GetFileName(path)}.",
                "Comprueba que el archivo existe y que se abre en Rider, o elige otra.", ex);
        }

        var folder = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path))!;
        var projects = new List<ProjectInfo>();
        var warnings = new List<string>();
        foreach (var relative in paths)
        {
            // Las soluciones hechas en Windows separan las carpetas con «\».
            var file = System.IO.Path.GetFullPath(System.IO.Path.Combine(folder, relative.Replace('\\', '/')));
            if (!ProjectExtensions.Contains(System.IO.Path.GetExtension(file), StringComparer.OrdinalIgnoreCase))
                continue;
            try
            {
                projects.Add(await ProjectInfo.ReadAsync(file, ct).ConfigureAwait(false));
            }
            catch (TallerException ex)
            {
                warnings.Add(ex.Message);
            }
        }
        return new SolutionInfo(path, projects, warnings);
    }

    /// <summary>Soluciones que hay en una carpeta, para sugerirlas.</summary>
    public static Task<IReadOnlyList<string>> FindAsync(string root, int depth = 3, CancellationToken ct = default) =>
        // Recorrer el disco puede tardar: se hace en otro hilo para no parar la ventana.
        Task.Run<IReadOnlyList<string>>(() =>
        {
            var found = new List<string>();
            if (Directory.Exists(root))
                Search(root, depth, found, ct);
            return [.. found.Order()];
        }, ct);

    private static void Search(string folder, int depth, List<string> found, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        try
        {
            found.AddRange(Directory.EnumerateFiles(folder)
                .Where(x => System.IO.Path.GetExtension(x).ToLowerInvariant() is ".sln" or ".slnx"));
            if (depth == 0)
                return;
            foreach (var child in Directory.EnumerateDirectories(folder))
                if (System.IO.Path.GetFileName(child) is var name && name[0] != '.' && !IgnoredFolders.Contains(name))
                    Search(child, depth - 1, found, ct);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Una carpeta sin permiso no impide sugerir las demás.
        }
    }
}
