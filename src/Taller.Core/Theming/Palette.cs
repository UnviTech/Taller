namespace Taller.Core.Theming;

/// <summary>
/// Colores de la app, calculados a partir del colors.toml de Omarchy igual que en Recado.
/// Deep = fondos hundidos, Raised = botones, Line = bordes, Dim = texto secundario.
/// </summary>
public sealed record Palette
{
    // Mínimo que piden las normas de accesibilidad para texto normal.
    private const double MinContrast = 4.5;

    public static string OmarchyFile { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        ".local/state/omarchy/current/theme/colors.toml");

    public required bool IsDark { get; init; }
    public required Rgb Background { get; init; }
    public required Rgb Deep { get; init; }
    public required Rgb Raised { get; init; }
    public required Rgb Selection { get; init; }
    public required Rgb Line { get; init; }
    public required Rgb Text { get; init; }
    public required Rgb Dim { get; init; }
    public required Rgb Accent { get; init; }
    /// <summary>Texto que va encima del color de acento.</summary>
    public required Rgb OnAccent { get; init; }
    public required Rgb Red { get; init; }
    public required Rgb Yellow { get; init; }
    public required Rgb Green { get; init; }
    public required Rgb Blue { get; init; }

    /// <summary>Lee el tema activo. Si el archivo no existe o no se puede leer, usa el tema propio.</summary>
    public static async Task<Palette> ReadAsync(string? path = null, CancellationToken ct = default)
    {
        try
        {
            return Parse(await File.ReadAllTextAsync(path ?? OmarchyFile, ct).ConfigureAwait(false));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Parse("");
        }
    }

    /// <summary>Lo que falte o esté mal escrito se sustituye por el color del tema propio.</summary>
    public static Palette Parse(string toml)
    {
        // Basta con las líneas «clave = "#color"»; no compensa añadir una biblioteca de TOML.
        var values = new Dictionary<string, string>();
        foreach (var line in toml.Split('\n'))
            if (line.Split('=', 2) is [var key, var value] && value.Split('"') is [_, var color, ..])
                values[key.Trim()] = color;

        Rgb Get(string key, string fallback) => Rgb.TryParse(values.GetValueOrDefault(key)) ?? Rgb.TryParse(fallback)!.Value;

        var background = Get("background", "#1f2329");
        var text = Get("foreground", "#d5d9e0");
        // Si solo viene uno de los dos, o se parecen demasiado, se usa blanco o negro.
        if (text.Contrast(background) < MinContrast)
            text = BlackOrWhite(background);

        var isDark = background.Luminance < text.Luminance;
        var raised = background.Mix(text, 0.08);

        // Se comprueba sobre Raised, el fondo más parecido al texto: si se lee ahí, se lee en todos.
        Rgb Readable(Rgb color)
        {
            for (var i = 0; i <= 10; i++)
                if (color.Mix(text, i / 10.0) is var mixed && mixed.Contrast(raised) >= MinContrast && mixed.Contrast(background) >= MinContrast)
                    return mixed;
            return text;
        }

        var accent = Readable(Get("accent", "#7aa2f7"));

        // La selección se tiñe del acento, pero menos si con eso el texto deja de leerse.
        var selection = background;
        for (var amount = 0.28; amount > 0 && selection == background; amount -= 0.04)
            if (background.Mix(accent, amount) is var tinted && text.Contrast(tinted) >= MinContrast)
                selection = tinted;

        return new Palette
        {
            IsDark = isDark,
            Background = background,
            Deep = isDark ? background.Mix(new Rgb(0, 0, 0), 0.22) : background.Mix(new Rgb(255, 255, 255), 0.5),
            Raised = raised,
            Selection = selection,
            Line = background.Mix(text, 0.16),
            Text = text,
            Dim = Readable(background.Mix(text, 0.55)),
            Accent = accent,
            OnAccent = BlackOrWhite(accent),
            Red = Readable(Get("red", "#f7768e")),
            Yellow = Readable(Get("yellow", "#e0af68")),
            Green = Readable(Get("green", "#9ece6a")),
            Blue = Readable(Get("blue", "#7aa2f7")),
        };
    }

    private static Rgb BlackOrWhite(Rgb background)
    {
        var (black, white) = (new Rgb(0, 0, 0), new Rgb(255, 255, 255));
        return black.Contrast(background) >= white.Contrast(background) ? black : white;
    }
}
