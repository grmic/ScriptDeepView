using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ScriptDeepView.Core.Localization;
using ScriptDeepView.Desktop.Localization;
using ScriptDeepView.Desktop.Services;
using ScriptDeepView.Storage;

namespace ScriptDeepView.Desktop.ViewModels;

/// <summary>Écran « Fichier » : sauvegarde, chargement et emplacement de la base.</summary>
public sealed partial class FileViewModel : ViewModelBase
{
    private const string DatabaseFileName = "scans.db";

    private readonly AppEnvironment _env;
    private readonly IDialogService _dialogs;

    public FileViewModel(AppEnvironment env, IDialogService dialogs)
    {
        _env = env;
        _dialogs = dialogs;
        Refresh();
        if (env.InvalidSettingsCopy is { } copy)
        {
            SetStatus(Loc.Format("File.InvalidSettings", copy), error: true);
        }
    }

    public Func<bool> IsScanRunning { get; init; } = () => false;

    public Func<bool> HasOpenChats { get; init; } = () => false;

    /// <summary>Enregistre les commentaires en cours de saisie avant de toucher au fichier.</summary>
    public Func<Task> FlushPending { get; init; } = () => Task.CompletedTask;

    public string DatabasePath => _env.DatabasePath;

    public bool HasCustomLocation => !DatabaseMaintenance.SamePath(_env.DatabasePath, _env.DefaultDatabasePath);

    [ObservableProperty]
    public partial string? Info { get; set; }

    [ObservableProperty]
    public partial string? LocationWarning { get; set; }

    [ObservableProperty]
    public partial bool Encrypt { get; set; }

    [ObservableProperty]
    public partial string Password { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string PasswordAgain { get; set; } = string.Empty;

    public string PasswordHint => Loc.Format("File.PasswordHint", _env.Settings.Database.MinPasswordLength);

    /// <summary>Relit l'état du fichier.</summary>
    public void Refresh()
    {
        OnPropertyChanged(nameof(DatabasePath));
        OnPropertyChanged(nameof(HasCustomLocation));
        var file = new FileInfo(_env.DatabasePath);
        var folderMissing = HasCustomLocation && !Directory.Exists(file.DirectoryName);
        Info = file.Exists
            ? Loc.Format("File.Info", Size(file.Length), file.LastWriteTime.ToString("g", Strings.EffectiveCulture))
            : folderMissing ? null : Loc.Get("File.NotCreated");
        LocationWarning = folderMissing ? Loc.Get("File.FolderMissing")
            : DatabaseMaintenance.IsRiskyFolder(file.DirectoryName!) ? Loc.Get("File.Risky")
            : null;
    }

    [RelayCommand]
    private Task BackupAsync() => RunAsync(async () =>
    {
        var password = Encrypt ? Password : null;
        if (password is not null)
        {
            var minimum = _env.Settings.Database.MinPasswordLength;
            if (password.Length < minimum)
            {
                SetStatus(Loc.Format("File.PasswordShort", minimum), error: true);
                return;
            }

            if (!string.Equals(password, PasswordAgain, StringComparison.Ordinal))
            {
                SetStatus(Loc.Get("File.PasswordMismatch"), error: true);
                return;
            }
        }

        var name = Loc.Format("File.BackupName", DateTime.Now.ToString("yyyy-MM-dd-HHmmss", CultureInfo.InvariantCulture));
        var extension = password is null ? "db" : "sdvbak";
        if (await _dialogs.SaveFileAsync(Loc.Get("File.BackupPick"), $"{name}.{extension}", extension) is not { } path)
        {
            return;
        }

        SetStatus(Loc.Get("File.Working"));
        await FlushPending();
        await _env.RunMaintenanceAsync(async () =>
        {
            await DatabaseMaintenance.BackupAsync(_env.DatabasePath, path, password).ConfigureAwait(false);
            return true;
        });
        Password = PasswordAgain = string.Empty;
        SetStatus(Loc.Format(password is null ? "File.BackupDone" : "File.BackupDoneEncrypted", path));
    });

    [RelayCommand]
    private Task LoadAsync() => RunAsync(async () =>
    {
        if (!CanSwitch() || (await _dialogs.PickFilesAsync(Loc.Get("File.LoadPick"))) is not [var path, ..])
        {
            return;
        }

        SetStatus(Loc.Get("File.Working"));
        using var staged = await PrepareAsync(path);
        if (staged is null)
        {
            SetStatus(null);
            return;
        }

        var summary = staged.Summary;
        var last = summary.LastScanUtc?.ToLocalTime().ToString("g", Strings.EffectiveCulture) ?? Loc.Get("File.NoScan");
        if (!await _dialogs.ConfirmAsync(Loc.Get("File.LoadConfirmTitle"), Loc.Format("File.LoadConfirm", summary.Scans, last, summary.Annotations, summary.Chats)))
        {
            SetStatus(null);
            return;
        }

        // Les boîtes de dialogue ont laissé le temps d'ouvrir une discussion ou de lancer un scan.
        if (!CanSwitch())
        {
            return;
        }

        await FlushPending();
        var backup = await _env.RunMaintenanceAsync(() => DatabaseMaintenance.ApplyLoadAsync(staged, _env.DatabasePath));
        _env.NotifyDatabaseChanged(contentChanged: true);
        SetStatus(backup is null ? Loc.Get("File.LoadDoneNew") : Loc.Format("File.LoadDone", backup));
    });

    /// <summary>Contrôle le fichier, en demandant le mot de passe tant qu'il est refusé ; <c>null</c> si l'utilisateur annule.</summary>
    private async Task<StagedDatabase?> PrepareAsync(string path)
    {
        string? error = null;
        var encrypted = await Task.Run(() => DatabaseEncryption.IsEncrypted(path));
        while (true)
        {
            string? password = null;
            if (encrypted)
            {
                password = await _dialogs.AskPasswordAsync(Loc.Get("File.PasswordTitle"), Loc.Format("File.PasswordAsk", Path.GetFileName(path)), error);
                if (password is null)
                {
                    return null;
                }
            }

            try
            {
                return await Task.Run(() => DatabaseMaintenance.PrepareLoadAsync(path, _env.DatabasePath, password));
            }
            catch (DatabaseException ex) when (encrypted && ex.Problem == DatabaseProblem.WrongPassword)
            {
                error = ex.Message;
            }
        }
    }

    [RelayCommand]
    private Task MoveAsync() => RunAsync(async () =>
    {
        if (!CanSwitch() || await PickFolderAsync("File.MovePick") is not { } folder || !CanSwitch())
        {
            return;
        }

        SetStatus(Loc.Get("File.Working"));
        await FlushPending();
        var source = _env.DatabasePath;
        var target = Path.Combine(folder, Path.GetFileName(source));
        var deleted = await _env.RunMaintenanceAsync(() => DatabaseMaintenance.MoveAsync(source, target, () => _env.SetDatabasePath(target)));
        _env.NotifyDatabaseChanged(contentChanged: false);
        var message = deleted ? Loc.Format("File.MoveDone", target) : Loc.Format("File.MoveDoneOldLeft", target, source);
        var backups = DatabaseMaintenance.AutomaticBackupDirectory(source);
        SetStatus(Directory.Exists(backups) ? message + "\n" + Loc.Format("File.MoveBackupsLeft", backups) : message);
    });

    [RelayCommand]
    private Task UseFolderAsync() => RunAsync(async () =>
    {
        if (CanSwitch() && await PickFolderAsync("File.UsePick") is { } folder)
        {
            await UseAsync(Path.Combine(folder, DatabaseFileName));
        }
    });

    [RelayCommand]
    private Task UseDefaultAsync() => RunAsync(async () =>
    {
        if (CanSwitch())
        {
            await UseAsync(_env.DefaultDatabasePath);
        }
    });

    private async Task UseAsync(string path)
    {
        if (DatabaseMaintenance.SamePath(path, _env.DatabasePath))
        {
            throw new DatabaseException(DatabaseProblem.SameLocation);
        }

        SetStatus(Loc.Get("File.Working"));
        string question;
        if (File.Exists(path))
        {
            var summary = await Task.Run(() => DatabaseMaintenance.InspectInPlaceAsync(path));
            question = Loc.Format("File.UseExisting", summary.Scans, path);
        }
        else
        {
            question = Loc.Format("File.UseNew", path);
        }

        if (!await _dialogs.ConfirmAsync(Loc.Get("File.UseTitle"), question) || !CanSwitch())
        {
            SetStatus(StatusIsError ? StatusMessage : null, StatusIsError);
            return;
        }

        await FlushPending();
        await _env.RunMaintenanceAsync(() =>
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            _env.SetDatabasePath(path);
            return Task.FromResult(true);
        });
        _env.NotifyDatabaseChanged(contentChanged: true);
        SetStatus(Loc.Format("File.UseDone", path));
    }

    /// <summary>Choix d'un dossier, avec un avertissement s'il est en réseau ou synchronisé.</summary>
    private async Task<string?> PickFolderAsync(string titleKey)
    {
        if ((await _dialogs.PickFoldersAsync(Loc.Get(titleKey))) is not [var folder, ..])
        {
            return null;
        }

        return !DatabaseMaintenance.IsRiskyFolder(folder) || await _dialogs.ConfirmAsync(Loc.Get("File.RiskyTitle"), Loc.Format("File.RiskyConfirm", folder))
            ? folder
            : null;
    }

    private bool CanSwitch()
    {
        var reason = IsScanRunning() ? "File.ScanRunning" : HasOpenChats() ? "File.ChatsOpen" : null;
        if (reason is not null)
        {
            SetStatus(Loc.Get(reason), error: true);
        }

        return reason is null;
    }

    private async Task RunAsync(Func<Task> operation)
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        SetStatus(null);
        try
        {
            await operation();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or NotSupportedException
            or Microsoft.Data.Sqlite.SqliteException or Microsoft.EntityFrameworkCore.DbUpdateException or System.Security.Cryptography.CryptographicException)
        {
            SetStatus(ex is DatabaseException ? ex.Message : Loc.Format("Common.Error", ex.Message), error: true);
        }
        finally
        {
            IsBusy = false;
            Refresh();
        }
    }

    private static string Size(long bytes) =>
        Loc.Format("File.Mb", (bytes / 1024d / 1024d).ToString("N1", Strings.EffectiveCulture));
}
