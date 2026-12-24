namespace Taller.Core.Theming;

/// <summary>
/// Avisa cuando cambia el tema de Omarchy. Changed se llama desde un hilo secundario.
/// </summary>
public sealed class ThemeWatcher : IDisposable
{
    private readonly string _file;
    private readonly FileSystemWatcher? _watcher;
    private readonly Timer _timer;
    private Palette? _last;

    public event Action<Palette>? Changed;

    public ThemeWatcher(string? file = null)
    {
        _file = file ?? Palette.OmarchyFile;
        _timer = new Timer(_ => _ = ReadAsync());

        // Omarchy cambia la carpeta «theme» entera por otra, así que vigilar el archivo o esa
        // carpeta dejaría de funcionar tras el primer cambio. Se vigila la que la contiene.
        var folder = Path.GetDirectoryName(Path.GetDirectoryName(_file))!;
        if (!Directory.Exists(folder))
            return;

        _watcher = new FileSystemWatcher(folder);
        _watcher.Created += (_, _) => Schedule();
        _watcher.Changed += (_, _) => Schedule();
        _watcher.Renamed += (_, _) => Schedule();
        _watcher.EnableRaisingEvents = true;
    }

    // Un cambio de tema produce muchos avisos seguidos: se espera a que terminen.
    private void Schedule() => _timer.Change(TimeSpan.FromMilliseconds(250), Timeout.InfiniteTimeSpan);

    private async Task ReadAsync()
    {
        // A mitad del cambio puede no haber archivo. Al terminar llegará otro aviso.
        if (!File.Exists(_file))
            return;
        var palette = await Palette.ReadAsync(_file).ConfigureAwait(false);
        if (palette == _last)
            return;
        _last = palette;
        Changed?.Invoke(palette);
    }

    public void Dispose()
    {
        _watcher?.Dispose();
        _timer.Dispose();
    }
}
