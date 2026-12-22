using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using ScriptDeepView.Application.Settings;
using ScriptDeepView.Desktop.Services;
using ScriptDeepView.Desktop.ViewModels;
using ScriptDeepView.Storage;
using ScriptDeepView.Storage.Entities;

namespace ScriptDeepView.Tests;

/// <summary>Sauvegarde, chiffrement, chargement contrôlé et déplacement de la base.</summary>
public class DatabaseFileTests
{
    private const string Password = "un mot de passe é";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Base avec un scan et un commentaire.</summary>
    private static async Task CreateAsync(string path, string root = "/scripts", int scans = 1)
    {
        await using var store = await ScanStore.OpenAsync(path, Ct);
        for (var i = 0; i < scans; i++)
        {
            await store.BeginScanAsync([root], "0.7.0", "r", archives: false, Ct);
        }

        await store.SaveAnnotationAsync(new FindingAnnotationEntity { Key = "k", Path = root, RuleId = "R", Status = FindingStatus.Positive, Comment = "à corriger" }, Ct);
    }

    private static async Task<string> RootAsync(string path)
    {
        await using var store = await ScanStore.OpenAsync(path, Ct);
        return (await store.ListScansAsync(1, Ct))[0].Roots;
    }

    private static void Sql(string path, string sql)
    {
        using var connection = new SqliteConnection($"Data Source={path};Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
#pragma warning disable CA2100 // Requêtes littérales des tests.
        command.CommandText = sql;
#pragma warning restore CA2100
        command.ExecuteNonQuery();
    }

    private static async Task<DatabaseProblem> RefusedAsync(TempDir dir, string file, string? password = null)
    {
        var ex = await Assert.ThrowsAsync<DatabaseException>(() => DatabaseMaintenance.PrepareLoadAsync(file, dir.Combine("data/scans.db"), password, Ct));
        Assert.Empty(Directory.GetFiles(dir.Combine("data"), "*.tmp*"));
        return ex.Problem;
    }

    [Theory]
    [InlineData(null)]
    [InlineData(Password)]
    public async Task Backup_while_the_database_is_open_can_be_loaded_back(string? password)
    {
        using var dir = new TempDir();
        var current = dir.Combine("data/scans.db");
        var backup = dir.Combine("out/copie");
        await CreateAsync(current, "/ancien", scans: 2);
        await using (var open = await ScanStore.OpenAsync(current, Ct))
        {
            await open.BeginScanAsync(["/dans-le-journal"], "0.7.0", "r", archives: false, Ct);
            await DatabaseMaintenance.BackupAsync(current, backup, password, Ct);
        }

        Assert.Equal([backup], Directory.GetFiles(dir.Combine("out")));
        Assert.Equal(password is not null, DatabaseEncryption.IsEncrypted(backup));
        if (password is not null)
        {
            Assert.False((await File.ReadAllBytesAsync(backup, Ct)).AsSpan().IndexOf("/ancien"u8) >= 0);
        }

        await using (var store = await ScanStore.OpenAsync(current, Ct))
        {
            await store.BeginScanAsync(["/plus-recent"], "0.7.0", "r", archives: false, Ct);
        }

        using var staged = await DatabaseMaintenance.PrepareLoadAsync(backup, current, password, Ct);
        Assert.Equal(3, staged.Summary.Scans);
        Assert.Equal(1, staged.Summary.Annotations);
        Assert.NotNull(staged.Summary.LastScanUtc);
        var previous = await DatabaseMaintenance.ApplyLoadAsync(staged, current, Ct);
        Assert.Equal("/dans-le-journal", await RootAsync(current));
        Assert.Equal("/plus-recent", await RootAsync(previous!));
        Assert.Empty(Directory.GetFiles(dir.Combine("data"), "*.tmp*"));
    }

    [Fact]
    public async Task Database_of_an_older_version_is_accepted_upgraded_and_backed_up()
    {
        using var dir = new TempDir();
        var old = dir.Combine("old/scans.db");
        Directory.CreateDirectory(dir.Combine("old"));
        await using (var db = new ScriptDeepViewDbContext(new DbContextOptionsBuilder<ScriptDeepViewDbContext>().UseSqlite($"Data Source={old};Pooling=False").Options))
        {
            await db.Database.MigrateAsync(db.Database.GetMigrations().ElementAt(1), Ct);
        }

        Sql(old, "INSERT INTO Scans (StartedAtUtc, Status, Roots, ToolVersion, RulesetVersion, ArchivesScanned, FileCount, ReusedCount, FindingCount, ErrorCount, AiAnalyzedCount) VALUES ('2026-12-21 10:00:00', 'Completed', '/v02', '0.2.0', 'r', 0, 0, 0, 0, 0, 0)");
        var current = dir.Combine("data/scans.db");
        using (var staged = await DatabaseMaintenance.PrepareLoadAsync(old, current, ct: Ct))
        {
            Assert.Null(await DatabaseMaintenance.ApplyLoadAsync(staged, current, Ct));
        }

        Assert.Equal("/v02", await RootAsync(current));
        Assert.False(Directory.Exists(DatabaseMaintenance.AutomaticBackupDirectory(current)));

        // Ouverture directe d'une ancienne base : sauvegarde avant la mise à jour de la structure.
        Assert.Equal("/v02", await RootAsync(old));
        var backup = Assert.Single(Directory.GetFiles(DatabaseMaintenance.AutomaticBackupDirectory(old)));
        Assert.EndsWith("-update.db", backup, StringComparison.Ordinal);
        await RootAsync(old);
        Assert.Single(Directory.GetFiles(DatabaseMaintenance.AutomaticBackupDirectory(old)));
    }

    [Fact]
    public async Task Only_the_five_latest_automatic_backups_are_kept_and_user_files_stay()
    {
        using var dir = new TempDir();
        var current = dir.Combine("scans.db");
        await CreateAsync(current);
        dir.Write("backups/scans-important-load.db", "à moi");
        var last = string.Empty;
        for (var i = 0; i < 7; i++)
        {
            last = await DatabaseMaintenance.AutomaticBackupAsync(current, "load", Ct);
            await Task.Delay(5, Ct);
        }

        var files = Directory.GetFiles(dir.Combine("backups"));
        Assert.Equal(6, files.Length);
        Assert.Contains(last, files);
        Assert.Contains(dir.Combine("backups/scans-important-load.db"), files);
    }

    [Theory]
    [InlineData("CREATE TRIGGER t AFTER INSERT ON Scans BEGIN DELETE FROM Findings; END", DatabaseProblem.UnexpectedSchema)]
    [InlineData("CREATE VIEW v AS SELECT 1", DatabaseProblem.UnexpectedSchema)]
    [InlineData("CREATE TABLE Extra (Id INTEGER)", DatabaseProblem.UnexpectedSchema)]
    [InlineData("CREATE VIRTUAL TABLE Recherche USING fts5(x)", DatabaseProblem.UnexpectedSchema)]
    [InlineData("ALTER TABLE Scans ADD COLUMN Piege TEXT", DatabaseProblem.UnexpectedSchema)]
    [InlineData("DROP INDEX IX_Findings_RuleId", DatabaseProblem.UnexpectedSchema)]
    [InlineData("INSERT INTO __EFMigrationsHistory VALUES ('99990101000000_Futur', '99.0')", DatabaseProblem.Newer)]
    [InlineData("DELETE FROM __EFMigrationsHistory WHERE MigrationId LIKE '%AddAnnotations%'", DatabaseProblem.UnexpectedSchema)]
    [InlineData("DELETE FROM __EFMigrationsHistory", DatabaseProblem.Foreign)]
    [InlineData("UPDATE Scans SET Status = 'Inconnu'", DatabaseProblem.InvalidData)]
    [InlineData("UPDATE Scans SET FileCount = 'beaucoup'", DatabaseProblem.InvalidData)]
    [InlineData("UPDATE Scans SET FileCount = 99999999999", DatabaseProblem.InvalidData)]
    [InlineData("UPDATE Scans SET StartedAtUtc = 'hier'", DatabaseProblem.InvalidData)]
    [InlineData("UPDATE Scans SET Roots = zeroblob(10)", DatabaseProblem.InvalidData)]
    [InlineData("PRAGMA foreign_keys=OFF; INSERT INTO ChatMessages (ConversationId, CreatedAtUtc, Question, Answer, Refused, Model) VALUES (99, '2026-12-22 10:00:00', 'q', 'r', 0, 'm')", DatabaseProblem.Corrupt)]
    public async Task Security_altered_databases_are_refused(string sql, DatabaseProblem expected)
    {
        using var dir = new TempDir();
        var file = dir.Combine("piege.db");
        await CreateAsync(file);
        Sql(file, sql);
        Assert.Equal(expected, await RefusedAsync(dir, file));
    }

    [Fact]
    public async Task Security_other_files_and_damaged_databases_are_refused()
    {
        using var dir = new TempDir();
        Assert.Equal(DatabaseProblem.NotADatabase, await RefusedAsync(dir, dir.Write("texte.db", "bonjour")));
        Assert.Equal(DatabaseProblem.NotFound, await RefusedAsync(dir, dir.Combine("absent.db")));

        var foreign = dir.Combine("autre.db");
        Sql(foreign, "CREATE TABLE Scans (Id INTEGER)");
        Assert.Equal(DatabaseProblem.Foreign, await RefusedAsync(dir, foreign));

        var damaged = dir.Combine("abimee.db");
        await CreateAsync(damaged, scans: 200);
        var bytes = await File.ReadAllBytesAsync(damaged, Ct);
        Array.Fill<byte>(bytes, 0x5A, bytes.Length / 2, bytes.Length / 4);
        await File.WriteAllBytesAsync(damaged, bytes, Ct);
        Assert.Equal(DatabaseProblem.Corrupt, await RefusedAsync(dir, damaged));

        var interrupted = dir.Combine("journal.db");
        await CreateAsync(interrupted);
        dir.Write("journal.db-journal", "/un/autre/fichier");
        Assert.Equal(DatabaseProblem.Interrupted, await RefusedAsync(dir, interrupted));
    }

    [Fact]
    public async Task Security_encrypted_backup_detects_wrong_password_and_any_change()
    {
        using var dir = new TempDir();
        var plain = dir.Combine("clair");
        var data = new byte[(2 << 20) + 5];
        Random.Shared.NextBytes(data);
        await File.WriteAllBytesAsync(plain, data, Ct);
        var file = dir.Combine("chiffre");
        DatabaseEncryption.Encrypt(plain, file, Password);
        DatabaseEncryption.Decrypt(file, dir.Combine("retour"), Password.Normalize(System.Text.NormalizationForm.FormD));
        Assert.Equal(data, await File.ReadAllBytesAsync(dir.Combine("retour"), Ct));
        Assert.Equal(DatabaseProblem.WrongPassword, await RefusedAsync(dir, file, "un autre mot de passe"));

        var good = await File.ReadAllBytesAsync(file, Ct);
        const int header = 39;
        const int block = (1 << 20) + 16;
        async Task<DatabaseProblem> ChangedAsync(byte[] bytes)
        {
            await File.WriteAllBytesAsync(file, bytes, Ct);
            return await RefusedAsync(dir, file, Password);
        }

        byte[] Flip(int at)
        {
            var copy = (byte[])good.Clone();
            copy[at] ^= 1;
            return copy;
        }

        Assert.Equal(DatabaseProblem.WrongPassword, await ChangedAsync(Flip(20)));
        Assert.Equal(DatabaseProblem.EncryptedFileDamaged, await ChangedAsync(Flip(header + block + 3)));
        Assert.Equal(DatabaseProblem.EncryptedFileDamaged, await ChangedAsync(good[..(header + (2 * block))])); // Dernier bloc retiré.
        Assert.Equal(DatabaseProblem.EncryptedFileDamaged, await ChangedAsync([.. good[..(header + block)], .. good[(header + (2 * block))..]])); // Bloc du milieu retiré.
        var endless = (byte[])good.Clone();
        endless.AsSpan(8, 4).Fill(0x7F);
        Assert.Equal(DatabaseProblem.EncryptedFileDamaged, await ChangedAsync(endless)); // Itérations démesurées.
    }

    [Fact]
    public async Task Move_switches_only_after_a_verified_copy()
    {
        using var dir = new TempDir();
        var source = dir.Combine("a/scans.db");
        var target = dir.Combine("b/scans.db");
        await CreateAsync(source, "/x");

        // L'enregistrement du réglage échoue : rien ne change.
        await Assert.ThrowsAsync<IOException>(() => DatabaseMaintenance.MoveAsync(source, target, () => throw new IOException("disque plein"), Ct));
        Assert.True(File.Exists(source));
        Assert.Empty(Directory.GetFiles(dir.Combine("b")));

        // Base utilisée par un autre programme.
        await using (var open = await ScanStore.OpenAsync(source, Ct))
        {
            await open.Context.Database.OpenConnectionAsync(Ct);
            await open.ListScansAsync(1, Ct);
            var busy = await Assert.ThrowsAsync<DatabaseException>(() => DatabaseMaintenance.MoveAsync(source, target, () => Assert.Fail("bascule"), Ct));
            Assert.Equal(DatabaseProblem.InUse, busy.Problem);
        }

        var activated = false;
        Assert.True(await DatabaseMaintenance.MoveAsync(source, target, () => activated = File.Exists(target) && File.Exists(source), Ct));
        Assert.True(activated);
        Assert.Empty(Directory.GetFiles(dir.Combine("a")));
        Assert.Equal("/x", await RootAsync(target));

        await CreateAsync(source, "/y");
        var exists = await Assert.ThrowsAsync<DatabaseException>(() => DatabaseMaintenance.MoveAsync(source, target, () => Assert.Fail("bascule"), Ct));
        Assert.Equal(DatabaseProblem.AlreadyExists, exists.Problem);
        Assert.Equal("/x", await RootAsync(target));
    }

    [Fact]
    public async Task A_damaged_current_database_can_be_replaced()
    {
        using var dir = new TempDir();
        var good = dir.Combine("sauvegarde.db");
        await CreateAsync(good, "/bon");
        var current = dir.Write("data/scans.db", "SQLite format 3\0 puis n'importe quoi " + new string('x', 8192));
        using var staged = await DatabaseMaintenance.PrepareLoadAsync(good, current, ct: Ct);
        var previous = await DatabaseMaintenance.ApplyLoadAsync(staged, current, Ct);
        Assert.Equal("/bon", await RootAsync(current));
        Assert.Contains("n'importe quoi", await File.ReadAllTextAsync(previous!, Ct), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("OneDrive - Société/x", true)]
    [InlineData("kDrive/Documents", true)]
    [InlineData("Dropbox", true)]
    [InlineData("Documents/kDriver-src", false)]
    [InlineData("bases", false)]
    public void Synchronised_folders_are_flagged(string folder, bool risky)
    {
        using var dir = new TempDir();
        Assert.Equal(risky, DatabaseMaintenance.IsRiskyFolder(dir.Combine(folder)));
    }

    [Fact]
    public async Task Location_setting_is_shared_and_a_missing_folder_never_creates_an_empty_database()
    {
        using var dir = new TempDir();
        var settings = dir.Combine("settings.json");
        var configured = dir.Combine("usb/scans.db");
        AppSettingsStore.Save(settings, new AppSettings { Database = new DatabaseSettings { Path = configured, MinPasswordLength = 2 } });
        var loaded = AppSettingsStore.Load(settings);
        Assert.Equal(configured, DatabaseLocation.Resolve(loaded, "/defaut"));
        Assert.Equal(DatabaseSettings.PasswordLengthFloor, loaded.Database.MinPasswordLength);

        var missing = await Assert.ThrowsAsync<DatabaseException>(() => DatabaseLocation.OpenAsync(loaded, dir.Combine("defaut.db"), Ct));
        Assert.Equal(DatabaseProblem.FolderMissing, missing.Problem);
        Assert.False(Directory.Exists(dir.Combine("usb")));

        await File.WriteAllTextAsync(settings, """{ "database": { "path": "relatif.db" } }""", Ct);
        Assert.Null(AppSettingsStore.Load(settings).Database.Path);
        Assert.Equal(10, AppSettingsStore.Load(settings).Database.MinPasswordLength);

        // Barre oblique inverse non doublée, erreur courante sous Windows : le fichier de l'utilisateur est gardé.
        await File.WriteAllTextAsync(settings, """{ "database": { "path": "D:\données\scans.db" } }""", Ct);
        AppSettingsStore.Load(settings, out var copy);
        Assert.Contains("données", await File.ReadAllTextAsync(copy!, Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Screen_backs_up_loads_moves_and_switches()
    {
        using var dir = new TempDir();
        var env = DesktopTests.NewEnvironment(dir);
        await CreateAsync(env.DatabasePath, "/un");
        var dialogs = new NullDialogService { ConfirmResult = true, SavePath = dir.Combine("copie.sdvbak") };
        var (scanning, changes) = (false, 0);
        var file = new FileViewModel(env, dialogs) { IsScanRunning = () => scanning };
        env.DatabaseChanged += (_, _) => changes++;

        file.Encrypt = true;
        file.Password = file.PasswordAgain = "trop court"[..9];
        await file.BackupCommand.ExecuteAsync(null);
        Assert.True(file.StatusIsError);
        file.Password = Password;
        await file.BackupCommand.ExecuteAsync(null);
        Assert.True(file.StatusIsError);
        Assert.False(File.Exists(dialogs.SavePath));
        file.PasswordAgain = Password;
        await file.BackupCommand.ExecuteAsync(null);
        Assert.False(file.StatusIsError, file.StatusMessage);
        Assert.EndsWith(".sdvbak", dialogs.SuggestedName, StringComparison.Ordinal);
        Assert.Empty(file.Password);

        // Chargement : refusé pendant un scan, puis mot de passe redemandé après une erreur.
        await CreateAsync(env.DatabasePath, "/deux");
        dialogs.Files = [dialogs.SavePath!];
        scanning = true;
        await file.LoadCommand.ExecuteAsync(null);
        Assert.True(file.StatusIsError);
        scanning = false;
        dialogs.Passwords.Enqueue("mauvais mot de passe");
        dialogs.Passwords.Enqueue(Password);
        await file.LoadCommand.ExecuteAsync(null);
        Assert.False(file.StatusIsError, file.StatusMessage);
        Assert.NotNull(dialogs.PasswordError);
        Assert.Equal("/un", await RootAsync(env.DatabasePath));
        Assert.Equal(1, changes);

        // Déplacement, mémorisé dans les réglages.
        var original = env.DatabasePath;
        dialogs.Folders = [dir.Combine("ailleurs")];
        Directory.CreateDirectory(dialogs.Folders[0]);
        await file.MoveCommand.ExecuteAsync(null);
        Assert.False(file.StatusIsError, file.StatusMessage);
        Assert.False(File.Exists(original));
        Assert.Equal(dir.Combine("ailleurs/scans.db"), Path.GetFullPath(DesktopTests.NewEnvironment(dir).DatabasePath));
        Assert.True(file.HasCustomLocation);
        Assert.Equal(1, changes);

        Assert.DoesNotContain(Password, await File.ReadAllTextAsync(env.SettingsPath, Ct), StringComparison.Ordinal);

        // Autre dossier : nouvelle base, l'ancienne reste.
        dialogs.Folders = [dir.Combine("vide")];
        await file.UseFolderCommand.ExecuteAsync(null);
        Assert.False(file.StatusIsError, file.StatusMessage);
        await using (var store = await env.OpenStoreAsync(Ct))
        {
            Assert.Empty(await store.ListScansAsync(10, Ct));
        }

        Assert.True(File.Exists(dir.Combine("ailleurs/scans.db")));
        Assert.Equal(2, changes);

        // Base piégée dans le dossier choisi : l'emplacement ne change pas.
        await CreateAsync(dir.Combine("piege/scans.db"));
        Sql(dir.Combine("piege/scans.db"), "CREATE VIEW v AS SELECT 1");
        dialogs.Folders = [dir.Combine("piege")];
        await file.UseFolderCommand.ExecuteAsync(null);
        Assert.True(file.StatusIsError);
        Assert.Equal(dir.Combine("vide/scans.db"), env.DatabasePath);

        await file.UseDefaultCommand.ExecuteAsync(null);
        Assert.Equal(original, env.DatabasePath);
        Assert.Null(env.Settings.Database.Path);
    }
}
