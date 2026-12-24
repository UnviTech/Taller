using Avalonia;

namespace Taller.App;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args) => BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);

    // Equivale al «builder» de Blazor. Rider también llama a este método para la vista previa.
    public static AppBuilder BuildAvaloniaApp()
    {
        var builder = AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace();

        // UsePlatformDetect usa X11, que en Hyprland funciona a través de XWayland. El soporte nativo de
        // Wayland (Avalonia 12.2.2) aún falla al escribir tildes con teclas muertas y al pegar texto con
        // acentos (AvaloniaUI/Avalonia#23268 y #22887), y una vez dibujó la ventana con otro tamaño.
        // TALLER_WAYLAND=1 lo activa, para volver a probarlo cuando se actualice Avalonia.
        return Environment.GetEnvironmentVariable("TALLER_WAYLAND") == "1" ? builder.UseWayland() : builder;
    }
}
