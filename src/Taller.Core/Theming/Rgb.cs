using System.Globalization;

namespace Taller.Core.Theming;

/// <summary>Color sin depender de Avalonia, para poder probar los cálculos sin ventana.</summary>
public readonly record struct Rgb(byte R, byte G, byte B)
{
    /// <summary>Lee «#rrggbb»; admite que detrás venga la transparencia y la ignora.</summary>
    public static Rgb? TryParse(string? text)
    {
        if (text is null || text.Length is not (7 or 9) || text[0] != '#'
            || !uint.TryParse(text.AsSpan(1, 6), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var n))
            return null;
        return new Rgb((byte)(n >> 16), (byte)(n >> 8), (byte)n);
    }

    /// <summary>Mezcla con otro color: 0 deja este y 1 da el otro.</summary>
    public Rgb Mix(Rgb other, double amount)
    {
        byte Channel(byte a, byte b) => (byte)Math.Round(a + (b - a) * amount);
        return new Rgb(Channel(R, other.R), Channel(G, other.G), Channel(B, other.B));
    }

    /// <summary>Claridad que percibe el ojo, de 0 a 1 (fórmula de las normas WCAG).</summary>
    public double Luminance
    {
        get
        {
            static double Linear(byte value)
            {
                var c = value / 255.0;
                return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
            }
            return 0.2126 * Linear(R) + 0.7152 * Linear(G) + 0.0722 * Linear(B);
        }
    }

    /// <summary>Contraste entre dos colores, de 1 (iguales) a 21 (blanco y negro).</summary>
    public double Contrast(Rgb other)
    {
        var (a, b) = (Luminance + 0.05, other.Luminance + 0.05);
        return Math.Max(a, b) / Math.Min(a, b);
    }

    public override string ToString() => $"#{R:x2}{G:x2}{B:x2}";
}
