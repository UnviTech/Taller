using System.Threading.Channels;
using Taller.Core.Theming;

namespace Taller.Tests;

public class ThemeWatcherTests
{
    [Fact]
    public async Task Notices_every_change_even_if_the_folder_is_replaced()
    {
        using var folder = new TempFolder();
        var file = folder.Write("current/theme/colors.toml", "background = \"#101010\"");
        var changes = Channel.CreateUnbounded<Palette>();
        using var watcher = new ThemeWatcher(file);
        watcher.Changed += x => changes.Writer.TryWrite(x);

        // Dos veces, porque el fallo típico es dejar de avisar tras el primer cambio.
        foreach (var color in new[] { "#fafafa", "#202020" })
        {
            folder.Write("nuevo/colors.toml", $"background = \"{color}\"");
            Directory.Delete(Path.Combine(folder.Path, "current/theme"), recursive: true);
            Directory.Move(Path.Combine(folder.Path, "nuevo"), Path.Combine(folder.Path, "current/theme"));

            var palette = await changes.Reader.ReadAsync(TestContext.Current.CancellationToken)
                .AsTask().WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Assert.Equal(color, palette.Background.ToString());
        }
    }

    [Fact]
    public void Works_without_omarchy()
    {
        using var watcher = new ThemeWatcher("/no/existe/theme/colors.toml");
    }
}
