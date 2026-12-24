using Taller.Core;
using Taller.Core.Data;
using Taller.Core.Projects;

namespace Taller.Tests;

// Todas las contraseñas de este archivo son inventadas.
public sealed class DataTests : IDisposable
{
    private readonly TempFolder _folder = new();
    private readonly Redactor _redactor = new();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("localhost,1433", true, 1433, null)]
    [InlineData("tcp:127.0.0.1,1500", true, 1500, null)]
    [InlineData("(local)", true, 1433, null)]
    [InlineData(".\\SQLEXPRESS", true, 1433, "SQLEXPRESS")]
    [InlineData("[::1]", true, 1433, null)]
    [InlineData("localhost.example.com", false, 1433, null)]
    [InlineData("192.168.1.20", false, 1433, null)]
    [InlineData("datos.database.windows.net", false, 1433, null)]
    [InlineData("(localdb)\\MSSQLLocalDB", false, 1433, "MSSQLLocalDB")]
    public void Understands_server(string server, bool local, int port, string? instance)
    {
        var info = ConnectionInfo.Parse($"Server={server};Database=X");
        Assert.Equal((local, port, instance), (info.IsLocal, info.Port, info.Instance));
    }

    [Fact]
    public void Understands_alternative_names_and_quoted_password()
    {
        var info = ConnectionInfo.Parse("Data Source=.;Initial Catalog=Tienda;UID=sa;PWD=\"a;b='c\"");

        Assert.Equal(("Tienda", "sa", "a;b='c"), (info.Database, info.User, info.Password));
        Assert.Equal(". / Tienda", info.ToString());
    }

    [Theory]
    [InlineData("esto no vale secreta123")]
    [InlineData("Database=X;Password=secreta123")]
    [InlineData("Server=x,puerto;Password=secreta123")]
    public void Invalid_connection_does_not_leak(string text)
    {
        var error = Assert.Throws<TallerException>(() => ConnectionInfo.Parse(text));
        Assert.DoesNotContain("secreta123", error.ToString());
    }

    [Fact]
    public async Task User_secrets_win_over_development_and_this_over_appsettings()
    {
        _folder.Write("p/appsettings.json", """{ "ConnectionStrings": { "Uno": "Server=a", "Dos": "Server=a", "Tres": "Server=a" } }""");
        _folder.Write("p/appsettings.Development.json", """{ "ConnectionStrings": { "Dos": "Server=b", "Tres": "Server=b" } }""");
        _folder.Write(".microsoft/usersecrets/id1/secrets.json", """
            { "connectionstrings:tres": "Server=c;Password=clave-inventada", "KEY_JWT": "otra-clave-inventada", "Corta_Key": "si" }
            """);
        var project = new ProjectInfo("P", Path.Combine(_folder.Path, "p/P.csproj")) { UserSecretsId = "id1" };

        var found = await ProjectConfiguration.FindConnectionsAsync(project, _redactor, _folder.Path, Ct);

        Assert.Equal(["Uno (appsettings.json)", "Dos (appsettings.Development.json)", "tres (user secrets)"],
            found.OrderBy(x => x.Parse().Server).Select(x => x.ToString()));
        Assert.Equal($"{Redactor.Mask} y {Redactor.Mask}, si", _redactor.Clean("clave-inventada y otra-clave-inventada, si"));
    }

    [Fact]
    public async Task Broken_secrets_do_not_leak()
    {
        _folder.Write(".microsoft/usersecrets/id1/secrets.json", "{ \"ConnectionStrings:A\": \"Password=secreta123\" secreta123 }");
        var project = new ProjectInfo("P", Path.Combine(_folder.Path, "P.csproj")) { UserSecretsId = "id1" };

        var error = await Assert.ThrowsAsync<TallerException>(
            () => ProjectConfiguration.FindConnectionsAsync(project, _redactor, _folder.Path, Ct));
        Assert.DoesNotContain("secreta123", error.ToString());
    }

    [Theory]
    [InlineData("Server=x;Password=hola;Database=y", "Server=x;Password=••••;Database=y")]
    [InlineData("pwd = \"a;b\"\"c\";Z=1", "pwd = ••••;Z=1")]
    [InlineData("Password='a;b';Z=1", "Password=••••;Z=1")]
    [InlineData("Password=con espacios;Z=1", "Password=••••;Z=1")]
    [InlineData("Login failed for user 'sa'.", "Login failed for user 'sa'.")]
    public void Hides_passwords_it_does_not_know(string text, string expected) =>
        Assert.Equal(expected, _redactor.Clean(text));

    [Fact]
    public void Hides_registered_secrets_also_inside_json()
    {
        _redactor.Register("abc");
        _redactor.Register("abc\"def+ñ");
        _redactor.Register("  ");

        Assert.Equal("1•••• 2••••", _redactor.Clean("1abc\"def+ñ 2abc"));
        Assert.DoesNotContain("def", _redactor.Clean(System.Text.Json.JsonSerializer.Serialize("abc\"def+ñ")));
    }

    [Fact]
    public void Escapes_names_and_literals()
    {
        Assert.Equal("[a]]; DROP DATABASE x --]", SqlText.Name("a]; DROP DATABASE x --"));
        Assert.Equal("N'/x/o''hara.bak'", SqlText.Literal("/x/o'hara.bak"));
        Assert.Throws<TallerException>(() => SqlText.Name("a\nGO\n"));
    }

    [Theory]
    [InlineData("master", true)]
    [InlineData(" MSDB ", true)]
    [InlineData("", true)]
    [InlineData("TallerPruebas", false)]
    public void Recognises_system_databases(string name, bool expected) =>
        Assert.Equal(expected, SqlText.IsSystemDatabase(name));

    public void Dispose() => _folder.Dispose();
}
