using System.Runtime.InteropServices;

namespace Taller.Core.Processes;

/// <summary>
/// Una sesión de Linux agrupa un proceso y todos sus descendientes, aunque alguno cambie
/// de grupo o se quede huérfano. Por eso sirve para parar «dotnet watch» entero.
/// </summary>
internal static partial class ProcessSession
{
    private const int SIGTERM = 15;
    private const int SIGKILL = 9;

    [LibraryImport("libc", EntryPoint = "kill", SetLastError = true)]
    private static partial int SendSignal(int pid, int signal);

    /// <summary>Procesos vivos de la sesión, leídos de /proc.</summary>
    public static List<int> Members(int sessionId)
    {
        var members = new List<int>();
        foreach (var folder in Directory.EnumerateDirectories("/proc"))
        {
            if (!int.TryParse(Path.GetFileName(folder), out var pid))
                continue;
            try
            {
                if (ParseStat(File.ReadAllText($"{folder}/stat")) is var (state, session) && session == sessionId && state is not ('Z' or 'X'))
                    members.Add(pid);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // El proceso ha terminado mientras lo leíamos.
            }
        }
        return members;
    }

    /// <summary>
    /// Formato de stat: «pid (nombre) estado padre grupo sesión …». El nombre puede llevar
    /// espacios y paréntesis, así que se lee a partir del último «)».
    /// </summary>
    internal static (char State, int Session) ParseStat(string stat)
    {
        var fields = stat[(stat.LastIndexOf(')') + 2)..].Split(' ');
        return (fields[0][0], int.Parse(fields[3]));
    }

    /// <summary>Pide a todos que terminen (SIGTERM) y mata (SIGKILL) a los que sigan tras el plazo.</summary>
    public static async Task StopAsync(int sessionId, TimeSpan grace)
    {
        Signal(sessionId, SIGTERM);
        if (await WaitEmptyAsync(sessionId, grace))
            return;

        // Se repite por si alguno crea otro proceso justo mientras los matamos.
        for (var attempt = 0; attempt < 5; attempt++)
        {
            Signal(sessionId, SIGKILL);
            if (await WaitEmptyAsync(sessionId, TimeSpan.FromSeconds(1)))
                return;
        }

        throw new TallerException("Algún proceso no ha terminado ni forzándolo.",
            $"Búscalo en la terminal con: ps -s {sessionId}");
    }

    private static void Signal(int sessionId, int signal)
    {
        foreach (var pid in Members(sessionId))
            SendSignal(pid, signal); // Si ya ha terminado devuelve error, y no importa.
    }

    private static async Task<bool> WaitEmptyAsync(int sessionId, TimeSpan limit)
    {
        var end = DateTime.UtcNow + limit;
        while (Members(sessionId).Count > 0)
        {
            if (DateTime.UtcNow >= end)
                return false;
            await Task.Delay(100).ConfigureAwait(false);
        }
        return true;
    }
}
