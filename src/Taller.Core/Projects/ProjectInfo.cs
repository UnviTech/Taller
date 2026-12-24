using System.Xml;
using System.Xml.Linq;

namespace Taller.Core.Projects;

public sealed record ProjectInfo(string Name, string Path)
{
    public string Folder => System.IO.Path.GetDirectoryName(Path)!;
    public bool IsRunnable { get; init; }
    public string? UserSecretsId { get; init; }
    public LaunchProfile? Profile { get; init; }

    public static async Task<ProjectInfo> ReadAsync(string path, CancellationToken ct = default)
    {
        XDocument xml;
        try
        {
            await using var file = File.OpenRead(path);
            xml = await XDocument.LoadAsync(file, LoadOptions.None, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or XmlException)
        {
            throw new TallerException($"No se puede leer el proyecto {System.IO.Path.GetFileName(path)}.",
                "Comprueba que existe y que se abre en Rider.", ex);
        }

        // Se busca por nombre local porque los proyectos antiguos llevan un espacio de nombres XML.
        string? Property(string name) => xml.Descendants().LastOrDefault(x => x.Name.LocalName == name)?.Value.Trim();

        var sdk = (string?)xml.Root?.Attribute("Sdk") ?? "";
        var isTest = string.Equals(Property("IsTestProject"), "true", StringComparison.OrdinalIgnoreCase)
            || xml.Descendants().Any(x => x.Name.LocalName == "PackageReference"
                && ((string?)x.Attribute("Include") ?? "") is var package
                && (package.Equals("Microsoft.NET.Test.Sdk", StringComparison.OrdinalIgnoreCase)
                    || package.StartsWith("xunit.v3", StringComparison.OrdinalIgnoreCase)));

        // Los proyectos web y los worker se ejecutan aunque no pongan OutputType.
        var runnable = Property("OutputType")?.ToLowerInvariant() switch
        {
            "exe" or "winexe" => true,
            "library" => false,
            _ => new[] { "Microsoft.NET.Sdk.Web", "Microsoft.NET.Sdk.Worker", "Microsoft.NET.Sdk.BlazorWebAssembly" }
                .Contains(sdk.Split('/')[0], StringComparer.OrdinalIgnoreCase),
        };

        var project = new ProjectInfo(System.IO.Path.GetFileNameWithoutExtension(path), path)
        {
            IsRunnable = runnable && !isTest,
            UserSecretsId = Property("UserSecretsId") is { Length: > 0 } id ? id : null,
        };
        return project.IsRunnable
            ? project with { Profile = await LaunchProfile.ReadAsync(project.Folder, ct).ConfigureAwait(false) }
            : project;
    }
}
