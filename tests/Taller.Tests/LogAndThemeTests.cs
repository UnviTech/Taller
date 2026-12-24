using Taller.Core;
using Taller.Core.Logs;
using Taller.Core.Theming;

namespace Taller.Tests;

public sealed class LogAndThemeTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("\e[32minfo\e[39m\e[22m: hola", "info: hola")]
    [InlineData("\e]8;;http://x\e\\enlace\e]8;;\e\\", "enlace")]
    [InlineData("\e]0;título\atexto\r", "texto")]
    [InlineData("a\tb [32m] ❌ ñ", "a\tb [32m] ❌ ñ")]
    public void Removes_terminal_codes(string text, string expected) => Assert.Equal(expected, TerminalText.Strip(text));

    [Fact]
    public void Log_keeps_only_the_last_lines()
    {
        var log = new LogBuffer(capacity: 3);
        for (var i = 0; i < 5; i++)
            log.Add($"Línea {i}");

        Assert.Equal([2, 3, 4], log.Snapshot().Select(x => x.Number));
        Assert.Equal("Línea 3", Assert.Single(log.Snapshot("LÍNEA 3")).Text);
        log.Clear();
        Assert.Empty(log.Snapshot());
    }

    [Fact]
    public void Log_gives_only_the_new_lines()
    {
        var log = new LogBuffer(capacity: 3);
        log.Add("a");
        var (lines, first, next) = log.ReadFrom(0);
        Assert.Equal(("a", 0, 1), (Assert.Single(lines).Text, first, next));
        Assert.Empty(log.ReadFrom(next).Lines);

        for (var i = 0; i < 4; i++)
            log.Add("b");
        (lines, first, next) = log.ReadFrom(next);
        Assert.Equal((3, 2, 5), (lines.Count, first, next));

        log.Clear();
        Assert.Equal(5, log.ReadFrom(5).First);
    }

    [Theory]
    [InlineData("fail: Microsoft.EntityFrameworkCore", LogLevel.Error)]
    [InlineData("Program.cs(3,1): error CS0103: no existe", LogLevel.Error)]
    [InlineData("2026-12-24 Logon Error: 18456, Severity: 14, State: 8.", LogLevel.Error)]
    [InlineData("warn: Kestrel", LogLevel.Warning)]
    [InlineData("    0 Errores", LogLevel.Normal)]
    // Fallo conocido del SDK (dotnet/sdk#54309): no es un error del proyecto.
    [InlineData("dotnet watch ❌ Failed to read '/x/obj\\Debug/net10.0/staticwebassets.development.json'", LogLevel.Normal)]
    public void Recognises_level(string text, LogLevel expected) => Assert.Equal(expected, new LogLine(0, text).Level);

    [Fact]
    public void Log_can_be_written_from_several_threads()
    {
        var log = new LogBuffer(5000);
        Parallel.For(0, 20_000, i => log.Add(i.ToString()));

        var numbers = log.Snapshot().Select(x => x.Number).ToList();
        Assert.Equal(Enumerable.Range(15_000, 5000).Select(x => (long)x), numbers);
    }

    [Theory]
    [InlineData("background = \"#1e1e2e\"\nforeground = \"#cdd6f4\"\nred = \"#200000\"", true)]
    [InlineData("background = \"#ffffff\"\nforeground = \"#4c4f69\"\nyellow = \"#ffff00\"\naccent = \"#eeeeee\"", false)]
    [InlineData("background = \"#2d353b\"\nforeground = \"#d3c6aa\"\naccent = \"#7fbbb3\"", true)] // Everforest
    [InlineData("background = \"#ffffff\"", false)] // Falta el texto y el propio es claro
    [InlineData("background = \"#zz\"\nforeground = \"#ñññ\"\n=\nx", true)]
    [InlineData("", true)]
    public void Text_is_always_readable(string toml, bool dark)
    {
        var palette = Palette.Parse(toml);

        Assert.Equal(dark, palette.IsDark);
        foreach (var color in new[] { palette.Text, palette.Dim, palette.Accent, palette.Red, palette.Yellow, palette.Green, palette.Blue })
        {
            Assert.True(color.Contrast(palette.Background) >= 4.5, $"{color} sobre el fondo");
            Assert.True(color.Contrast(palette.Raised) >= 4.5, $"{color} sobre los botones");
        }
        Assert.True(palette.Text.Contrast(palette.Selection) >= 4.5);
        Assert.True(palette.OnAccent.Contrast(palette.Accent) >= 4.5);
    }

    [Fact]
    public async Task Missing_theme_file_uses_own_theme()
    {
        Assert.Equal(Palette.Parse(""), await Palette.ReadAsync("/no/existe/colors.toml", Ct));
    }

    [Fact]
    public async Task Settings_survive_saving_and_a_damaged_file()
    {
        using var folder = new TempFolder();
        var path = Path.Combine(folder.Path, "taller/ajustes.json");
        Assert.Equal("mssql", (await Settings.LoadAsync(path, Ct)).Container);

        await new Settings { Container = "otro", RunModes = { ["/a.csproj"] = RunMode.Watch } }.SaveAsync(path, Ct);
        var loaded = await Settings.LoadAsync(path, Ct);
        Assert.Equal(("otro", RunMode.Watch), (loaded.Container, loaded.RunModes["/a.csproj"]));

        await File.WriteAllTextAsync(path, "{ roto", Ct);
        Assert.Equal("mssql", (await Settings.LoadAsync(path, Ct)).Container);
        Assert.True(File.Exists(path + ".dañado"));
    }
}
