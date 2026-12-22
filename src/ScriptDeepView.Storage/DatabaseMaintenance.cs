using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace ScriptDeepView.Storage;

/// <summary>Copie contrôlée d'une base à charger, supprimée si elle n'est pas utilisée.</summary>
public sealed class StagedDatabase : IDisposable
{
    internal StagedDatabase(string path, DatabaseSummary summary)
    {
        Path = path;
        Summary = summary;
    }

    internal string Path { get; }

    public DatabaseSummary Summary { get; }

    public void Dispose() => DatabaseMaintenance.DeleteDatabase(Path);
}

/// <summary>Sauvegarde, chargement et déplacement du fichier de base. En cas d'échec, la base en service reste inchangée.</summary>
public static partial class DatabaseMaintenance
{
    /// <summary>Sauvegardes automatiques gardées, pour chaque motif.</summary>
    public const int AutomaticBackupsKept = 5;

    /// <summary>Dossier des sauvegardes automatiques, à côté de la base.</summary>
    public static string AutomaticBackupDirectory(string databasePath) =>
        Path.Combine(Path.GetDirectoryName(Path.GetFullPath(databasePath))!, "backups");

    /// <summary>
    /// Sauvegarde la base dans un fichier unique, chiffré si un mot de passe est donné. La copie en clair intermédiaire reste à côté
    /// de la base, jamais dans le dossier de destination (peut-être synchronisé).
    /// </summary>
    public static async Task BackupAsync(string databasePath, string destination, string? password = null, CancellationToken ct = default)
    {
        var source = Path.GetFullPath(databasePath);
        var target = Path.GetFullPath(destination);
        if (SamePath(source, target))
        {
            throw new DatabaseException(DatabaseProblem.SameLocation);
        }

        if (!File.Exists(source))
        {
            throw new DatabaseException(DatabaseProblem.NotFound, source);
        }

        var temp = TempPath(source);
        var partial = target + ".part";
        try
        {
            await SnapshotAsync(source, temp, ct).ConfigureAwait(false);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            if (password is null)
            {
                File.Copy(temp, partial, overwrite: true);
            }
            else
            {
                DatabaseEncryption.Encrypt(temp, partial, password);
            }

            File.Move(partial, target, overwrite: true);
        }
        finally
        {
            DeleteDatabase(temp);
            File.Delete(partial);
        }
    }

    /// <summary>Copie, déchiffre et contrôle une base sans toucher à celle en service.</summary>
    public static async Task<StagedDatabase> PrepareLoadAsync(string source, string databasePath, string? password = null, CancellationToken ct = default)
    {
        source = Path.GetFullPath(source);
        var current = Path.GetFullPath(databasePath);
        if (SamePath(source, current))
        {
            throw new DatabaseException(DatabaseProblem.SameLocation);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(current)!);
        var temp = TempPath(current);
        try
        {
            if (File.Exists(source) && DatabaseEncryption.IsEncrypted(source))
            {
                if (new FileInfo(source).Length > DatabaseInspector.MaxBytes)
                {
                    throw new DatabaseException(DatabaseProblem.TooLarge);
                }

                DatabaseEncryption.Decrypt(source, temp, password ?? string.Empty);
            }
            else
            {
                CopyForInspection(source, temp);
            }

            var summary = await DatabaseInspector.InspectAsync(temp, ct).ConfigureAwait(false);
            return new StagedDatabase(temp, summary);
        }
        catch
        {
            DeleteDatabase(temp);
            throw;
        }
    }

    /// <summary>
    /// Contrôle une base qui restera à sa place. Les tests se font sur une copie dans le dossier temporaire de l'utilisateur :
    /// le dossier de la base en service peut être absent (disque débranché).
    /// </summary>
    public static async Task<DatabaseSummary> InspectInPlaceAsync(string candidate, CancellationToken ct = default)
    {
        var directory = Directory.CreateTempSubdirectory("sdv-");
        try
        {
            var temp = Path.Combine(directory.FullName, "copy.db");
            CopyForInspection(Path.GetFullPath(candidate), temp);
            return await DatabaseInspector.InspectAsync(temp, ct).ConfigureAwait(false);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    /// <summary>Remplace la base en service par la copie contrôlée. Renvoie la sauvegarde de l'ancienne, ou <c>null</c> s'il n'y en avait pas.</summary>
    public static async Task<string?> ApplyLoadAsync(StagedDatabase staged, string databasePath, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(staged);
        var current = Path.GetFullPath(databasePath);

        // Mise à niveau de la copie avant l'échange : si elle échoue, rien n'a changé.
        var store = await ScanStore.OpenAsync(staged.Path, automaticBackup: false, ct).ConfigureAwait(false);
        await store.DisposeAsync().ConfigureAwait(false);
        await DetachAsync(staged.Path, ct).ConfigureAwait(false);

        string? backup = null;
        if (File.Exists(current))
        {
            backup = await AutomaticBackupAsync(current, "load", ct).ConfigureAwait(false);
            try
            {
                await DetachAsync(current, ct).ConfigureAwait(false);
            }
            catch (SqliteException)
            {
                // Base en service illisible, déjà copiée telle quelle : son journal ne doit pas s'appliquer à la nouvelle.
                File.Delete(current + "-wal");
                File.Delete(current + "-shm");
            }
        }

        File.Move(staged.Path, current, overwrite: true);
        return backup;
    }

    /// <summary>
    /// Déplace la base : copie, vérification, bascule (<paramref name="activate"/> enregistre le nouvel emplacement), puis suppression de l'ancienne.
    /// Renvoie faux si l'ancienne n'a pas pu être supprimée.
    /// </summary>
    public static async Task<bool> MoveAsync(string databasePath, string destination, Action activate, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(activate);
        var source = Path.GetFullPath(databasePath);
        var target = Path.GetFullPath(destination);
        if (SamePath(source, target))
        {
            throw new DatabaseException(DatabaseProblem.SameLocation);
        }

        if (File.Exists(target))
        {
            throw new DatabaseException(DatabaseProblem.AlreadyExists, target);
        }

        if (!File.Exists(source))
        {
            throw new DatabaseException(DatabaseProblem.NotFound, source);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var partial = TempPath(target);
        var moved = false;
        try
        {
            // Échoue si un autre programme (sdv…) utilise la base.
            await DetachAsync(source, ct).ConfigureAwait(false);
            await SnapshotAsync(source, partial, ct).ConfigureAwait(false);
            await DatabaseInspector.CheckIntegrityAsync(partial, ct).ConfigureAwait(false);
            File.Move(partial, target);
            moved = true;
            activate();
        }
        catch
        {
            if (moved)
            {
                File.Delete(target);
            }

            throw;
        }
        finally
        {
            DeleteDatabase(partial);
        }

        try
        {
            DeleteDatabase(source);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Sauvegarde automatique horodatée ; ne garde que les plus récentes du même motif.</summary>
    internal static async Task<string> AutomaticBackupAsync(string databasePath, string reason, CancellationToken ct)
    {
        var directory = AutomaticBackupDirectory(databasePath);
        Directory.CreateDirectory(directory);
        var name = Path.GetFileNameWithoutExtension(databasePath);
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
        var target = Path.Combine(directory, $"{name}-{stamp}-{reason}.db");
        try
        {
            await BackupAsync(databasePath, target, ct: ct).ConfigureAwait(false);
        }
        catch (SqliteException)
        {
            // Base abîmée : copie brute, pour ne rien perdre avant de la remplacer.
            File.Copy(databasePath, target, overwrite: true);
            if (File.Exists(databasePath + "-wal"))
            {
                File.Copy(databasePath + "-wal", target + "-wal", overwrite: true);
            }
        }

        var old = Directory.EnumerateFiles(directory, $"{name}-*-{reason}.db")
            .Where(f => AutomaticName().IsMatch(Path.GetFileName(f)[name.Length..]))
            .OrderDescending(StringComparer.Ordinal)
            .Skip(AutomaticBackupsKept)
            .ToList();
        foreach (var file in old)
        {
            try
            {
                DeleteDatabase(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Fichier ouvert ailleurs : supprimé une prochaine fois.
            }
        }

        return target;
    }

    /// <summary>Dossier réseau, ou synchronisé par un service en ligne : une base active peut s'y abîmer.</summary>
    public static bool IsRiskyFolder(string folder)
    {
        var full = Path.GetFullPath(folder);
        if (full.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return true;
        }

        if (full.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(s => SyncedFolder().IsMatch(s)))
        {
            return true;
        }

        try
        {
            // Sous Unix, le point de montage le plus long qui contient le dossier.
            var drive = DriveInfo.GetDrives()
                .Where(d => full.StartsWith(d.Name, OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase))
                .MaxBy(d => d.Name.Length);
            return drive?.DriveType == DriveType.Network;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public static bool SamePath(string a, string b) =>
        string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);

    internal static void DeleteDatabase(string path)
    {
        File.Delete(path);
        File.Delete(path + "-wal");
        File.Delete(path + "-shm");
        File.Delete(path + "-journal");
    }

    /// <summary>Copie cohérente de la base, même ouverte ailleurs, en un seul fichier.</summary>
    private static async Task SnapshotAsync(string source, string destination, CancellationToken ct)
    {
        try
        {
            var from = new SqliteConnection(DatabaseInspector.ConnectionString(source));
            await using (from.ConfigureAwait(false))
            {
                await from.OpenAsync(ct).ConfigureAwait(false);
                var to = new SqliteConnection(DatabaseInspector.ConnectionString(destination, SqliteOpenMode.ReadWriteCreate));
                await using (to.ConfigureAwait(false))
                {
                    await to.OpenAsync(ct).ConfigureAwait(false);
                    from.BackupDatabase(to);
                }
            }

            await DetachAsync(destination, ct).ConfigureAwait(false);
        }
        catch (SqliteException ex) when (IsBusy(ex))
        {
            throw new DatabaseException(DatabaseProblem.InUse, inner: ex);
        }
    }

    /// <summary>Vide le journal WAL et le supprime : la base tient en un fichier. Demande l'accès exclusif.</summary>
    private static async Task DetachAsync(string path, CancellationToken ct)
    {
        try
        {
            var connection = new SqliteConnection(DatabaseInspector.ConnectionString(path));
            await using (connection.ConfigureAwait(false))
            {
                await connection.OpenAsync(ct).ConfigureAwait(false);
                var mode = await DatabaseInspector.ReadStringsAsync(connection, "PRAGMA journal_mode=DELETE", ct).ConfigureAwait(false);
                if (mode is not ["delete"])
                {
                    throw new DatabaseException(DatabaseProblem.InUse);
                }
            }
        }
        catch (SqliteException ex) when (IsBusy(ex))
        {
            throw new DatabaseException(DatabaseProblem.InUse, inner: ex);
        }
    }

    /// <summary>SQLITE_BUSY (5) ou SQLITE_LOCKED (6).</summary>
    private static bool IsBusy(SqliteException ex) => ex.SqliteErrorCode is 5 or 6;

    private static void CopyForInspection(string source, string temp)
    {
        DatabaseInspector.CheckFile(source);
        // Un journal de retour arrière peut désigner d'autres fichiers à modifier : jamais repris d'une base inconnue.
        if (new FileInfo(source + "-journal") is { Exists: true, Length: > 0 })
        {
            throw new DatabaseException(DatabaseProblem.Interrupted);
        }

        File.Copy(source, temp);
        if (new FileInfo(source + "-wal") is { Exists: true, Length: > 0 } wal)
        {
            if (wal.Length > DatabaseInspector.MaxBytes)
            {
                throw new DatabaseException(DatabaseProblem.TooLarge);
            }

            wal.CopyTo(temp + "-wal");
        }
    }

    private static string TempPath(string databasePath) => $"{databasePath}.{Guid.NewGuid():N}.tmp";

    [GeneratedRegex(@"^-\d{8}-\d{6}-\d{3}-[a-z]+\.db$")]
    private static partial Regex AutomaticName();

    [GeneratedRegex(@"^(OneDrive|kDrive|Dropbox|Google ?Drive|GoogleDrive|My Drive|Mon Drive|iCloud ?Drive|Nextcloud|ownCloud|pCloud|CloudStorage|Mobile Documents|com~apple~CloudDocs)\b", RegexOptions.IgnoreCase)]
    private static partial Regex SyncedFolder();
}
