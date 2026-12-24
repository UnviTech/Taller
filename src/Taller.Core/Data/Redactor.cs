using System.Collections.Immutable;
using System.Text.RegularExpressions;

namespace Taller.Core.Data;

/// <summary>
/// Tapa las contraseñas en cualquier texto antes de mostrarlo o guardarlo. Toda la salida de
/// los procesos pasa por aquí. Conoce los valores que se le registran y, además, reconoce la
/// forma «Password=…» de las cadenas de conexión.
/// </summary>
public sealed partial class Redactor
{
    public const string Mask = "••••";

    /// <summary>El que usa la aplicación: al leer los secretos de un proyecto se registran en él.</summary>
    public static Redactor Default { get; } = new();

    private readonly Lock _lock = new();
    // De más largo a más corto: si un secreto contiene a otro, primero se tapa el largo.
    private ImmutableArray<string> _secrets = [];

    [GeneratedRegex("""\b(password|pwd)(\s*=\s*)("(?:[^"]|"")*"|'(?:[^']|'')*'|[^;"'\s][^;"']*)""", RegexOptions.IgnoreCase)]
    private static partial Regex PasswordInConnectionString();

    public void Register(string? secret)
    {
        if (string.IsNullOrWhiteSpace(secret))
            return;

        // Dentro de un JSON las comillas y barras van escapadas: esa forma también se tapa.
        var inJson = System.Text.Json.JsonEncodedText.Encode(secret).ToString();
        lock (_lock)
            _secrets = [.. _secrets.Append(secret).Append(inJson).Distinct().OrderByDescending(x => x.Length)];
    }

    public string Clean(string text)
    {
        foreach (var secret in _secrets)
            text = text.Replace(secret, Mask, StringComparison.Ordinal);
        return PasswordInConnectionString().Replace(text, "$1$2" + Mask);
    }
}
