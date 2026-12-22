using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ScriptDeepView.AI.Models;
using ScriptDeepView.Application;
using ScriptDeepView.Application.Updates;
using ScriptDeepView.Core.Localization;
using ScriptDeepView.Desktop.Localization;
using ScriptDeepView.Desktop.Services;

namespace ScriptDeepView.Desktop.ViewModels;

/// <summary>Fenêtre « Mise à jour » : recherche, nouveautés, téléchargement vérifié. L'installation reste manuelle.</summary>
public sealed partial class UpdateViewModel : ViewModelBase, IDisposable
{
    private readonly IDialogService _dialogs;
    private readonly UpdateService _service;
    private readonly CancellationTokenSource _closed = new();

    public UpdateViewModel(IDialogService dialogs, UpdateService? service = null)
    {
        _dialogs = dialogs;
        _service = service ?? new UpdateService();
    }

    public string CurrentText => Loc.Format("Update.Current", ScanService.ToolVersion);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUpdate))]
    [NotifyPropertyChangedFor(nameof(Notes))]
    [NotifyPropertyChangedFor(nameof(CanDownload))]
    [NotifyPropertyChangedFor(nameof(DownloadLabel))]
    public partial AvailableUpdate? Update { get; set; }

    public bool HasUpdate => Update is not null;

    public string? Notes => Update?.Notes;

    public string? DownloadLabel => Update?.Asset is { } a ? Loc.Format("Update.Download", Mb(a.Size)) : null;

    public bool CanDownload => Update?.Asset is not null && !IsDownloading && DownloadedFile is null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanDownload))]
    public partial bool IsDownloading { get; set; }

    [ObservableProperty]
    public partial double Progress { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanDownload))]
    [NotifyPropertyChangedFor(nameof(IsDownloaded))]
    public partial string? DownloadedFile { get; set; }

    public bool IsDownloaded => DownloadedFile is not null;

    public Task CheckAsync() => RunAsync(async () =>
    {
        SetStatus(Loc.Get("Update.Checking"));
        Update = await _service.CheckAsync(_closed.Token);
        SetStatus(Update switch
        {
            null => Loc.Get("Update.None"),
            { Asset: null } => Loc.Format("Update.Available", Update.Version) + "\n" + Loc.Get("Update.NoFile"),
            _ => Loc.Format("Update.Available", Update.Version),
        });
    });

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task DownloadAsync(CancellationToken ct)
    {
        if (Update?.Asset is not { } asset)
        {
            return;
        }

        var extension = asset.Name.EndsWith(".tar.gz", StringComparison.Ordinal) ? "tar.gz" : "zip";
        if (await _dialogs.SaveFileAsync(Loc.Get("Update.Pick"), asset.Name, extension) is not { } path)
        {
            return;
        }

        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(ct, _closed.Token);
        await RunAsync(async () =>
        {
            IsDownloading = true;
            Progress = 0;
            SetStatus(Loc.Format("Update.Progress", 0, Mb(asset.Size)));
            var progress = new Progress<DownloadProgress>(p =>
            {
                if (IsDownloading)
                {
                    Progress = 100d * p.Received / asset.Size;
                    SetStatus(Loc.Format("Update.Progress", Mb(p.Received), Mb(asset.Size)));
                }
            });
            try
            {
                await _service.DownloadAsync(asset, path, progress, cancel.Token);
            }
            finally
            {
                IsDownloading = false;
            }

            DownloadedFile = path;
            SetStatus(Loc.Format("Update.Done", path));
        });
    }

    [RelayCommand]
    private Task OpenFolderAsync() => DownloadedFile is { } file ? _dialogs.OpenFolderAsync(Path.GetDirectoryName(file)!) : Task.CompletedTask;

    [RelayCommand]
    private Task OpenPageAsync() => Update is { } update ? _dialogs.OpenPageAsync(update.Page) : Task.CompletedTask;

    private async Task RunAsync(Func<Task> operation)
    {
        IsBusy = true;
        try
        {
            await operation();
        }
        catch (OperationCanceledException)
        {
            SetStatus(Loc.Get("Update.Cancelled"));
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException or JsonException or UnauthorizedAccessException or InvalidOperationException)
        {
            SetStatus(Loc.Format("Update.Failed", ex.Message), error: true);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private static string Mb(long bytes) => (bytes / 1024 / 1024).ToString("N0", Strings.EffectiveCulture);

    /// <summary>Fermeture de la fenêtre : arrête la recherche ou le téléchargement.</summary>
    public void Dispose()
    {
        _closed.Cancel();
        _closed.Dispose();
        _service.Dispose();
    }
}
