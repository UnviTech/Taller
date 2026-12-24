using System.Net.NetworkInformation;
using System.Text.RegularExpressions;
using Taller.Core.Processes;

namespace Taller.Core.Projects;

public static partial class Ports
{
    /// <summary>Puertos en los que algún programa de este equipo acepta conexiones.</summary>
    public static Task<HashSet<int>> GetListeningAsync() =>
        Task.Run(() => IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Select(x => x.Port).ToHashSet());

    // Salida de ss: … users:(("Unova.Web",pid=1234,fd=300))
    [GeneratedRegex("""users:\(\("([^"]+)",pid=(\d+)""")]
    private static partial Regex Owner();

    /// <summary>Programa que usa un puerto, o null si no se sabe (por ejemplo, si es de otro usuario).</summary>
    public static async Task<string?> FindOwnerAsync(ICommandRunner runner, int port, CancellationToken ct = default)
    {
        try
        {
            var result = await runner.RunAsync(new Command("ss", "-Hltnp", $"sport = :{port}"), ct: ct).ConfigureAwait(false);
            return Owner().Match(result.Output) is { Success: true } match
                ? $"{match.Groups[1].Value} (proceso {match.Groups[2].Value})"
                : null;
        }
        catch (TallerException)
        {
            return null; // Es solo una ayuda: sin el nombre, el aviso sigue sirviendo.
        }
    }
}
