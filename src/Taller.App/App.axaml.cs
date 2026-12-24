using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Taller.App.Theming;
using Taller.App.ViewModels;
using Taller.App.Views;
using Taller.Core;
using Taller.Core.Backups;
using Taller.Core.Data;
using Taller.Core.Migrations;
using Taller.Core.Processes;
using Taller.Core.Sql;
using Taller.Core.Theming;

namespace Taller.App;

public partial class App : Application
{
    private ThemeWatcher? _themeWatcher;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        // Aquí sí se espera de forma síncrona: aún no hay ventana que congelar, y así nace ya con sus
        // colores. Task.Run evita que la espera se bloquee a sí misma en el hilo de la interfaz.
        ThemeApplier.Apply(this, Task.Run(() => Palette.ReadAsync()).GetAwaiter().GetResult());

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // Los avisos llegan en otro hilo, y la interfaz solo se puede tocar desde el suyo.
            // Dispatcher.UIThread.Post es el InvokeAsync de Blazor.
            _themeWatcher = new ThemeWatcher();
            _themeWatcher.Changed += palette => Dispatcher.UIThread.Post(() => ThemeApplier.Apply(this, palette));
            desktop.Exit += (_, _) => _themeWatcher.Dispose();

            desktop.MainWindow = new MainWindow(CreateViewModel());
        }
        base.OnFrameworkInitializationCompleted();
    }

    // Aquí se unen las piezas a mano. Son pocas y no compensa un contenedor de dependencias.
    private static MainWindowViewModel CreateViewModel()
    {
        var settings = Task.Run(() => Settings.LoadAsync()).GetAwaiter().GetResult();
        var runner = new CommandRunner(Redactor.Default);
        Func<Task> save = () => settings.SaveAsync();
        var container = new SqlServerContainer(runner);
        var sqlServer = new SqlServerViewModel(container, settings, save);
        var backups = new DatabaseBackups(runner, container);
        return new MainWindowViewModel(
            sqlServer,
            new ProjectsViewModel(runner, Redactor.Default, settings, save),
            new BackupsViewModel(backups, sqlServer),
            new MigrationsViewModel(new EfMigrations(runner), backups, sqlServer, Redactor.Default, settings, save),
            new SqlServerLog(Redactor.Default));
    }
}
