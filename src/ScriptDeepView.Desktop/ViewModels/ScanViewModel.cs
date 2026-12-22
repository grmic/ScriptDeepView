using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ScriptDeepView.Application;
using ScriptDeepView.Application.Reporting;
using ScriptDeepView.Application.Settings;
using ScriptDeepView.Core.Localization;
using ScriptDeepView.Desktop.Localization;
using ScriptDeepView.Desktop.Services;
using ScriptDeepView.Storage.Entities;

namespace ScriptDeepView.Desktop.ViewModels;

/// <summary>Emplacement à scanner, avec sa profondeur.</summary>
public sealed partial class FolderItemViewModel : ObservableObject
{
    private readonly Action _changed;

    public FolderItemViewModel(FolderSetting setting, Action changed)
    {
        _changed = changed;
        Path = setting.Path;
        Unlimited = setting.MaxDepth is null;
        Depth = setting.MaxDepth ?? 3;
    }

    public string Path { get; }

    /// <summary>Profondeur illimitée (tous les sous-dossiers).</summary>
    [ObservableProperty]
    public partial bool Unlimited { get; set; }

    /// <summary>Profondeur maximale : 0 = le dossier seul, 1 = ses sous-dossiers directs…</summary>
    [ObservableProperty]
    public partial decimal? Depth { get; set; }

    public FolderSetting ToSetting() => new(Path, Unlimited ? null : (int)Math.Clamp(Depth ?? 0, 0, 1000));

    partial void OnUnlimitedChanged(bool value) => _changed();

    partial void OnDepthChanged(decimal? value) => _changed();
}

/// <summary>Écran « Scanner » : emplacements, options, lancement et avancement.</summary>
public sealed partial class ScanViewModel : ViewModelBase
{
    private readonly AppEnvironment _env;
    private readonly IDialogService _dialogs;
    private CancellationTokenSource? _cts;
    private bool _loading;

    public ScanViewModel(AppEnvironment env, IDialogService dialogs)
    {
        _env = env;
        _dialogs = dialogs;
        Load(env.Settings);
        Folders.CollectionChanged += (_, _) =>
        {
            Save();
            StartCommand.NotifyCanExecuteChanged();
            OnPropertyChanged(nameof(HasFolders));
        };
    }

    /// <summary>Levé à la fin d'un scan (identifiant du scan enregistré).</summary>
    public event EventHandler<long>? ScanCompleted;

    public ObservableCollection<FolderItemViewModel> Folders { get; } = [];

    public bool HasFolders => Folders.Count > 0;

    [ObservableProperty]
    public partial bool Archives { get; set; }

    [ObservableProperty]
    public partial decimal? ArchiveDepth { get; set; }

    [ObservableProperty]
    public partial decimal? MaxFileSizeMb { get; set; }

    [ObservableProperty]
    public partial bool IncludeExtensionless { get; set; }

    [ObservableProperty]
    public partial bool UseDefaultExcludes { get; set; }

    /// <summary>Dossiers ignorés en plus de ceux par défaut, séparés par des virgules.</summary>
    [ObservableProperty]
    public partial string ExcludedDirectories { get; set; } = string.Empty;

    /// <summary>Motifs de fichiers ignorés (glob), séparés par des virgules.</summary>
    [ObservableProperty]
    public partial string ExcludePatterns { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool UseAi { get; set; }

    /// <summary>Réanalyse même les contenus déjà connus.</summary>
    [ObservableProperty]
    public partial bool Force { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    [NotifyCanExecuteChangedFor(nameof(CancelCommand))]
    public partial bool IsRunning { get; set; }

    [ObservableProperty]
    public partial string ProgressText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string? CurrentPath { get; set; }

    [ObservableProperty]
    public partial string? SummaryText { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenResultsCommand))]
    public partial long? LastScanId { get; set; }

    public ObservableCollection<string> Issues { get; } = [];

    /// <summary>Terminal intégré : déroulement du scan comme avec la ligne de commande.</summary>
    public TerminalLog Terminal { get; } = new();

    private readonly ConcurrentQueue<TerminalLine> _pending = new();

    public string DefaultExcludesHint { get; } = Loc.Format("Scan.DefaultExcludesHint", string.Join(", ", Core.Discovery.DiscoveryOptions.DefaultExcludedDirectories));

    /// <summary>Recharge les options depuis les réglages (après une modification ailleurs).</summary>
    public void Load(AppSettings s)
    {
        _loading = true;
        try
        {
            Folders.Clear();
            foreach (var f in s.Folders)
            {
                Folders.Add(new FolderItemViewModel(f, Save));
            }

            Archives = s.Archives;
            ArchiveDepth = s.ArchiveDepth;
            MaxFileSizeMb = (decimal)s.MaxFileSizeMb;
            IncludeExtensionless = s.IncludeExtensionless;
            UseDefaultExcludes = s.UseDefaultExcludes;
            ExcludedDirectories = string.Join(", ", s.ExcludedDirectories);
            ExcludePatterns = string.Join(", ", s.ExcludePatterns);
            UseAi = s.Ai.Enabled;
        }
        finally
        {
            _loading = false;
        }
    }

    [RelayCommand]
    private async Task AddFoldersAsync()
    {
        var picked = await _dialogs.PickFoldersAsync(Loc.Get("Scan.PickFolders"));
        AddPaths(picked);
    }

    [RelayCommand]
    private async Task AddFilesAsync()
    {
        var picked = await _dialogs.PickFilesAsync(Loc.Get("Scan.PickFiles"));
        AddPaths(picked);
    }

    /// <summary>Ajoute des emplacements (glisser-déposer, boîte de dialogue) en ignorant les doublons.</summary>
    public void AddPaths(IEnumerable<string> paths)
    {
        var comparer = OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;
        foreach (var p in paths)
        {
            if (string.IsNullOrWhiteSpace(p))
            {
                continue;
            }

            var full = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(p));
            if (Folders.Any(f => comparer.Equals(f.Path, full)))
            {
                continue;
            }

            Folders.Add(new FolderItemViewModel(new FolderSetting(full), Save));
        }
    }

    [RelayCommand]
    private void RemoveFolder(FolderItemViewModel? folder)
    {
        if (folder is not null)
        {
            Folders.Remove(folder);
        }
    }

    private bool CanStart() => !IsRunning && Folders.Count > 0;

    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task StartAsync()
    {
        Save();
        var settings = _env.Settings;
        var missing = settings.Folders.Where(f => !Directory.Exists(f.Path) && !File.Exists(f.Path)).Select(f => f.Path).ToList();
        if (missing.Count == settings.Folders.Count)
        {
            SetStatus(Loc.Get("Scan.NoExistingFolder"), error: true);
            return;
        }

        Issues.Clear();
        foreach (var m in missing)
        {
            Issues.Add(Loc.Format("Scan.MissingFolder", m));
        }

        SummaryText = null;
        SetStatus(null);
        Terminal.Clear();
        _pending.Clear();
        Terminal.Write(TerminalLog.CommandLine(settings, Force, UseAi), TerminalKind.Command);
        foreach (var m in missing)
        {
            Terminal.Write("! " + Loc.Format("Scan.MissingFolder", m), TerminalKind.Warning);
        }
        IsRunning = true;
        ProgressText = Loc.Get("Scan.Preparing");
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        AiScanOptions? ai = null;
        try
        {
            var analyzer = _env.CreateAnalyzer(out var ruleErrors);
            foreach (var e in ruleErrors)
            {
                Issues.Add(Loc.Format("Scan.RuleError", e.ToString()));
                Terminal.Write("! " + Loc.Format("Scan.RuleError", e.ToString()), TerminalKind.Warning);
            }

            if (UseAi)
            {
                ProgressText = Loc.Get("Scan.PreparingAi");
                var prepared = await AiSetup.PrepareAsync(settings.ToAiPreferences() with { Force = Force, ModelsDirectory = _env.ModelsDirectory }, analyzer, ct: ct);
                if (!prepared.Succeeded)
                {
                    Terminal.Write(prepared.Error ?? string.Empty, TerminalKind.Error);
                    SetStatus(prepared.Hint is null ? prepared.Error : $"{prepared.Error} {prepared.Hint}", error: true);
                    return;
                }

                ai = prepared.Options;
                foreach (var w in prepared.Warnings)
                {
                    Issues.Add(w);
                }

                Issues.Add(Loc.Format("Scan.AiUsing", prepared.ProviderName, prepared.Model));
                Terminal.Write(Loc.Format("Scan.AiUsing", prepared.ProviderName, prepared.Model), TerminalKind.Muted);
            }

            var request = new ScanRequest(settings.ToDiscoveryOptions() with { Roots = [.. settings.ToDiscoveryOptions().Roots.Where(r => !missing.Contains(r.Path))] }, Force, Ai: ai);
            using var throttled = new ThrottledProgress<ScanProgress>(ApplyProgress, TimeSpan.FromMilliseconds(150));
            var progress = new TerminalProgress(throttled, _pending);
            var service = new ScanService(analyzer);
            var (summary, report) = await Task.Run(
                async () =>
                {
                    await using var store = await _env.OpenStoreAsync(ct).ConfigureAwait(false);
                    var result = await service.RunAsync(request, store, progress, ct).ConfigureAwait(false);
                    var built = await ScanReportBuilder.BuildAsync(store, result.ScanId, analyzer.Describe, ct: CancellationToken.None).ConfigureAwait(false);
                    return (result, built);
                },
                CancellationToken.None);
            throttled.Flush();
            DrainTerminal();
            if (report is not null)
            {
                Terminal.WriteReport(report);
            }

            Terminal.WriteSummary(summary);
            ShowSummary(summary);
            LastScanId = summary.ScanId;
            ScanCompleted?.Invoke(this, summary.ScanId);
        }
        catch (OperationCanceledException)
        {
            DrainTerminal();
            Terminal.Write(Loc.Get("Terminal.Cancelled"), TerminalKind.Warning);
            SetStatus(Loc.Get("Scan.Cancelled"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or Microsoft.Data.Sqlite.SqliteException)
        {
            SetStatus(Loc.Format("Common.Error", ex.Message), error: true);
        }
        finally
        {
            (ai?.Analyzer.Provider as IDisposable)?.Dispose();
            IsRunning = false;
            CurrentPath = null;
            _cts.Dispose();
            _cts = null;
        }
    }

    private bool CanCancel() => IsRunning;

    [RelayCommand(CanExecute = nameof(CanCancel))]
    private void Cancel() => _cts?.Cancel();

    private bool CanOpenResults() => LastScanId is not null;

    [RelayCommand(CanExecute = nameof(CanOpenResults))]
    private void OpenResults()
    {
        if (LastScanId is { } id)
        {
            ScanCompleted?.Invoke(this, id);
        }
    }

    private void DrainTerminal()
    {
        while (_pending.TryDequeue(out var line))
        {
            Terminal.Write(line.Text, line.Kind);
        }
    }

    [RelayCommand]
    private Task CopyTerminalAsync() => _dialogs.CopyToClipboardAsync(Terminal.ToString());

    [RelayCommand]
    private void ClearTerminal() => Terminal.Clear();

    /// <summary>Transmet l'avancement à l'affichage limité en fréquence et note chaque fichier pour le terminal.</summary>
    private sealed class TerminalProgress(IProgress<ScanProgress> inner, ConcurrentQueue<TerminalLine> pending) : IProgress<ScanProgress>
    {
        private string? _lastAi;

        public void Report(ScanProgress value)
        {
            inner.Report(value);
            if (value.CurrentPath is { } path)
            {
                pending.Enqueue(new TerminalLine($"  {Loc.Get("Terminal.Analysing")}  {path}", TerminalKind.Muted));
            }
            else if (value.AiCurrent is { } ai && !string.Equals(ai, _lastAi, StringComparison.Ordinal))
            {
                _lastAi = ai;
                pending.Enqueue(new TerminalLine($"  {Loc.Get("Terminal.AiAnalysing")}  {ai}", TerminalKind.Muted));
            }
        }
    }

    private void ApplyProgress(ScanProgress p)
    {
        DrainTerminal();
        ProgressText = Loc.Format("Scan.Progress", p.Files, p.Findings, p.Reused, p.Errors);
        if (p.AiCurrent is not null)
        {
            ProgressText += " · " + Loc.Format("Scan.ProgressAi", p.AiAnalyzed);
        }

        CurrentPath = p.AiCurrent ?? p.CurrentPath ?? CurrentPath;
    }

    private void ShowSummary(ScanSummary s)
    {
        var culture = Strings.EffectiveCulture;
        SummaryText = Loc.Format(
            "Scan.Summary",
            s.ScanId,
            Strings.ForEnum(s.Status),
            s.Files,
            s.Findings,
            s.Reused,
            s.Errors,
            s.Duration.TotalSeconds.ToString("0.0", culture));
        if (s.AiAnalyzed > 0)
        {
            SummaryText += " " + Loc.Format("Scan.SummaryAi", s.AiAnalyzed);
        }

        if (s.Unknown > 0)
        {
            SummaryText += " " + Loc.Format("Scan.SummaryUnknown", s.Unknown);
        }

        ProgressText = string.Empty;
        foreach (var issue in s.Issues.Take(200))
        {
            var kind = Strings.TryGet("Issue." + issue.Kind) ?? issue.Kind;
            Issues.Add(string.IsNullOrEmpty(issue.Path) ? $"{kind} {issue.Detail}".Trim() : $"{kind} : {issue.Path}{(issue.Detail is null ? string.Empty : " (" + issue.Detail + ")")}");
        }

        if (s.Issues.Count > 200)
        {
            Issues.Add(Loc.Format("Scan.MoreIssues", (s.Issues.Count - 200).ToString(culture)));
        }

        if (s.Status == ScanStatus.Failed)
        {
            SetStatus(Loc.Get("Scan.Failed"), error: true);
        }
    }

    partial void OnArchivesChanged(bool value) => Save();

    partial void OnArchiveDepthChanged(decimal? value) => Save();

    partial void OnMaxFileSizeMbChanged(decimal? value) => Save();

    partial void OnIncludeExtensionlessChanged(bool value) => Save();

    partial void OnUseDefaultExcludesChanged(bool value) => Save();

    partial void OnExcludedDirectoriesChanged(string value) => Save();

    partial void OnExcludePatternsChanged(string value) => Save();

    partial void OnUseAiChanged(bool value) => Save();

    private void Save()
    {
        if (_loading)
        {
            return;
        }

        _env.UpdateSettings(s => s with
        {
            Folders = [.. Folders.Select(f => f.ToSetting())],
            Archives = Archives,
            ArchiveDepth = (int)(ArchiveDepth ?? 3),
            MaxFileSizeMb = (double)(MaxFileSizeMb ?? 5),
            IncludeExtensionless = IncludeExtensionless,
            UseDefaultExcludes = UseDefaultExcludes,
            ExcludedDirectories = Split(ExcludedDirectories),
            ExcludePatterns = Split(ExcludePatterns),
            Ai = s.Ai with { Enabled = UseAi },
        });
    }

    internal static string[] Split(string? text) =>
        [.. (text ?? string.Empty).Split([',', ';', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];

    internal static string FormatInt(int value) => value.ToString(CultureInfo.CurrentCulture);
}
