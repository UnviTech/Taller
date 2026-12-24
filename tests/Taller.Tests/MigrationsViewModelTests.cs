using Taller.App.ViewModels;
using Taller.Core;
using Taller.Core.Backups;
using Taller.Core.Data;
using Taller.Core.Migrations;
using Taller.Core.Processes;
using Taller.Core.Projects;
using Taller.Core.Sql;

namespace Taller.Tests;

public sealed class MigrationsViewModelTests : IDisposable
{
    private readonly TempFolder _folder = new();
    private readonly Settings _settings = new();
    private readonly FakeRunner _runner;
    private readonly SqlServerViewModel _sqlServer;
    private readonly MigrationsViewModel _viewModel;
    private string _server = "localhost";
    private string _applied = "false";
    private string? _fail;
    private int _questions;
    private string _question = "";

    public MigrationsViewModelTests()
    {
        _runner = new FakeRunner(Answer);
        var container = new SqlServerContainer(_runner, (_, _) => Task.FromResult(true));
        _sqlServer = new SqlServerViewModel(container, _settings, () => Task.CompletedTask);
        _viewModel = new MigrationsViewModel(new EfMigrations(_runner, (_, _) => Task.FromResult(true)),
            new DatabaseBackups(_runner, container, Path.Combine(_folder.Path, "copias")), _sqlServer, new Redactor(), _settings, () => Task.CompletedTask)
        {
            Confirm = text => { (_question, _questions) = (text, _questions + 1); return Task.FromResult(true); },
        };
    }

    public void Dispose() => _folder.Dispose();

    private CommandResult Answer(Command command)
    {
        var text = command.ToString();
        if (_fail is not null && text.Contains(_fail))
            return new CommandResult(1, "error:   Fallo inventado", "");
        if (text.Contains("database update"))
            _applied = "true";
        if (command.Arguments[0] == "cp")
            File.WriteAllText(command.Arguments[2], "copia");
        return new CommandResult(0, text switch
        {
            _ when text.Contains("dbcontext info") => $$"""data:    {"providerName":"X.SqlServer","databaseName":"Prueba","dataSource":"{{_server}}"}""",
            _ when text.Contains("migrations list") => $$"""data:    [{"id":"1_Uno","name":"Uno","applied":true},{"id":"2_Dos","name":"Dos","applied":{{_applied}}}]""",
            _ when text.Contains("docker inspect") => """{"state":"running","ports":{"1433/tcp":[{"HostIp":"","HostPort":"1433"}]}}""",
            _ when text.Contains("sys.databases") => "ONLINE MULTI_USER",
            _ when text.Contains(" stat ") => "5",
            _ => "",
        }, "");
    }

    private bool Ran(string text) => _runner.Commands.Any(x => x.Contains(text));

    private async Task<SolutionInfo> OpenAsync(string secretServer = "localhost")
    {
        _folder.Write("Datos/Datos.csproj", """<Project Sdk="Microsoft.NET.Sdk" />""");
        _folder.Write("Datos/Migrations/XModelSnapshot.cs", "");
        _folder.Write("Web/Web.csproj", """<Project Sdk="Microsoft.NET.Sdk.Web" />""");
        _folder.Write("Web/appsettings.json", $$$"""{"ConnectionStrings":{"A":"Server={{{secretServer}}};Database=Prueba;User Id=sa;Password=Secreta-1"}}""");
        var solution = await SolutionInfo.ReadAsync(_folder.Write("S.slnx",
            """<Solution><Project Path="Web/Web.csproj" /><Project Path="Datos/Datos.csproj" /></Solution>"""));
        await _viewModel.SetSolutionAsync(solution);
        return solution;
    }

    [Fact]
    public async Task Reads_asks_backs_up_applies_and_reads_again()
    {
        await OpenAsync();
        Assert.Equal(("Datos", "Web"), (_viewModel.Migrations?.Name, _viewModel.Startup?.Name));
        Assert.False(_viewModel.ApplyCommand.CanExecute(null));

        await _viewModel.ReadCommand.ExecuteAsync(null);
        Assert.Equal(["Pendiente", "Aplicada"], _viewModel.Rows.Select(x => x.StateText));

        await _viewModel.ApplyCommand.ExecuteAsync(null);
        Assert.Null(_viewModel.Error);
        Assert.Contains("«Prueba» del servidor localhost", _question);
        Assert.Contains("· Dos", _question);
        Assert.DoesNotContain("· Uno", _question);
        var commands = _runner.Commands;
        Assert.True(commands.FindIndex(x => x.Contains("BACKUP DATABASE")) < commands.FindIndex(x => x.Contains("database update")));
        Assert.Contains("El estado anterior está en la copia", _viewModel.Done);
        Assert.All(_viewModel.Rows, x => Assert.True(x.IsApplied));
        Assert.False(_viewModel.ApplyCommand.CanExecute(null) || _viewModel.IsApplying || _sqlServer.InUse);
    }

    [Fact]
    public async Task Nothing_is_applied_if_refused_or_the_backup_fails()
    {
        await OpenAsync();
        await _viewModel.ReadCommand.ExecuteAsync(null);
        var confirm = _viewModel.Confirm;
        _viewModel.Confirm = _ => Task.FromResult(false);
        await _viewModel.ApplyCommand.ExecuteAsync(null);
        Assert.False(Ran("BACKUP DATABASE"));

        _viewModel.Confirm = confirm;
        _fail = "BACKUP DATABASE";
        await _viewModel.ApplyCommand.ExecuteAsync(null);
        Assert.Contains("ha fallado la copia previa", _viewModel.Error);
        Assert.False(Ran("database update"));
        Assert.False(_sqlServer.InUse);
    }

    [Fact]
    public async Task Without_the_connection_string_a_local_database_is_not_touched()
    {
        await OpenAsync(secretServer: "otro");
        await _viewModel.ReadCommand.ExecuteAsync(null);
        await _viewModel.ApplyCommand.ExecuteAsync(null);
        Assert.Contains("no se encuentra la cadena", _viewModel.Error);
        Assert.False(Ran("database update"));
    }

    [Fact]
    public async Task Remote_database_warns_that_there_is_no_backup()
    {
        _server = "sql.ejemplo.com";
        await OpenAsync();
        await _viewModel.ReadCommand.ExecuteAsync(null);
        await _viewModel.ApplyCommand.ExecuteAsync(null);
        Assert.Contains("NO puede hacer antes una copia", _question);
        Assert.True(Ran("database update"));
        Assert.False(Ran("docker"));
    }

    [Fact]
    public async Task Failed_migration_says_where_the_backup_is()
    {
        await OpenAsync();
        await _viewModel.ReadCommand.ExecuteAsync(null);
        _fail = "database update";
        await _viewModel.ApplyCommand.ExecuteAsync(null);
        Assert.Contains("Fallo inventado", _viewModel.Error);
        Assert.Contains("en la pestaña Copias", _viewModel.Error);
    }

    [Fact]
    public async Task Unknown_state_cannot_be_applied()
    {
        _applied = "null";
        await OpenAsync();
        await _viewModel.ReadCommand.ExecuteAsync(null);
        Assert.Equal("Desconocida", _viewModel.Rows[0].StateText);
        Assert.False(_viewModel.ApplyCommand.CanExecute(null));
    }

    [Fact]
    public async Task Chosen_projects_are_remembered_and_invalidate_the_list()
    {
        var solution = await OpenAsync();
        Assert.Empty(_settings.Migrations);
        await _viewModel.ReadCommand.ExecuteAsync(null);

        _viewModel.Startup = _viewModel.Projects.Single(x => x.Name == "Datos");
        Assert.Empty(_viewModel.Rows);
        Assert.Null(_viewModel.List);

        await _viewModel.SetSolutionAsync(null);
        await _viewModel.SetSolutionAsync(solution);
        Assert.Equal("Datos", _viewModel.Startup?.Name);
    }
}
