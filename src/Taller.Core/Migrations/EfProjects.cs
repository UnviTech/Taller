using Taller.Core.Projects;

namespace Taller.Core.Migrations;

/// <param name="Folder">Carpeta de la solución, donde se ejecuta dotnet ef.</param>
/// <param name="Migrations">Proyecto que contiene las migraciones.</param>
/// <param name="Startup">Proyecto de inicio, que tiene la configuración y la cadena de conexión.</param>
public sealed record EfProjects(string Folder, ProjectInfo Migrations, ProjectInfo Startup)
{
    /// <summary>Busca los dos proyectos. Devuelve null en el que no encuentre.</summary>
    public static Task<(ProjectInfo? Migrations, ProjectInfo? Startup)> DetectAsync(IReadOnlyList<ProjectInfo> projects) =>
        Task.Run<(ProjectInfo?, ProjectInfo?)>(() =>
    {
        // EF crea este archivo junto a las migraciones, así que las delata aunque la carpeta se llame de otra forma.
        var migrations = projects.FirstOrDefault(HasSnapshot);
        if (migrations is null)
            return (null, null);

        // dotnet ef exige el paquete Design en el proyecto de inicio, y este tiene que llegar hasta las migraciones.
        var startup = projects.Where(x => x.IsRunnable)
            .OrderByDescending(x => x.HasEfDesign)
            .ThenByDescending(x => Reaches(x, migrations, projects))
            .FirstOrDefault();
        return (migrations, startup);
    });

    private static bool HasSnapshot(ProjectInfo project)
    {
        try
        {
            var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
            return Directory.EnumerateFiles(project.Folder, "*ModelSnapshot.cs", options)
                .Any(x => !Path.GetRelativePath(project.Folder, x).Split('/').Any(y => y is "bin" or "obj"));
        }
        catch (IOException)
        {
            return false;
        }
    }

    private static bool Reaches(ProjectInfo from, ProjectInfo target, IReadOnlyList<ProjectInfo> projects)
    {
        var pending = new Queue<string>([from.Path]);
        var seen = new HashSet<string>();
        while (pending.TryDequeue(out var path))
        {
            if (path == target.Path)
                return true;
            if (seen.Add(path) && projects.FirstOrDefault(x => x.Path == path) is { } project)
                foreach (var reference in project.References)
                    pending.Enqueue(reference);
        }
        return false;
    }
}
