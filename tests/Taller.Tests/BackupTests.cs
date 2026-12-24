using System.Text.RegularExpressions;
using Taller.Core;
using Taller.Core.Backups;
using Taller.Core.Data;
using Taller.Core.Processes;
using Taller.Core.Sql;

namespace Taller.Tests;

public class BackupTests
{
    private const string Password = "Secreta-123";
    private static readonly DateTime Date = new(2026, 12, 24, 17, 30, 5);

    private static ConnectionInfo Connection(string server = "localhost", string database = "Prueba") =>
        ConnectionInfo.Parse($"Server={server};Database={database};User Id=sa;Password={Password}");

    /// <summary>Un docker con SQL Server de mentira. «Fail» es un trozo de la orden que debe fallar.</summary>
    private sealed class FakeServer(string folder)
    {
        public string? Fail { get; set; }
        public string State { get; set; } = "ONLINE MULTI_USER";
        public string BackupOf { get; set; } = "Prueba";
        public int Port { get; set; } = 1433;
        public FakeRunner Runner { get; private set; } = null!;
        public List<Command> Sql { get; } = [];

        public DatabaseBackups Build()
        {
            Runner = new FakeRunner(Answer);
            return new DatabaseBackups(Runner, new SqlServerContainer(Runner, (_, _) => Task.FromResult(true)), folder);
        }

        private CommandResult Answer(Command command)
        {
            var text = command.ToString();
            if (command.Arguments.Contains("-Q"))
                Sql.Add(command);
            if (Fail is not null && text.Contains(Fail))
                return new CommandResult(1, "Msg 3013, Level 16, State 1\nFallo inventado", "");
            if (command.Arguments[0] == "inspect")
                return Ok($$$"""{"state":"running","ports":{"1433/tcp":[{"HostIp":"127.0.0.1","HostPort":"{{{Port}}}"}]}}""");
            if (command.Arguments[0] == "cp" && !command.Arguments[2].Contains(":/tmp/"))
                File.WriteAllText(command.Arguments[2], "copia");
            if (text.Contains(" stat "))
                return Ok("5\n");
            if (text.Contains("sys.databases"))
                return Ok(State);
            if (text.Contains("HEADERONLY"))
                return Ok($"BackupName|DatabaseName|Otra\n---|---|---\nNULL|{BackupOf}|1");
            return Ok("");
        }

        private static CommandResult Ok(string output) => new(0, output, "");

        public bool Ran(string text) => Runner.Commands.Any(x => x.Contains(text));
    }

    private static BackupFile Existing(TempFolder folder, string name = "Prueba_20261224_173005.bak") =>
        BackupFile.TryRead(new FileInfo(folder.Write(name, "copia")))!;

    [Theory]
    [InlineData("UnovaDEV", BackupKind.Manual)]
    [InlineData("Con_guiones_20250101_000000", BackupKind.BeforeRestore)]
    [InlineData("rara/../ñ [x]'%", BackupKind.BeforeMigration)]
    public void File_name_keeps_database_date_and_kind(string database, BackupKind kind)
    {
        using var folder = new TempFolder();
        var name = BackupFile.BuildName(database, Date, kind);
        Assert.DoesNotContain('/', name);

        var backup = Existing(folder, name);
        Assert.Equal((database, Date, kind, 5L), (backup.Database, backup.CreatedAt, backup.Kind, backup.Size));
    }

    [Fact]
    public async Task List_has_only_finished_backups_of_that_database_newest_first()
    {
        using var folder = new TempFolder();
        foreach (var name in new[] { "Prueba_20260101_100000.bak", "PRUEBA_20260301_100000_antes-de-restaurar.bak", "Prueba_20260201_100000.bak",
                     "Prueba_20260401_100000.bak.parcial", "Prueba2_20260101_100000.bak", "Prueba_20261399_100000.bak", "otra.bak" })
            folder.Write(name, "x");

        Assert.Equal([3, 2, 1], (await BackupFile.ListAsync(folder.Path, "Prueba")).Select(x => x.CreatedAt.Month));
        Assert.Empty(await BackupFile.ListAsync(Path.Combine(folder.Path, "no-existe"), "Prueba"));
    }

    [Theory]
    [InlineData("servidor.empresa.com", "Prueba")]
    [InlineData("10.0.0.5", "Prueba")]
    [InlineData(@"localhost\OTRA", "Prueba")]
    [InlineData("localhost", "master")]
    [InlineData("localhost", "MSDB")]
    [InlineData("localhost", "")]
    public async Task Remote_and_system_databases_are_refused_before_running_anything(string server, string database)
    {
        using var folder = new TempFolder();
        var fake = new FakeServer(folder.Path);
        var backups = fake.Build();
        var connection = Connection(server, database);

        await Assert.ThrowsAsync<TallerException>(() => backups.CreateAsync("mssql", connection));
        await Assert.ThrowsAsync<TallerException>(() => backups.RestoreAsync("mssql", connection, Existing(folder)));
        Assert.Empty(fake.Runner.Commands);
    }

    [Fact]
    public async Task Another_port_is_another_server()
    {
        using var folder = new TempFolder();
        var fake = new FakeServer(folder.Path) { Port = 14330 };
        await Assert.ThrowsAsync<TallerException>(() => fake.Build().CreateAsync("mssql", Connection()));
        Assert.Empty(fake.Sql);
    }

    [Fact]
    public async Task Create_verifies_saves_and_cleans_up_without_showing_the_password()
    {
        using var folder = new TempFolder();
        var target = Path.Combine(folder.Path, "nueva");
        var fake = new FakeServer(target);

        var backup = await fake.Build().CreateAsync("mssql", Connection());

        Assert.Equal([backup], await BackupFile.ListAsync(target, "Prueba"));
        Assert.Single(Directory.GetFiles(target));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(backup.Path));
        Assert.True(fake.Ran("VERIFYONLY"));
        Assert.Contains("rm -f /tmp/taller-", fake.Runner.Commands[^1]);
        Assert.All(fake.Runner.Commands, x => Assert.DoesNotContain(Password, x));
        Assert.All(fake.Sql, x => Assert.Equal(Password, x.Environment["SQLCMDPASSWORD"]));
    }

    [Theory]
    [InlineData("BACKUP DATABASE")]
    [InlineData("VERIFYONLY")]
    [InlineData("cp mssql:")]
    [InlineData(" stat ")]
    public async Task Failed_backup_leaves_nothing_behind(string fail)
    {
        using var folder = new TempFolder();
        var fake = new FakeServer(folder.Path) { Fail = fail };

        await Assert.ThrowsAsync<TallerException>(() => fake.Build().CreateAsync("mssql", Connection()));

        Assert.Empty(Directory.GetFiles(folder.Path));
        Assert.Contains("rm -f", fake.Runner.Commands[^1]);
    }

    [Fact]
    public async Task Restore_verifies_then_saves_the_current_state_then_restores()
    {
        using var folder = new TempFolder();
        var fake = new FakeServer(folder.Path);

        var result = await fake.Build().RestoreAsync("mssql", Connection(), Existing(folder));

        Assert.Equal(BackupKind.BeforeRestore, result.Backup!.Kind);
        var order = fake.Sql.Select(x => Regex.Match(x.ToString(), "VERIFYONLY|HEADERONLY|BACKUP DATABASE|RESTORE DATABASE").Value).Where(x => x != "");
        // Una base a medio restaurar no admite SINGLE_USER: solo se pide si está en línea.
        Assert.Contains("= 'ONLINE' ALTER DATABASE [Prueba] SET SINGLE_USER", fake.Runner.Commands.Single(x => x.Contains("RESTORE DATABASE")));
        Assert.Equal(["VERIFYONLY", "HEADERONLY", "BACKUP DATABASE", "VERIFYONLY", "RESTORE DATABASE"], order);
    }

    [Theory]
    [InlineData("VERIFYONLY")]      // Copia dañada
    [InlineData("BACKUP DATABASE")] // No se puede guardar el estado actual
    public async Task Nothing_is_restored_if_a_previous_step_fails(string fail)
    {
        using var folder = new TempFolder();
        var fake = new FakeServer(folder.Path) { Fail = fail };
        await Assert.ThrowsAsync<TallerException>(() => fake.Build().RestoreAsync("mssql", Connection(), Existing(folder)));
        Assert.False(fake.Ran("RESTORE DATABASE") || fake.Ran("SINGLE_USER"));
    }

    [Fact]
    public async Task Backup_of_another_database_is_refused()
    {
        using var folder = new TempFolder();
        var fake = new FakeServer(folder.Path) { BackupOf = "Otra" };
        var error = await Assert.ThrowsAsync<TallerException>(() => fake.Build().RestoreAsync("mssql", Connection(), Existing(folder)));
        Assert.Contains("«Otra»", error.Problem);
        Assert.False(fake.Ran("RESTORE DATABASE"));
    }

    [Fact]
    public async Task Missing_database_is_restored_without_a_previous_backup()
    {
        using var folder = new TempFolder();
        var fake = new FakeServer(folder.Path) { State = "" };
        // El doble sigue diciendo que no existe al acabar, así que también se comprueba que se mira el resultado.
        var error = await Assert.ThrowsAsync<TallerException>(() => fake.Build().RestoreAsync("mssql", Connection(), Existing(folder)));
        Assert.Contains("estado inesperado", error.Problem);
        Assert.True(fake.Ran("RESTORE DATABASE"));
        Assert.False(fake.Ran("BACKUP DATABASE"));
    }

    [Theory]
    [InlineData("ONLINE MULTI_USER", "sigue como estaba", 1)]
    [InlineData("RESTORING MULTI_USER", "No borres esta copia", 2)] // Lo intenta con la copia previa, y también falla
    public async Task Failed_restore_goes_back_and_always_reopens_the_database(string state, string expected, int restores)
    {
        using var folder = new TempFolder();
        var fake = new FakeServer(folder.Path) { Fail = "RESTORE DATABASE", State = state };

        var error = await Assert.ThrowsAsync<TallerException>(() => fake.Build().RestoreAsync("mssql", Connection(), Existing(folder)));

        Assert.Contains(expected, error.Message);
        Assert.Equal(restores, fake.Runner.Commands.Count(x => x.Contains("RESTORE DATABASE")));
        Assert.Equal(restores, fake.Runner.Commands.Count(x => x.Contains("SET MULTI_USER WITH")));
    }

    [Fact]
    public async Task Names_are_escaped()
    {
        using var folder = new TempFolder();
        var fake = new FakeServer(folder.Path);
        await fake.Build().CreateAsync("mssql", Connection(database: "a]b'c"));
        Assert.True(fake.Ran("BACKUP DATABASE [a]]b'c]"));
        Assert.True(fake.Ran("N'a]b''c'"));
    }
}
