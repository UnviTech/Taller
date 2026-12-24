using Taller.Core.Data;
using Taller.Core.Processes;
using Taller.Core.Sql;

namespace Taller.Core.Backups;

/// <param name="Backup">La copia automática del estado anterior, o null si la base no existía.</param>
public sealed record RestoreResult(BackupFile? Backup);

/// <summary>
/// Crea y restaura copias de una base del contenedor. No se puede cancelar a medias a propósito:
/// dejar una restauración sin terminar es peor que esperar.
/// </summary>
public sealed class DatabaseBackups(ICommandRunner runner, SqlServerContainer server, string? folder = null)
{
    private readonly SqlCmd _sql = new(runner);

    public string Folder { get; } = folder ?? BackupFile.DefaultFolder;

    /// <summary>Motivo por el que no se permite trabajar con esta base, o null si se puede.</summary>
    public static string? WhyNotAllowed(ConnectionInfo connection)
    {
        if (!connection.IsLocal)
            return $"«{connection.Server}» no es este equipo. Las copias solo se hacen con bases locales.";
        if (connection.Instance is not null)
            return "La conexión usa una instancia con nombre, y el contenedor no tiene ninguna.";
        if (SqlText.IsSystemDatabase(connection.Database))
            return connection.Database.Length == 0
                ? "La cadena de conexión no indica ninguna base de datos."
                : $"«{connection.Database}» es una base del sistema y Taller no la toca.";
        return null;
    }

    public async Task<BackupFile> CreateAsync(
        string container, ConnectionInfo connection, BackupKind kind = BackupKind.Manual, IProgress<string>? progress = null)
    {
        return await CreateIfExistsAsync(container, connection, kind, progress).ConfigureAwait(false)
            ?? throw new TallerException($"La base «{connection.Database}» no existe en SQL Server.", "Créala primero, por ejemplo aplicando las migraciones.");
    }

    /// <summary>Como CreateAsync, pero devuelve null si la base no existe todavía.</summary>
    public async Task<BackupFile?> CreateIfExistsAsync(
        string container, ConnectionInfo connection, BackupKind kind, IProgress<string>? progress = null)
    {
        await CheckAsync(container, connection).ConfigureAwait(false);
        if (await GetStateAsync(container, connection).ConfigureAwait(false) is null)
            return null;

        var temporary = NewTemporary();
        try
        {
            return await BackupAsync(container, connection, kind, temporary, progress).ConfigureAwait(false);
        }
        finally
        {
            await DeleteTemporaryAsync(container, temporary).ConfigureAwait(false);
        }
    }

    public async Task<RestoreResult> RestoreAsync(string container, ConnectionInfo connection, BackupFile backup, IProgress<string>? progress = null)
    {
        await CheckAsync(container, connection).ConfigureAwait(false);
        if (!File.Exists(backup.Path))
            throw new TallerException("El archivo de la copia ya no está.", $"Míralo en {Folder}.");

        var source = NewTemporary();
        var previous = NewTemporary();
        try
        {
            progress?.Report("Comprobando la copia…");
            await DockerAsync("No se ha podido llevar la copia al contenedor.", "cp", backup.Path, $"{container}:{source}").ConfigureAwait(false);
            // docker cp no deja el archivo a nombre de SQL Server, y no podría leerlo.
            await DockerAsync("No se han podido dar permisos a la copia.", "exec", "-u", "0", container, "chown", "mssql", source).ConfigureAwait(false);
            await DockerAsync("No se han podido dar permisos a la copia.", "exec", "-u", "0", container, "chmod", "600", source).ConfigureAwait(false);
            await VerifyAsync(container, connection, source, "La copia está dañada o incompleta y no se ha restaurado: la base sigue como estaba.").ConfigureAwait(false);
            await CheckDatabaseNameAsync(container, connection, source).ConfigureAwait(false);

            // Solo hay estado anterior que guardar si la base existe.
            BackupFile? saved = null;
            if (await GetStateAsync(container, connection).ConfigureAwait(false) is not null)
            {
                try
                {
                    saved = await BackupAsync(container, connection, BackupKind.BeforeRestore, previous, progress).ConfigureAwait(false);
                }
                catch (TallerException ex)
                {
                    throw new TallerException($"No se ha restaurado nada, porque ha fallado la copia automática del estado actual. {ex.Problem}", ex.Advice, ex);
                }
            }

            progress?.Report("Restaurando…");
            try
            {
                await RestoreFileAsync(container, connection, source).ConfigureAwait(false);
            }
            catch (TallerException ex) when (saved is not null)
            {
                await GoBackAsync(container, connection, previous, saved, ex, progress).ConfigureAwait(false);
            }
            return new RestoreResult(saved);
        }
        finally
        {
            await DeleteTemporaryAsync(container, source, previous).ConfigureAwait(false);
        }
    }

    /// <summary>La base existe y está en línea, no existe (null) o está en otro estado, como RESTORING.</summary>
    public async Task<string?> GetStateAsync(string container, ConnectionInfo connection)
    {
        var state = await _sql.RunAsync(container, connection,
            $"SELECT state_desc + ' ' + user_access_desc FROM sys.databases WHERE name = {SqlText.Literal(connection.Database)}",
            "No se ha podido consultar la base.").ConfigureAwait(false);
        return state.Length == 0 ? null : state;
    }

    private async Task CheckAsync(string container, ConnectionInfo connection)
    {
        if (WhyNotAllowed(connection) is { } reason)
            throw new TallerException(reason, "Elige otra conexión.");

        var status = await server.GetStatusAsync(container).ConfigureAwait(false);
        if (status.State != ContainerState.Ready)
            throw new TallerException("SQL Server no está listo.", "Arráncalo en la pestaña SQL Server y espera a que ponga «Listo».");
        // Las órdenes se ejecutan dentro del contenedor. Si la conexión va a otro puerto es otro servidor,
        // y se copiaría o machacaría una base distinta con el mismo nombre.
        if (!status.Address!.EndsWith($":{connection.Port}"))
            throw new TallerException($"La conexión usa el puerto {connection.Port}, y el contenedor «{container}» está en {status.Address}.",
                "Revisa la cadena de conexión o el nombre del contenedor.");
    }

    private async Task<BackupFile> BackupAsync(
        string container, ConnectionInfo connection, BackupKind kind, string temporary, IProgress<string>? progress)
    {
        progress?.Report(kind == BackupKind.Manual ? "Creando la copia…" : "Guardando antes una copia del estado actual…");
        // COPY_ONLY: no altera otras copias programadas. CHECKSUM: permite detectar daños después.
        await _sql.RunAsync(container, connection,
            $"BACKUP DATABASE {SqlText.Name(connection.Database)} TO DISK = {SqlText.Literal(temporary)} WITH COPY_ONLY, INIT, FORMAT, CHECKSUM",
            "No se ha podido crear la copia.").ConfigureAwait(false);

        progress?.Report("Comprobando la copia…");
        await VerifyAsync(container, connection, temporary, "La copia recién creada no ha pasado la comprobación y se ha descartado.").ConfigureAwait(false);

        progress?.Report("Guardando el archivo…");
        var target = Path.Combine(Folder, BackupFile.BuildName(connection.Database, DateTime.Now, kind));
        var partial = target + ".parcial"; // Hasta que está completo no aparece en la lista.
        try
        {
            // Los datos son tuyos: solo tu usuario puede entrar en la carpeta.
            Directory.CreateDirectory(Folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            await DockerAsync("No se ha podido sacar la copia del contenedor.", "cp", $"{container}:{temporary}", partial).ConfigureAwait(false);
            var size = await DockerAsync("No se ha podido comprobar el tamaño de la copia.", "exec", container, "stat", "-c", "%s", temporary).ConfigureAwait(false);
            if (new FileInfo(partial).Length != long.Parse(size))
                throw new TallerException("La copia no se ha guardado entera.", "Comprueba que queda espacio en el disco.");
            File.SetUnixFileMode(partial, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            File.Move(partial, target);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new TallerException($"No se ha podido guardar la copia en {Folder}: {ex.Message}", "Comprueba los permisos y el espacio en el disco.", ex);
        }
        finally
        {
            // Si no existe la carpeta, File.Delete daría otro error que taparía el primero.
            if (File.Exists(partial))
                File.Delete(partial);
        }
        return BackupFile.TryRead(new FileInfo(target))!;
    }

    private Task VerifyAsync(string container, ConnectionInfo connection, string path, string problem) =>
        _sql.RunAsync(container, connection, $"RESTORE VERIFYONLY FROM DISK = {SqlText.Literal(path)} WITH CHECKSUM", problem);

    /// <summary>Evita restaurar sobre una base la copia de otra, por ejemplo si se ha cambiado el nombre del archivo.</summary>
    private async Task CheckDatabaseNameAsync(string container, ConnectionInfo connection, string path)
    {
        var output = await _sql.RunAsync(container, connection, $"RESTORE HEADERONLY FROM DISK = {SqlText.Literal(path)}",
            "No se ha podido leer la copia.", headers: true).ConfigureAwait(false);
        // Tres líneas: nombres de las columnas, guiones y valores.
        var lines = output.Split('\n');
        var column = Array.IndexOf(lines[0].Split('|'), "DatabaseName");
        var name = column >= 0 && lines.Length > 2 ? lines[2].Split('|').ElementAtOrDefault(column) : null;
        if (!connection.Database.Equals(name, StringComparison.OrdinalIgnoreCase))
            throw new TallerException($"Esta copia es de la base «{name}», no de «{connection.Database}», y no se ha restaurado.", "Elige otra copia.");
    }

    private async Task RestoreFileAsync(string container, ConnectionInfo connection, string path)
    {
        var name = SqlText.Name(connection.Database);
        // Si una restauración se rompe a medias la base queda en RESTORING, y ahí no admite ALTER DATABASE.
        // Sin esta condición fallaría justo la vuelta al estado anterior. Tampoco se cumple si no existe.
        var ifOnline = $"IF DATABASEPROPERTYEX({SqlText.Literal(connection.Database)}, 'Status') = 'ONLINE'";
        try
        {
            // Todo en la misma conexión: en SINGLE_USER solo cabe una, y otra podría ocupar su sitio.
            await _sql.RunAsync(container, connection,
                $"{ifOnline} ALTER DATABASE {name} SET SINGLE_USER WITH ROLLBACK IMMEDIATE; "
                + $"RESTORE DATABASE {name} FROM DISK = {SqlText.Literal(path)} WITH REPLACE, CHECKSUM; "
                + $"{ifOnline} ALTER DATABASE {name} SET MULTI_USER;",
                "No se ha podido restaurar la copia.").ConfigureAwait(false);
        }
        catch (TallerException)
        {
            await SetMultiUserAsync(container, connection).ConfigureAwait(false);
            throw;
        }

        if (await GetStateAsync(container, connection).ConfigureAwait(false) is var state && state != "ONLINE MULTI_USER")
            throw new TallerException($"La base ha quedado en un estado inesperado ({state ?? "no existe"}).", "Mira el log de SQL Server.");
    }

    // Si la restauración ha fallado a medias la base puede no admitir el cambio: entonces lo arregla GoBackAsync.
    private async Task SetMultiUserAsync(string container, ConnectionInfo connection)
    {
        try
        {
            await _sql.RunAsync(container, connection,
                $"ALTER DATABASE {SqlText.Name(connection.Database)} SET MULTI_USER WITH ROLLBACK IMMEDIATE", "").ConfigureAwait(false);
        }
        catch (TallerException)
        {
        }
    }

    /// <summary>La restauración ha fallado: deja la base como estaba, con la copia automática.</summary>
    private async Task GoBackAsync(
        string container, ConnectionInfo connection, string previous, BackupFile saved, TallerException failure, IProgress<string>? progress)
    {
        var untouched = false;
        try
        {
            // Si ni siquiera ha llegado a tocarla no hay nada que deshacer.
            untouched = await GetStateAsync(container, connection).ConfigureAwait(false) == "ONLINE MULTI_USER";
            if (!untouched)
            {
                progress?.Report("Ha fallado: volviendo al estado anterior…");
                await RestoreFileAsync(container, connection, previous).ConfigureAwait(false);
            }
        }
        catch (TallerException ex)
        {
            throw new TallerException($"{failure.Problem} Tampoco se ha podido volver al estado anterior. {ex.Problem}",
                $"No borres esta copia, que tiene tus datos: {saved.Path}", failure);
        }
        if (untouched)
            throw new TallerException($"{failure.Problem} La base sigue como estaba.", failure.Advice, failure);
        throw new TallerException($"{failure.Problem} Se ha recuperado el estado anterior y no has perdido nada.", failure.Advice, failure);
    }

    // En /tmp del contenedor, para no dejar nada en el volumen de datos.
    private static string NewTemporary() => $"/tmp/taller-{Guid.NewGuid():N}.bak";

    private async Task DeleteTemporaryAsync(string container, params string[] paths) =>
        // Si falla no importa: no hay que tapar con eso el resultado de la operación.
        await runner.RunAsync(new Command("docker", ["exec", "-u", "0", container, "rm", "-f", .. paths])).ConfigureAwait(false);

    private async Task<string> DockerAsync(string problem, params string[] arguments)
    {
        var result = await runner.RunAsync(new Command("docker", arguments)).ConfigureAwait(false);
        return result.Success
            ? result.Output.Trim()
            : throw new TallerException($"{problem} Docker dice: {result.Error.Trim().TrimEnd('.')}.", "Comprueba que queda espacio en el disco y vuelve a intentarlo.");
    }
}
