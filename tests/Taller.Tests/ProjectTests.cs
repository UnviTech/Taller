using Taller.Core;
using Taller.Core.Projects;

namespace Taller.Tests;

public sealed class ProjectTests : IDisposable
{
    private readonly TempFolder _folder = new();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const string Web = """<Project Sdk="Microsoft.NET.Sdk.Web"><PropertyGroup><UserSecretsId>abc</UserSecretsId></PropertyGroup></Project>""";
    private const string Library = """<Project Sdk="Microsoft.NET.Sdk" />""";
    private const string Exe = """<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType></PropertyGroup></Project>""";
    private const string Test = """<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType></PropertyGroup><ItemGroup><PackageReference Include="xunit.v3" Version="1" /></ItemGroup></Project>""";

    [Fact]
    public async Task Reads_slnx_and_detects_what_can_run()
    {
        _folder.Write("Api/Api.csproj", Web);
        _folder.Write("Datos/Datos.csproj", Library);
        _folder.Write("Consola/Consola.csproj", Exe);
        _folder.Write("Tests/Tests.csproj", Test);
        var path = _folder.Write("S.slnx", """
            <Solution>
              <Folder Name="/src/"><Project Path="Api/Api.csproj" /></Folder>
              <Project Path="Datos\Datos.csproj" /><Project Path="Consola/Consola.csproj" />
              <Project Path="Tests/Tests.csproj" /><Project Path="Falta/Falta.csproj" />
            </Solution>
            """);

        var solution = await SolutionInfo.ReadAsync(path, Ct);

        Assert.Equal(["Api", "Datos", "Consola", "Tests"], solution.Projects.Select(x => x.Name));
        Assert.Equal(["Api", "Consola"], solution.Projects.Where(x => x.IsRunnable).Select(x => x.Name));
        Assert.Equal("abc", solution.Projects[0].UserSecretsId);
        Assert.Contains("Falta.csproj", Assert.Single(solution.Warnings));
    }

    [Fact]
    public async Task Reads_sln_with_windows_paths_and_ignores_folders()
    {
        _folder.Write("Api/Api.csproj", Web);
        var path = _folder.Write("S.sln", "Microsoft Visual Studio Solution File\r\n"
            + "Project(\"{2150E333}\") = \"src\", \"src\", \"{1}\"\r\nEndProject\r\n"
            + "Project(\"{FAE04EC0}\") = \"Api\", \"Api\\Api.csproj\", \"{2}\"\r\nEndProject\r\n");

        Assert.Equal("Api", Assert.Single((await SolutionInfo.ReadAsync(path, Ct)).Projects).Name);
    }

    [Fact]
    public async Task Broken_solution_explains_the_problem()
    {
        var path = _folder.Write("S.slnx", "<Solution>");
        Assert.Contains("S.slnx", (await Assert.ThrowsAsync<TallerException>(() => SolutionInfo.ReadAsync(path, Ct))).Problem);
    }

    [Fact]
    public async Task Prefers_https_profile_even_if_it_is_not_the_first()
    {
        _folder.Write("Properties/launchSettings.json", """
            {
              // Con comentario y coma final, como permite .NET
              "profiles": {
                "IIS": { "commandName": "IISExpress", "applicationUrl": "https://localhost:1" },
                "http": { "commandName": "Project", "applicationUrl": "http://localhost:6600" },
                "https": { "commandName": "Project", "applicationUrl": "http://0.0.0.0:5208;https://localhost:6600" },
              }
            }
            """);

        var profile = await LaunchProfile.ReadAsync(_folder.Path, Ct);

        Assert.Equal("https", profile!.Name);
        Assert.Equal("https://localhost:6600/", profile.BrowserUrl!.ToString());
        Assert.Equal("http://localhost:5208/", profile.Urls[0].ToString());
    }

    [Fact]
    public async Task Project_without_launch_settings_has_no_profile()
    {
        Assert.Null(await LaunchProfile.ReadAsync(_folder.Path, Ct));
    }

    [Fact]
    public async Task Finds_solutions_skipping_build_folders()
    {
        _folder.Write("A/A.slnx", "");
        _folder.Write("B/C/C.sln", "");
        _folder.Write("A/bin/No.sln", "");
        _folder.Write(".oculta/No.sln", "");

        var found = await SolutionInfo.FindAsync(_folder.Path, ct: Ct);

        Assert.Equal(["A.slnx", "C.sln"], found.Select(x => Path.GetFileName(x)));
        Assert.Empty(await SolutionInfo.FindAsync("/no/existe", ct: Ct));
    }

    public void Dispose() => _folder.Dispose();
}
