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

        // UsePlatformDetect usaría X11 (a través de XWayland). El soporte nativo de Wayland hay que
        // pedirlo aparte. Si diera problemas, TALLER_X11=1 vuelve a XWayland.
        var wayland = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY"));
        return wayland && Environment.GetEnvironmentVariable("TALLER_X11") != "1" ? builder.UseWayland() : builder;
    }
}
