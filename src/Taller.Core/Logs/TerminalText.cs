using System.Text.RegularExpressions;

namespace Taller.Core.Logs;

public static partial class TerminalText
{
    // Por orden: colores y cursor (ESC [ … letra), títulos y enlaces (ESC ] … BEL o ESC \),
    // otras secuencias cortas y caracteres de control sueltos. El tabulador se conserva.
    [GeneratedRegex(@"\x1B\[[0-?]*[ -/]*[@-~]|\x1B\][^\x07\x1B]*(?:\x07|\x1B\\)|\x1B[ -/]*[0-~]|[\x00-\x08\x0B-\x1F\x7F]")]
    private static partial Regex ControlCodes();

    /// <summary>Quita los códigos de color y de control que solo entiende una terminal.</summary>
    public static string Strip(string text) => ControlCodes().Replace(text, "");
}
