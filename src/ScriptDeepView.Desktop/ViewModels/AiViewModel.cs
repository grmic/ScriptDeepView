using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ScriptDeepView.AI.Hardware;
using ScriptDeepView.AI.Models;
using ScriptDeepView.Application;
using ScriptDeepView.Application.Settings;
using ScriptDeepView.Core.Localization;
using ScriptDeepView.Desktop.Localization;
using ScriptDeepView.Desktop.Services;
using ScriptDeepView.Storage;

namespace ScriptDeepView.Desktop.ViewModels;

/// <summary>État d'un fournisseur d'IA.</summary>
public sealed record ProviderRow(string Id, string Name, bool Available, string Detail, bool NeedsModel = false)
{
    public string State => Loc.Get(Available ? "Ai.Available" : NeedsModel ? "Ai.NeedsModel" : "Ai.NotAvailable");
}

/// <summary>Modèle du catalogue (moteur intégré), avec son état d'installation.</summary>
public sealed partial class CatalogModelViewModel : ObservableObject
{
    public CatalogModelViewModel(CatalogModel model, bool recommended, bool fits, bool installed)
    {
        Model = model;
        Recommended = recommended;
        Fits = fits;
        Installed = installed;
    }

    public CatalogModel Model { get; }

    public string Name => Model.DisplayName;

    public string Size => AiViewModel.Gb(Model.SizeBytes);

    public string OllamaTag => Model.OllamaTag;

    public bool Recommended { get; }

    public bool Fits { get; }

    public string Note => Recommended ? Loc.Get("Ai.Recommended") : Fits ? string.Empty : Loc.Get("Ai.TooBig");

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(InstalledText))]
    public partial bool Installed { get; set; }

    public string InstalledText => Installed ? Loc.Get("Ai.Installed") : string.Empty;
}

/// <summary>Écran « IA locale » : matériel, recommandation, fournisseur, modèle, téléchargement.</summary>
public sealed partial class AiViewModel : ViewModelBase
{
    private const string AutoModel = "";
    private readonly AppEnvironment _env;
    private readonly IDialogService _dialogs;
    private readonly IHardwareProbe _probe;
    private CancellationTokenSource? _downloadCts;
    private IReadOnlyList<AiProviderStatus> _statuses = [];
    private bool _loading;
    private Accelerator _accelerator;

    private readonly Func<bool> _ollamaInstalled;

    public AiViewModel(AppEnvironment env, IDialogService dialogs, IHardwareProbe? probe = null, Func<bool>? ollamaInstalled = null)
    {
        _ollamaInstalled = ollamaInstalled ?? IsOllamaInstalledOnMac;
        _env = env;
        _dialogs = dialogs;
        _probe = probe ?? new HardwareProbe();
        ProviderChoices =
        [
            new("auto", Loc.Get("Ai.Provider.auto")),
            new("embedded", Loc.Get("Ai.Provider.embedded")),
            new("ollama", Loc.Get("Ai.Provider.ollama")),
            new("lmstudio", Loc.Get("Ai.Provider.lmstudio")),
        ];
        LoadSettings();
        LoadHardware();
    }

    public IReadOnlyList<Choice<string>> ProviderChoices { get; }

    public ObservableCollection<ProviderRow> Providers { get; } = [];

    public ObservableCollection<CatalogModelViewModel> Catalog { get; } = [];

    /// <summary>Modèles proposés pour le fournisseur choisi (« automatique » en tête).</summary>
    public ObservableCollection<Choice<string>> ModelChoices { get; } = [];

    public Func<bool> IsScanRunning { get; init; } = () => false;

    public Func<bool> HasOpenChats { get; init; } = () => false;

    public string ModelsDirectory => _env.ModelsDirectory;

    public bool HasCustomModelsDirectory => _env.ModelsDirectory != _env.DefaultModelsDirectory;

    /// <summary>Le dossier choisi n'existe plus (disque débranché…).</summary>
    public string? ModelsDirectoryWarning => ModelLocation.IsMissing(_env.ModelsDirectory, _env.DefaultModelsDirectory)
        ? Strings.Format("Ai.ModelsFolderMissing", _env.ModelsDirectory)
        : null;

    [ObservableProperty]
    public partial string? HardwareText { get; set; }

    [ObservableProperty]
    public partial string? RecommendationText { get; set; }

    /// <summary>Sur Mac, conseil d'utiliser Ollama, avec le gain mesuré ; <c>null</c> s'il n'apporte rien ou est déjà choisi.</summary>
    [ObservableProperty]
    public partial string? OllamaAdvice { get; set; }

    /// <summary>Ollama répond et a au moins un modèle : il peut être choisi tout de suite.</summary>
    [ObservableProperty]
    public partial bool CanUseOllama { get; set; }

    [ObservableProperty]
    public partial Choice<string>? Provider { get; set; }

    [ObservableProperty]
    public partial Choice<string>? Model { get; set; }

    /// <summary>Adresse du service (Ollama, LM Studio) ; vide = adresse par défaut.</summary>
    [ObservableProperty]
    public partial string? Url { get; set; }

    [ObservableProperty]
    public partial bool AllowRemote { get; set; }

    [ObservableProperty]
    public partial bool EnabledForScans { get; set; }

    [ObservableProperty]
    public partial bool OnlyWithFindings { get; set; }

    [ObservableProperty]
    public partial decimal? MaxFiles { get; set; }

    public bool UrlApplies => Provider?.Value is "ollama" or "lmstudio";

    /// <summary>Un téléchargement ou un déplacement de modèles est en cours.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ChangeModelsDirectoryCommand))]
    [NotifyCanExecuteChangedFor(nameof(UseDefaultModelsDirectoryCommand))]
    [NotifyCanExecuteChangedFor(nameof(DownloadCommand))]
    [NotifyCanExecuteChangedFor(nameof(CancelDownloadCommand))]
    public partial bool IsDownloading { get; set; }

    [ObservableProperty]
    public partial double DownloadPercent { get; set; }

    [ObservableProperty]
    public partial string? DownloadText { get; set; }

    private void LoadSettings()
    {
        _loading = true;
        try
        {
            var ai = _env.Settings.Ai;
            Provider = ProviderChoices.FirstOrDefault(p => p.Value == ai.Provider) ?? ProviderChoices[0];
            Url = ai.Url;
            AllowRemote = ai.AllowRemote;
            EnabledForScans = ai.Enabled;
            OnlyWithFindings = ai.OnlyWithFindings;
            MaxFiles = ai.MaxFiles;
            RebuildModelChoices();
        }
        finally
        {
            _loading = false;
        }
    }

    private void LoadHardware()
    {
        var hw = _probe.Probe();
        _accelerator = hw.Accelerator;
        var rec = new ModelAdvisor().Recommend(hw);
        HardwareText = Loc.Format(
            "Ai.Hardware",
            Gb(hw.TotalMemoryBytes),
            hw.LogicalCores,
            Strings.ForEnum(hw.Accelerator),
            hw.GpuName is null ? string.Empty : hw.GpuName + (hw.GpuMemoryBytes is { } g ? " " + Gb(g) : string.Empty));
        RecommendationText = (rec.Model is { } m ? Loc.Format("Ai.RecommendedModel", m.DisplayName) + " " : string.Empty)
            + Strings.Format(rec.ReasonKey, Gb(rec.BudgetBytes));
        Catalog.Clear();
        foreach (var model in ModelCatalog.Models)
        {
            Catalog.Add(new CatalogModelViewModel(model, model == rec.Model, rec.Fits.Contains(model), File.Exists(ModelDownloader.PathFor(model, _env.ModelsDirectory))));
        }
    }

    /// <summary>Interroge les fournisseurs (service lancé ? modèles installés ?).</summary>
    [RelayCommand]
    public async Task RefreshAsync()
    {
        IsBusy = true;
        SetStatus(Loc.Get("Ai.Probing"));
        try
        {
            var url = Url;
            var provider = Provider?.Value;
            _statuses = await AiSetup.ProbeProvidersAsync(
                id => id == provider && !string.IsNullOrWhiteSpace(url) ? url : null,
                AllowRemote,
                _env.ModelsDirectory);
            Providers.Clear();
            foreach (var s in _statuses)
            {
                var detail = s.NeedsModel ? Loc.Get("Ai.NeedsModelHint") : s.Error ?? (s.Available ? Loc.Format("Ai.ModelCount", s.Models.Count) : string.Empty);
                if (s.Device is not null)
                {
                    detail = $"{s.Device} · {detail}";
                }

                Providers.Add(new ProviderRow(s.Id, s.DisplayName, s.Available, detail, s.NeedsModel));
            }

            RebuildModelChoices();
            SetStatus(null);
            await UpdateAdviceAsync();
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Met à jour le conseil sur Ollama d'après la dernière recherche des fournisseurs et les vitesses mesurées.</summary>
    public async Task UpdateAdviceAsync()
    {
        OllamaAdvice = null;
        CanUseOllama = false;
        var ollama = _statuses.FirstOrDefault(s => s.Id == "ollama");
        var running = ollama is { Available: true };
        if (_accelerator != Accelerator.Metal || Provider?.Value == "ollama" || (!running && !_ollamaInstalled()))
        {
            return;
        }

        EngineComparison? measured = null;
        try
        {
            measured = await Task.Run(async () =>
            {
                await using var store = await _env.OpenStoreAsync().ConfigureAwait(false);
                return BenchmarkStats.CompareOnMac(await store.ListBenchmarksAsync().ConfigureAwait(false));
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or Microsoft.Data.Sqlite.SqliteException)
        {
            // Sans mesure lisible, le conseil reste général.
        }

        // Moins de 5 % d'écart : rien à gagner à changer. Le choix a pu changer pendant la lecture.
        if (measured is { GainPercent: < 5 } || Provider?.Value == "ollama")
        {
            return;
        }

        var advice = measured is { } m
            ? Loc.Format("Ai.OllamaMeasured", m.Model, m.GainPercent, BenchmarksViewModel.Format(m.Ollama), m.OllamaRuns, BenchmarksViewModel.Format(m.Embedded), m.EmbeddedRuns)
            : Loc.Get("Ai.OllamaNotMeasured");
        CanUseOllama = running && ollama!.Models.Count > 0;
        OllamaAdvice = CanUseOllama ? advice : advice + " " + Loc.Get(running ? "Ai.OllamaNoModel" : "Ai.OllamaNotRunning");
    }

    [RelayCommand]
    private void UseOllama() => Provider = ProviderChoices.First(p => p.Value == "ollama");

    private static bool IsOllamaInstalledOnMac() => OperatingSystem.IsMacOS()
        && (Directory.Exists("/Applications/Ollama.app") || File.Exists("/opt/homebrew/bin/ollama") || File.Exists("/usr/local/bin/ollama"));

    private void RebuildModelChoices()
    {
        var wasLoading = _loading;
        _loading = true;
        try
        {
            var saved = _env.Settings.Ai.Model;
            ModelChoices.Clear();
            ModelChoices.Add(new Choice<string>(AutoModel, Loc.Get("Ai.ModelAuto")));
            var ids = Provider?.Value == "auto"
                ? _statuses.Where(s => s.Available).SelectMany(s => s.Models).Select(m => m.Id)
                : _statuses.FirstOrDefault(s => s.Id == Provider?.Value)?.Models.Select(m => m.Id) ?? [];
            foreach (var id in ids.Distinct(StringComparer.Ordinal))
            {
                ModelChoices.Add(new Choice<string>(id, id));
            }

            if (saved is not null && ModelChoices.All(c => c.Value != saved))
            {
                ModelChoices.Add(new Choice<string>(saved, saved));
            }

            Model = ModelChoices.FirstOrDefault(c => c.Value == (saved ?? AutoModel)) ?? ModelChoices[0];
        }
        finally
        {
            _loading = wasLoading;
        }
    }

    partial void OnProviderChanged(Choice<string>? value)
    {
        OnPropertyChanged(nameof(UrlApplies));
        if (_loading)
        {
            return;
        }

        // Le modèle choisi pour un autre fournisseur n'a plus de sens.
        _env.UpdateSettings(s => s with { Ai = s.Ai with { Provider = value?.Value ?? "auto", Model = null } });
        RebuildModelChoices();
        _ = UpdateAdviceAsync();
    }

    partial void OnModelChanged(Choice<string>? value)
    {
        if (!_loading)
        {
            _env.UpdateSettings(s => s with { Ai = s.Ai with { Model = string.IsNullOrEmpty(value?.Value) ? null : value.Value } });
        }
    }

    partial void OnUrlChanged(string? value) => Save();

    partial void OnEnabledForScansChanged(bool value) => Save();

    partial void OnOnlyWithFindingsChanged(bool value) => Save();

    partial void OnMaxFilesChanged(decimal? value) => Save();

    partial void OnAllowRemoteChanged(bool value)
    {
        if (_loading)
        {
            return;
        }

        if (value)
        {
            _ = ConfirmRemoteAsync();
            return;
        }

        Save();
    }

    /// <summary>Une adresse distante envoie le contenu des scripts hors de la machine : confirmation explicite.</summary>
    private async Task ConfirmRemoteAsync()
    {
        if (await _dialogs.ConfirmAsync(Loc.Get("Ai.RemoteTitle"), Loc.Get("Ai.RemoteConfirm")))
        {
            Save();
            return;
        }

        _loading = true;
        AllowRemote = false;
        _loading = false;
    }

    private void Save()
    {
        if (_loading)
        {
            return;
        }

        _env.UpdateSettings(s => s with
        {
            Ai = s.Ai with
            {
                Url = Url,
                AllowRemote = AllowRemote,
                Enabled = EnabledForScans,
                OnlyWithFindings = OnlyWithFindings,
                MaxFiles = MaxFiles is { } m && m >= 1 ? (int)m : null,
            },
        });
    }

    private bool CanDownload(CatalogModelViewModel? model) => !IsDownloading && model is { Installed: false };

    /// <summary>Télécharge un modèle GGUF pour le moteur intégré, après confirmation (taille, source, dossier).</summary>
    [RelayCommand(CanExecute = nameof(CanDownload))]
    private async Task DownloadAsync(CatalogModelViewModel? model)
    {
        if (model is null)
        {
            return;
        }

        RefreshModelsDirectory();
        if (ModelsDirectoryWarning is { } missing)
        {
            SetStatus(missing, error: true);
            return;
        }

        var confirm = Strings.Format("Cli.Ai.Download.Confirm", model.Model.DisplayName, Gb(model.Model.SizeBytes), ModelDownloader.SourceUri(model.Model), _env.ModelsDirectory);
        if (!await _dialogs.ConfirmAsync(Loc.Get("Ai.DownloadTitle"), confirm))
        {
            return;
        }

        IsDownloading = true;
        DownloadPercent = 0;
        DownloadText = Loc.Format("Ai.Downloading", model.Name);
        _downloadCts = new CancellationTokenSource();
        try
        {
            using var downloader = new ModelDownloader();
            using var progress = new ThrottledProgress<DownloadProgress>(
                p =>
                {
                    if (p.Total is { } t and > 0)
                    {
                        DownloadPercent = 100.0 * p.Received / t;
                        DownloadText = Loc.Format("Ai.DownloadProgress", model.Name, Gb(p.Received), Gb(t), DownloadPercent.ToString("0", CultureInfo.CurrentCulture));
                    }
                },
                TimeSpan.FromMilliseconds(250));
            var ct = _downloadCts.Token;
            var path = await Task.Run(() => downloader.DownloadAsync(model.Model, _env.ModelsDirectory, progress, ct), ct);
            model.Installed = true;
            DownloadText = null;
            SetStatus(Strings.Format("Cli.Ai.Download.Done", path));
        }
        catch (OperationCanceledException)
        {
            ModelDownloader.CleanupPartial(model.Model, _env.ModelsDirectory);
            DownloadText = null;
            SetStatus(Strings.Get("Cli.Ai.Download.Cancelled"));
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidDataException or IOException or UnauthorizedAccessException)
        {
            DownloadText = null;
            SetStatus(Strings.Format("Cli.Ai.Download.Failed", ex.Message), error: true);
        }
        finally
        {
            IsDownloading = false;
            _downloadCts.Dispose();
            _downloadCts = null;
        }
    }

    private bool CanChangeModelsDirectory() => !IsDownloading;

    /// <summary>Choisit le dossier où les modèles sont téléchargés et lus, et propose d'y déplacer ceux déjà présents.</summary>
    [RelayCommand(CanExecute = nameof(CanChangeModelsDirectory))]
    private async Task ChangeModelsDirectoryAsync()
    {
        if (!CanSwitch() || (await _dialogs.PickFoldersAsync(Loc.Get("Ai.FolderPick"))) is not [var folder, ..])
        {
            return;
        }

        if (!DatabaseMaintenance.IsRiskyFolder(folder)
            || await _dialogs.ConfirmAsync(Loc.Get("Ai.FolderRiskyTitle"), Loc.Format("Ai.FolderRisky", folder)))
        {
            await SwitchModelsDirectoryAsync(folder);
        }
    }

    [RelayCommand(CanExecute = nameof(CanChangeModelsDirectory))]
    private Task UseDefaultModelsDirectoryAsync() => CanSwitch() ? SwitchModelsDirectoryAsync(_env.DefaultModelsDirectory) : Task.CompletedTask;

    /// <summary>Un modèle en cours d'utilisation ne doit pas être déplacé.</summary>
    private bool CanSwitch()
    {
        var reason = IsScanRunning() ? "File.ScanRunning" : HasOpenChats() ? "File.ChatsOpen" : null;
        SetStatus(reason is null ? null : Loc.Get(reason), error: reason is not null);
        return reason is null;
    }

    private async Task SwitchModelsDirectoryAsync(string folder)
    {
        folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        var source = _env.ModelsDirectory;
        if (DatabaseMaintenance.SamePath(folder, source))
        {
            SetStatus(Loc.Get("Ai.FolderSame"));
            return;
        }

        IsDownloading = true;
        DownloadPercent = 0;
        _downloadCts = new CancellationTokenSource();
        try
        {
            if (folder == _env.DefaultModelsDirectory)
            {
                Directory.CreateDirectory(folder);
            }

            await Task.Run(() => ModelFolder.CheckWritable(folder));
            var models = ModelFolder.Movable(source, folder);
            var move = models.Count > 0 && await _dialogs.ConfirmAsync(
                Loc.Get("Ai.MoveTitle"),
                Loc.Format("Ai.MoveConfirm", string.Join(", ", models.Select(m => m.DisplayName)), Gb(models.Sum(m => new FileInfo(ModelDownloader.PathFor(m, source)).Length)), source, folder));

            // Les boîtes de dialogue ont laissé le temps d'ouvrir une discussion ou de lancer un scan.
            if (!CanSwitch())
            {
                return;
            }

            IReadOnlyList<string> left = [];
            if (move)
            {
                DownloadText = Loc.Get("Ai.Moving");
                using var progress = new ThrottledProgress<DownloadProgress>(
                    p =>
                    {
                        if (p.Total is { } t and > 0)
                        {
                            DownloadPercent = 100.0 * p.Received / t;
                            DownloadText = Loc.Format("Ai.MoveProgress", Gb(p.Received), Gb(t), DownloadPercent.ToString("0", CultureInfo.CurrentCulture));
                        }
                    },
                    TimeSpan.FromMilliseconds(250));
                var ct = _downloadCts.Token;
                left = await Task.Run(() => ModelFolder.MoveAsync(models, source, folder, () => _env.SetModelsDirectory(folder), progress, ct), ct);
            }
            else
            {
                _env.SetModelsDirectory(folder);
            }

            _env.NotifyModelsDirectoryChanged();
            RefreshModelsDirectory();
            await RefreshAsync();
            SetStatus(
                left.Count > 0 ? Loc.Format("Ai.FolderDoneOldLeft", folder, string.Join(", ", left))
                : models.Count > 0 && !move ? Loc.Format("Ai.FolderDoneNotMoved", folder, source)
                : Loc.Format("Ai.FolderDone", folder));
        }
        catch (OperationCanceledException)
        {
            SetStatus(Loc.Get("Ai.MoveCancelled"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            SetStatus(ex is DatabaseException ? ex.Message : Loc.Format("Ai.FolderFailed", ex.Message), error: true);
        }
        finally
        {
            DownloadText = null;
            IsDownloading = false;
            _downloadCts.Dispose();
            _downloadCts = null;
        }
    }

    /// <summary>Relit l'état du dossier des modèles et des modèles installés.</summary>
    public void RefreshModelsDirectory()
    {
        OnPropertyChanged(nameof(ModelsDirectory));
        OnPropertyChanged(nameof(HasCustomModelsDirectory));
        OnPropertyChanged(nameof(ModelsDirectoryWarning));
        foreach (var model in Catalog)
        {
            model.Installed = File.Exists(ModelDownloader.PathFor(model.Model, _env.ModelsDirectory));
        }

        DownloadCommand.NotifyCanExecuteChanged();
    }

    private bool CanCancelDownload() => IsDownloading;

    [RelayCommand(CanExecute = nameof(CanCancelDownload))]
    private void CancelDownload() => _downloadCts?.Cancel();

    internal static string Gb(long bytes) =>
        Loc.Format("Common.Gb", (bytes / (double)ModelCatalog.GiB).ToString("0.0", Strings.EffectiveCulture));
}

/// <summary>Couleur de l'état d'un fournisseur (vert disponible, gris sinon).</summary>
public sealed class AvailabilityBrush : Avalonia.Data.Converters.IValueConverter
{
    public static AvailabilityBrush Instance { get; } = new();

    private static readonly Avalonia.Media.IBrush Ok = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#1E8449"));
    private static readonly Avalonia.Media.IBrush Off = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#7F8C8D"));

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value is true ? Ok : Off;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}
