using System.Diagnostics;
using System.Text;

namespace Taller.Core.Processes;

/// <summary>Un programa con sus argumentos. Environment añade variables a las que ya hay.</summary>
public sealed record Command(string Program, params string[] Arguments)
{
    public string? WorkingDirectory { get; init; }
    public IReadOnlyDictionary<string, string> Environment { get; init; } = new Dictionary<string, string>();

    // El ToString que genera un record enseñaría las variables, y ahí puede ir la contraseña.
    public override string ToString() => $"{Program} {string.Join(' ', Arguments)}";

    /// <param name="ownSession">
    /// Lo lanza con setsid, que le da su propia sesión: así se distinguen después todos sus hijos.
    /// </param>
    internal ProcessStartInfo ToStartInfo(bool ownSession)
    {
        var info = new ProcessStartInfo
        {
            FileName = ToolPath.Find(ownSession ? "setsid" : Program),
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = WorkingDirectory ?? System.Environment.GetFolderPath(System.Environment.SpecialFolder.UserProfile),
        };

        if (ownSession)
            info.ArgumentList.Add(ToolPath.Find(Program));

        // ArgumentList pasa cada argumento por separado: no hay shell que interprete espacios o comillas.
        foreach (var argument in Arguments)
            info.ArgumentList.Add(argument);

        info.Environment["PATH"] = ToolPath.Current;
        // Sin esto MSBuild deja procesos vivos al compilar, que retienen la salida del comando.
        info.Environment["MSBUILDDISABLENODEREUSE"] = "1";
        foreach (var (name, value) in Environment)
            info.Environment[name] = value;

        return info;
    }
}
