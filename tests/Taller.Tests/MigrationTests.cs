using Taller.Core;
using Taller.Core.Data;
using Taller.Core.Migrations;
using Taller.Core.Processes;
using Taller.Core.Projects;

namespace Taller.Tests;

public class MigrationTests
{
    private const string Info = """
        warn: Microsoft.EntityFrameworkCore.Model.Validation[30000]
        data:    {
        data:      "type": "TiendaDb",
        data:      "providerName": "Microsoft.EntityFrameworkCore.SqlServer",
        data:      "databaseName": "Prueba",
        data:      "dataSource": "localhost,1500"
        data:    }
        """;
    private static readonly EfProjects Projects = new("/s", new ProjectInfo("Datos", "/s/Datos/Datos.csproj"), new ProjectInfo("Web", "/s/Web/Web.csproj"));
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string List(params string[] applied) => "data:    [" + string.Join(",", applied.Select((x, i) =>
        $$"""{"id":"2026010{{i}}000000_M{{i}}","name":"M{{i}}","safeName":"M{{i}}","applied":{{x}}}""")) + "]";

    private static FakeRunner Runner(string list, string? fail = null, string error = "error:   Ha fallado") => new(command =>
    {
        var text = command.ToString();
        if (fail is not null && text.Contains(fail))
            return new CommandResult(1, error, "");
        return new CommandResult(0, text.Contains("dbcontext info") ? Info : text.Contains("migrations list") ? list : "", "");
    });

    private static EfMigrations Build(FakeRunner runner, bool listening = true) => new(runner, (_, _) => Task.FromResult(listening));

    [Fact]
    public async Task Reads_target_and_states()
    {
        var result = await Build(Runner(List("true", "false", "null"))).ReadAsync(Projects, _ => { }, Ct);

        Assert.Equal(("localhost,1500", "Prueba", true), (result.Target.Server, result.Target.Database, result.Target.IsSqlServer));
        Assert.Equal([MigrationState.Applied, MigrationState.Pending, MigrationState.Unknown], result.Migrations.Select(x => x.State));
        Assert.Equal("M1", Assert.Single(result.Pending).Name);
        Assert.True(result.IsUnknown);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Connects_only_if_the_server_answers(bool listening)
    {
        var runner = Runner(List("null"));
        await Build(runner, listening).ReadAsync(Projects, _ => { }, Ct);
        Assert.Equal(!listening, runner.Commands.Single(x => x.Contains("migrations list")).Contains("--no-connect"));
    }

    [Fact]
    public async Task Apply_never_names_a_migration_nor_builds_again()
    {
        var runner = Runner("");
        await Build(runner).ApplyAsync(Projects, _ => { });
        Assert.StartsWith("dotnet ef database update --project", Assert.Single(runner.Commands));
        Assert.Contains("--no-build", runner.Commands[0]);
    }

    [Theory]
    [InlineData("dotnet build", "Web.cs(1,1): error CS1002: ; expected", "no compila")]
    [InlineData("dotnet build", "No .NET SDKs were found.", "SDK de .NET")]
    [InlineData("dbcontext info", "error:   More than one DbContext was found. Specify", "varios DbContext")]
    [InlineData("dbcontext info", "Could not execute because the specified command or file was not found.", "dotnet tool install")]
    [InlineData("migrations list", "error:   Failed executing DbCommand\nerror:   Algo raro.", "EF dice: Algo raro. T")]
    public async Task Explains_failures(string fail, string output, string expected)
    {
        var error = await Assert.ThrowsAsync<TallerException>(() => Build(Runner(List(), fail, output)).ReadAsync(Projects, _ => { }, Ct));
        Assert.Contains(expected, error.Message);
    }

    [Fact]
    public async Task Finds_the_connection_with_the_same_server_and_database()
    {
        using var folder = new TempFolder();
        var project = new ProjectInfo("Web", folder.Write("Web.csproj", "<Project />"));
        folder.Write("appsettings.json", """
            {"ConnectionStrings":{"A":"Server=otro;Database=Prueba;User Id=a","B":"Server=LOCALHOST,1500;Database=prueba;User Id=b","C":"redis:6379"}}
            """);
        var found = await ProjectConfiguration.FindConnectionsAsync(project, new Redactor(), folder.Path, Ct);

        Assert.Equal("b", new EfTarget("X.SqlServer", "localhost,1500", "Prueba").FindIn(found)?.User);
        Assert.Null(new EfTarget("X.SqlServer", "localhost,1500", "Otra").FindIn(found));
    }

    [Fact]
    public async Task Detects_both_projects()
    {
        using var folder = new TempFolder();
        string Project(string name, string sdk, string items) =>
            folder.Write($"{name}/{name}.csproj", $"""<Project Sdk="{sdk}"><ItemGroup>{items}</ItemGroup></Project>""");
        const string design = """<PackageReference Include="Microsoft.EntityFrameworkCore.Design" />""";
        // «Otra» va primero y también tiene Design, pero no llega hasta las migraciones.
        string[] paths =
        [
            Project("Otra", "Microsoft.NET.Sdk.Web", design),
            Project("Web", "Microsoft.NET.Sdk.Web", ""),
            Project("Api", "Microsoft.NET.Sdk.Web", design + """<ProjectReference Include="..\App\App.csproj" />"""),
            Project("App", "Microsoft.NET.Sdk", """<ProjectReference Include="..\Datos\Datos.csproj" />"""),
            Project("Datos", "Microsoft.NET.Sdk", ""),
        ];
        folder.Write("App/obj/ViejoModelSnapshot.cs", "");
        folder.Write("Datos/Migrations/TiendaModelSnapshot.cs", "");
        var projects = await Task.WhenAll(paths.Select(x => ProjectInfo.ReadAsync(x, Ct)));

        var (migrations, startup) = await EfProjects.DetectAsync(projects);
        Assert.Equal(("Datos", "Api"), (migrations?.Name, startup?.Name));
        Assert.Equal((null, null), await EfProjects.DetectAsync(projects[..2]));
    }
}
