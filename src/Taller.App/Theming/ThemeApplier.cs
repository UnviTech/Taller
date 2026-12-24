using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Styling;
using Taller.Core.Theming;

namespace Taller.App.Theming;

/// <summary>
/// Pasa los colores a los recursos de la aplicación. Un recurso es como una variable de CSS:
/// en el XAML se usa con {DynamicResource Nombre} y la ventana se repinta sola al cambiarlo.
/// </summary>
public static class ThemeApplier
{
    public static void Apply(Application app, Palette p)
    {
        app.RequestedThemeVariant = p.IsDark ? ThemeVariant.Dark : ThemeVariant.Light;

        // Los colores propios de Taller.
        Set(p.Background, "AppBackground");
        Set(p.Deep, "AppDeep");
        Set(p.Raised, "AppRaised");
        Set(p.Selection, "AppSelection");
        Set(p.Line, "AppLine");
        Set(p.Text, "AppText");
        Set(p.Dim, "AppDim");
        Set(p.Accent, "AppAccent");
        Set(p.OnAccent, "AppOnAccent");
        Set(p.Red, "AppRed");
        Set(p.Yellow, "AppYellow");
        Set(p.Green, "AppGreen");
        Set(p.Blue, "AppBlue");

        // Los nombres que usa el tema Fluent por dentro.
        var hover = p.Raised.Mix(p.Text, 0.08);
        Set(p.Raised, "ButtonBackground", "ButtonBackgroundDisabled", "ButtonBorderBrushDisabled");
        Set(p.Line, "ButtonBorderBrush");
        Set(hover, "ButtonBackgroundPointerOver");
        Set(p.Selection, "ButtonBackgroundPressed", "TextControlSelectionHighlightColor");
        Set(p.Text, "ButtonForeground", "ButtonForegroundPointerOver", "ButtonForegroundPressed",
            "TextControlForeground", "TextControlForegroundPointerOver", "TextControlForegroundFocused",
            "ToolTipForeground");
        // Un botón desactivado se ve apagado a propósito, pero sin llegar a desaparecer.
        Set(p.Background.Mix(p.Text, 0.42), "ButtonForegroundDisabled", "TextControlForegroundDisabled");
        Set(p.Deep, "TextControlBackground", "TextControlBackgroundPointerOver", "TextControlBackgroundFocused",
            "TextControlBackgroundDisabled", "ToolTipBackground");
        Set(p.Line, "TextControlBorderBrush", "TextControlBorderBrushDisabled", "ToolTipBorderBrush");
        Set(p.Dim, "TextControlBorderBrushPointerOver", "TextControlPlaceholderForeground",
            "TextControlPlaceholderForegroundPointerOver", "TextControlPlaceholderForegroundFocused");
        Set(p.Accent, "TextControlBorderBrushFocused");

        void Set(Rgb color, params string[] names)
        {
            // Immutable: se puede compartir entre controles sin coste.
            var brush = new ImmutableSolidColorBrush(Color.FromRgb(color.R, color.G, color.B));
            foreach (var name in names)
                app.Resources[name] = brush;
        }
    }
}
