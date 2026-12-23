using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ScriptDeepView.AI.Analysis;
using ScriptDeepView.Analyzers;
using ScriptDeepView.Application;
using ScriptDeepView.Application.Reporting;
using ScriptDeepView.Core.Localization;
using ScriptDeepView.Core.Model;
using ScriptDeepView.Desktop.Localization;
using ScriptDeepView.Desktop.Services;
using ScriptDeepView.Storage;
using ScriptDeepView.Storage.Entities;

namespace ScriptDeepView.Desktop.ViewModels;

/// <summary>Ligne du tableau des constats (statiques ou proposés par l'IA).</summary>
public sealed record FindingRow(
    FileReport File,
    string RuleId,
    Severity Severity,
    FindingCategory Category,
    int Line,
    string Title,
    string Fix,
    string Snippet,
    bool FromAi,
    string? Review)
{
    /// <summary>Statut et commentaire de l'utilisateur.</summary>
    public AnnotationViewModel Annotation { get; init; } = new(null, null, null);

    public ScriptItemViewModel? Script { get; init; }

    /// <summary>Case du constat, propre à cette ligne.</summary>
    public FindingCheck? Check { get; init; }

    public string Path => File.Path;

    public string FileName => System.IO.Path.GetFileName(File.Path.Replace("!/", "/", StringComparison.Ordinal));

    public string SeverityLabel => Strings.ForEnum(Severity);

    public string CategoryLabel => Strings.ForEnum(Category);

    public string LanguageLabel => ResultsViewModel.LanguageLabel(File.Language) + (File.LanguageVersion is null ? string.Empty : " " + File.LanguageVersion);

    /// <summary>Signature du script, en une phrase ; <c>null</c> si elle n'a pas été contrôlée.</summary>
    public string? SignatureText => File.Signature is { } s ? Strings.Get("Report.Signature") + " " + s.Description : null;

    /// <summary>Nombre d'avis de l'utilisateur dont l'IA s'est servie pour juger ce constat.</summary>
    public string? ExamplesText => Review is not null && File.Ai?.UserExamples is { } n ? Strings.Format("Report.AiExamples", n) : null;

    public string Source => FromAi ? Loc.Get("Results.SourceAi") : Loc.Get("Results.SourceStatic");

    /// <summary>Clé de style de la pastille de gravité.</summary>
    public string SeverityClass => Severity.ToString();
}

/// <summary>Compteur d'une gravité (pastille de synthèse).</summary>
public sealed record SeverityTotal(string Severity, string Label);

/// <summary>Écran « Résultats » : constats d'un scan, filtres, détail, aperçu et export.</summary>
public sealed partial class ResultsViewModel : ViewModelBase
{
    private readonly AppEnvironment _env;
    private readonly IDialogService _dialogs;
    private List<FindingRow> _all = [];
    private List<ScriptItemViewModel> _scripts = [];
    private StaticAnalyzer? _analyzer;
    private CancellationTokenSource? _previewCts;

    public ResultsViewModel(AppEnvironment env, IDialogService dialogs)
    {
        _env = env;
        _dialogs = dialogs;
        SeverityChoices = [.. Enum.GetValues<Severity>().Select(s => new Choice<Severity>(s, Strings.ForEnum(s)))];
        CategoryChoices = [new Choice<FindingCategory?>(null, Loc.Get("Common.All")), .. Enum.GetValues<FindingCategory>().Select(c => new Choice<FindingCategory?>(c, Strings.ForEnum(c)))];
        MinSeverity = SeverityChoices[0];
        Category = CategoryChoices[0];
        LanguageChoices.Add(new Choice<string?>(null, Loc.Get("Common.All")));
        Language = LanguageChoices[0];
    }

    /// <summary>Demande d'indiquer le langage d'un fichier (écran « Langages »).</summary>
    public event EventHandler<string>? TeachLanguageRequested;

    /// <summary>Demande d'analyse des scripts cochés (écran « Scanner », qui affiche l'avancement).</summary>
    public event EventHandler<SelectionRequest>? AnalyzeRequested;

    /// <summary>Demande d'ouverture d'une discussion avec le modèle.</summary>
    public event EventHandler<ChatRequest>? ChatRequested;

    /// <summary>Demande d'une correction proposée par l'IA.</summary>
    public event EventHandler<FixRequest>? FixRequested;

    /// <summary>Indique si un scan est en cours : rien n'est alors effacé.</summary>
    public Func<bool> IsScanRunning { get; set; } = () => false;

    public IReadOnlyList<Choice<Severity>> SeverityChoices { get; }

    public IReadOnlyList<Choice<FindingCategory?>> CategoryChoices { get; }

    public ObservableCollection<Choice<string?>> LanguageChoices { get; } = [];

    public ObservableCollection<FindingRow> Findings { get; } = [];

    /// <summary>Scripts du scan (filtrés par le texte et le langage), avec ou sans constat.</summary>
    public ObservableCollection<ScriptItemViewModel> Scripts { get; } = [];

    /// <summary>Compteurs par gravité du scan affiché (pastilles de synthèse).</summary>
    public ObservableCollection<SeverityTotal> SeverityTotals { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasReport))]
    [NotifyCanExecuteChangedFor(nameof(ExportCommand))]
    [NotifyCanExecuteChangedFor(nameof(DeleteScanCommand))]
    public partial ScanReport? Report { get; set; }

    public bool HasReport => Report is not null;

    [ObservableProperty]
    public partial string? Header { get; set; }

    [ObservableProperty]
    public partial Choice<Severity> MinSeverity { get; set; }

    [ObservableProperty]
    public partial Choice<FindingCategory?> Category { get; set; }

    [ObservableProperty]
    public partial Choice<string?> Language { get; set; }

    [ObservableProperty]
    public partial string SearchText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IncludeAi { get; set; } = true;

    /// <summary>Affiche et exporte aussi les constats marqués « faux positif ».</summary>
    [ObservableProperty]
    public partial bool ShowFalsePositives { get; set; }

    /// <summary>Limite l'export aux scripts cochés.</summary>
    [ObservableProperty]
    public partial bool ExportSelectionOnly { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasChecked))]
    [NotifyPropertyChangedFor(nameof(CheckedText))]
    [NotifyCanExecuteChangedFor(nameof(AnalyzeCommand))]
    [NotifyCanExecuteChangedFor(nameof(DeleteCheckedCommand))]
    [NotifyCanExecuteChangedFor(nameof(UncheckAllCommand))]
    public partial int CheckedCount { get; set; }

    public bool HasChecked => CheckedCount > 0;

    public string CheckedText => CheckedCount == 0 ? Loc.Get("Results.NoneChecked") : Loc.Format("Results.Checked", _scripts.Sum(s => s.CheckedFindings), CheckedCount);

    /// <summary>Scan complet d'où vient la sélection affichée, pour y revenir.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSource))]
    [NotifyPropertyChangedFor(nameof(SourceText))]
    public partial long? SourceScanId { get; set; }

    public bool HasSource => SourceScanId is not null;

    public string? SourceText => SourceScanId is { } id ? Loc.Format("Results.BackToSource", id) : null;

    [ObservableProperty]
    public partial string? CountText { get; set; }

    /// <summary>Message affiché à la place du tableau des constats quand les filtres n'en laissent aucun.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanShowScripts))]
    public partial string? EmptyText { get; set; }

    public bool CanShowScripts => EmptyText is not null && Scripts.Count > 0;

    [RelayCommand]
    private void ShowScripts() => SelectedTab = 1;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    [NotifyCanExecuteChangedFor(nameof(CopyPathCommand))]
    [NotifyCanExecuteChangedFor(nameof(TeachLanguageCommand))]
    [NotifyCanExecuteChangedFor(nameof(ChatAboutFindingCommand))]
    [NotifyCanExecuteChangedFor(nameof(SetFindingStatusCommand))]
    [NotifyCanExecuteChangedFor(nameof(ProposeFixCommand))]
    [NotifyCanExecuteChangedFor(nameof(IgnoreRuleCommand))]
    public partial FindingRow? Selected { get; set; }

    public bool HasSelection => Selected is not null;

    /// <summary>Script sélectionné dans l'onglet « Scripts ».</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ChatAboutScriptCommand))]
    [NotifyCanExecuteChangedFor(nameof(ShowScriptFindingsCommand))]
    public partial ScriptItemViewModel? SelectedScript { get; set; }

    /// <summary>Onglet affiché : 0 = constats, 1 = scripts.</summary>
    [ObservableProperty]
    public partial int SelectedTab { get; set; }

    /// <summary>Description de la fonction du script par l'IA (fichier du constat sélectionné).</summary>
    [ObservableProperty]
    public partial string? AiSummary { get; set; }

    /// <summary>Extrait du script autour de la ligne du constat, secrets masqués.</summary>
    [ObservableProperty]
    public partial string? Preview { get; set; }

    [ObservableProperty]
    public partial string? PreviewNote { get; set; }

    /// <summary>Affiche le scan donné.</summary>
    public async Task LoadAsync(long scanId, CancellationToken ct = default)
    {
        IsBusy = true;
        SetStatus(null);
        SourceScanId = null;
        try
        {
            await FlushAnnotationsAsync();
            _analyzer = _env.CreateAnalyzer(out _);
            var analyzer = _analyzer;
            var report = await Task.Run(
                async () =>
                {
                    await using var store = await _env.OpenStoreAsync(ct).ConfigureAwait(false);
                    return await ScanReportBuilder.BuildAsync(store, scanId, analyzer.Describe, ct: ct).ConfigureAwait(false);
                },
                ct);
            if (report is null)
            {
                SetStatus(Loc.Format("Results.NotFound", scanId), error: true);
                return;
            }

            Show(report);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or Microsoft.Data.Sqlite.SqliteException)
        {
            SetStatus(Loc.Format("Common.Error", ex.Message), error: true);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Affiche un rapport déjà construit.</summary>
    public void Show(ScanReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        Report = report;
        var culture = Strings.EffectiveCulture;
        Header = Loc.Format(
            "Results.Header",
            report.ScanId,
            report.StartedAtUtc.ToLocalTime().ToString("g", culture),
            report.Totals.Files,
            report.Totals.Findings);
        if (report.AiProvider is not null)
        {
            Header += " · " + Loc.Format("Results.HeaderAi", report.AiProvider, report.AiModel);
        }

        _scripts = [.. report.Files.Select(f => new ScriptItemViewModel(f, UpdateChecked))];
        UpdateChecked();
        // Un même chemin n'apparaît normalement qu'une fois par scan ; une archive peut contenir deux entrées de même nom.
        var byFile = new Dictionary<object, ScriptItemViewModel>(ReferenceEqualityComparer.Instance);
        foreach (var s in _scripts)
        {
            byFile[s.File] = s;
        }

        _all = [.. BuildRows(report).Select(r => r with { Script = byFile[r.File], Check = byFile[r.File].AddFinding() })];
        foreach (var row in _all)
        {
            row.Annotation.Changed += (_, _) => OnAnnotationChanged(row);
            row.Script!.AddRow(row);
        }

        foreach (var s in _scripts)
        {
            s.UpdateRisk();
        }

        var current = Language.Value;
        LanguageChoices.Clear();
        LanguageChoices.Add(new Choice<string?>(null, Loc.Get("Common.All")));
        foreach (var lang in report.Files.Select(f => f.Language).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            LanguageChoices.Add(new Choice<string?>(lang, LanguageLabel(lang)));
        }

        Language = LanguageChoices.FirstOrDefault(c => c.Value == current) ?? LanguageChoices[0];
        ApplyFilters();
    }

    internal static IEnumerable<FindingRow> BuildRows(ScanReport report)
    {
        foreach (var file in report.Files)
        {
            foreach (var f in file.Findings)
            {
                var review = file.Ai?.Reviews.FirstOrDefault(r => r.RuleId == f.RuleId && r.Line == f.Line);
                yield return new FindingRow(
                    file,
                    f.RuleId,
                    Enum.Parse<Severity>(f.Severity),
                    Enum.Parse<FindingCategory>(f.Category),
                    f.Line,
                    f.Title,
                    f.Fix,
                    f.Snippet,
                    FromAi: false,
                    review is null ? null : $"{Strings.TryGet("Enum.AiVerdict." + review.Verdict) ?? review.Verdict} : {review.Explanation}")
                {
                    Annotation = new AnnotationViewModel(f.Key, f.UserStatus, f.UserComment) { ExclusionReason = f.ExclusionReason, AiDoubt = review?.Verdict == nameof(AiVerdict.FalsePositive) },
                };
            }

            foreach (var a in file.Ai?.Findings ?? [])
            {
                yield return new FindingRow(
                    file,
                    SarifReportWriter.AiRuleId,
                    Enum.TryParse<Severity>(a.Severity, out var s) ? s : Severity.Info,
                    Enum.TryParse<FindingCategory>(a.Category, out var c) ? c : FindingCategory.Security,
                    a.Line,
                    a.Title,
                    a.Fix,
                    a.Explanation,
                    FromAi: true,
                    null)
                {
                    Annotation = new AnnotationViewModel(a.Key, a.UserStatus, a.UserComment),
                };
            }
        }
    }

    /// <summary>Applique les filtres : gravité minimale, famille, langage, texte (chemin, règle, titre, extrait), constats de l'IA.</summary>
    public void ApplyFilters()
    {
        var search = SearchText.Trim();
        var filtered = _all.Where(r =>
                r.Severity >= MinSeverity.Value
                && (Category.Value is null || r.Category == Category.Value)
                && (Language.Value is null || r.File.Language == Language.Value)
                && (IncludeAi || !r.FromAi)
                && (ShowFalsePositives || !r.Annotation.IsDismissed)
                && (search.Length == 0
                    || r.Path.Contains(search, StringComparison.OrdinalIgnoreCase)
                    || r.RuleId.Contains(search, StringComparison.OrdinalIgnoreCase)
                    || r.Title.Contains(search, StringComparison.OrdinalIgnoreCase)
                    || r.Annotation.StatusLabel.Contains(search, StringComparison.OrdinalIgnoreCase)
                    || r.Snippet.Contains(search, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(r => r.Severity)
            .ThenBy(r => r.Path, StringComparer.Ordinal)
            .ThenBy(r => r.Line)
            .ToList();

        Findings.Clear();
        foreach (var r in filtered)
        {
            Findings.Add(r);
        }

        Scripts.Clear();
        foreach (var s in _scripts.Where(s =>
            (Language.Value is null || s.File.Language == Language.Value)
            && (search.Length == 0 || s.Path.Contains(search, StringComparison.OrdinalIgnoreCase) || (s.Summary?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false)
                || (s.SignatureLabel?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false)))
            .OrderByDescending(s => s.RiskValue)
            .ThenBy(s => s.Path, StringComparer.Ordinal))
        {
            Scripts.Add(s);
        }

        UpdateTotals();
    }

    /// <summary>Compteurs affichés ; les faux positifs masqués n'y figurent pas.</summary>
    private void UpdateTotals()
    {
        var hidden = ShowFalsePositives ? 0 : _all.Count(r => r.Annotation.IsFalsePositive);
        CountText = Loc.Format("Results.Count", Findings.Count, _all.Count);
        var fromAi = _all.Count(r => r.FromAi);
        if (fromAi > 0)
        {
            // L'en-tête et les pastilles ne comptent que les règles.
            CountText += " (" + Loc.Format("Results.CountSources", _all.Count - fromAi, fromAi) + ")";
        }

        EmptyText = Report is null || Findings.Count > 0 ? null
            : Scripts.Count > 0 ? Loc.Format("Results.NoFindingButScripts", Scripts.Count)
            : Loc.Get("Results.NoFinding");
        if (hidden > 0)
        {
            CountText += " · " + Loc.Format("Results.HiddenFalsePositives", hidden);
        }

        var excluded = ShowFalsePositives ? 0 : _all.Count(r => r.Annotation is { IsFalsePositive: false, ExclusionReason: not null });
        if (excluded > 0)
        {
            CountText += " · " + Loc.Format("Results.HiddenExclusions", excluded);
        }

        SeverityTotals.Clear();
        foreach (var s in Enum.GetValues<Severity>().Reverse())
        {
            var count = _all.Count(r => !r.FromAi && r.Severity == s && (ShowFalsePositives || !r.Annotation.IsDismissed));
            SeverityTotals.Add(new SeverityTotal(s.ToString(), $"{Strings.ForEnum(s)} : {count.ToString(Strings.EffectiveCulture)}"));
        }
    }

    private bool _checkingMany;

    private void UpdateChecked()
    {
        if (_checkingMany)
        {
            return;
        }

        CheckedCount = _scripts.Count(s => s.IsSelected);
        OnPropertyChanged(nameof(CheckedText));
        if (CheckedCount == 0)
        {
            ExportSelectionOnly = false;
        }
    }

    /// <summary>Coche les scripts affichés dans la liste (filtres compris).</summary>
    [RelayCommand]
    private void CheckAll()
    {
        SetChecked(Scripts, true);
    }

    [RelayCommand(CanExecute = nameof(HasChecked))]
    private void UncheckAll()
    {
        SetChecked(_scripts, false);
    }

    private void SetChecked(IEnumerable<ScriptItemViewModel> scripts, bool value)
    {
        _checkingMany = true;
        foreach (var s in scripts)
        {
            s.IsChecked = value;
        }

        _checkingMany = false;
        UpdateChecked();
    }

    /// <summary>Analyse les scripts cochés, avec (<c>ai</c>) ou sans IA.</summary>
    [RelayCommand(CanExecute = nameof(HasChecked))]
    private void Analyze(string? mode)
    {
        if (Report is null)
        {
            return;
        }

        if (IsScanRunning())
        {
            SetStatus(Loc.Get("Results.ScanRunning"), error: true);
            return;
        }

        AnalyzeRequested?.Invoke(this, new SelectionRequest(SourceScanId ?? Report.ScanId, [.. _scripts.Where(s => s.IsSelected).Select(s => s.File)], mode == "ai"));
    }

    [RelayCommand]
    private Task BackToSourceAsync() => SourceScanId is { } id ? LoadAsync(id) : Task.CompletedTask;

    // ---- Statuts et commentaires -------------------------------------------------------------------------------------

    private readonly Dictionary<string, FindingAnnotationEntity> _pending = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _saving = new(1, 1);
    private int _saveVersion;

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void SetFindingStatus(string? status)
    {
        if (Selected is not null && Enum.TryParse<FindingStatus>(status, out var s))
        {
            Selected.Annotation.Status = s;
        }
    }

    private void OnAnnotationChanged(FindingRow row)
    {
        if (row.Annotation.Key is not { } key)
        {
            return;
        }

        lock (_pending)
        {
            _pending[key] = new FindingAnnotationEntity
            {
                Key = key,
                Path = row.Path,
                RuleId = row.RuleId,
                Status = row.Annotation.Status,
                Comment = row.Annotation.Comment.Trim(),
                // Le titre d'un constat de l'IA le résume ; pour une règle, c'est le code qui compte.
                Example = row.FromAi ? row.Title : row.Snippet,
                Language = Enum.TryParse<ScriptLanguage>(row.File.Language, out var language) ? language : null,
            };
        }

        // Le constat reste affiché jusqu'au prochain filtre : on peut encore le commenter ou revenir en arrière.
        row.Script?.UpdateRisk();
        UpdateTotals();
        _ = SaveSoonAsync(++_saveVersion);
    }

    /// <summary>Enregistre après une courte pause dans la saisie.</summary>
    private async Task SaveSoonAsync(int version)
    {
        await Task.Delay(400);
        if (version == _saveVersion)
        {
            await FlushAnnotationsAsync();
        }
    }

    /// <summary>Enregistre les avis en attente ; une erreur est affichée et les avis restent en attente.</summary>
    public async Task FlushAnnotationsAsync()
    {
        try
        {
            await Task.Run(WritePendingAsync);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or Microsoft.Data.Sqlite.SqliteException or Microsoft.EntityFrameworkCore.DbUpdateException)
        {
            SetStatus(Loc.Format("Results.AnnotationFailed", ex.Message), error: true);
        }
    }

    /// <summary>Écriture seule, sans toucher à l'affichage (utilisable à la fermeture de la fenêtre).</summary>
    internal async Task WritePendingAsync()
    {
        await _saving.WaitAsync().ConfigureAwait(false);
        try
        {
            List<FindingAnnotationEntity> batch;
            lock (_pending)
            {
                batch = [.. _pending.Values];
            }

            if (batch.Count == 0)
            {
                return;
            }

            await using var store = await _env.OpenStoreAsync().ConfigureAwait(false);
            foreach (var a in batch)
            {
                await store.SaveAnnotationAsync(a).ConfigureAwait(false);
                lock (_pending)
                {
                    // Conservé s'il a été modifié entre-temps.
                    if (_pending.TryGetValue(a.Key, out var latest) && ReferenceEquals(latest, a))
                    {
                        _pending.Remove(a.Key);
                    }
                }
            }
        }
        finally
        {
            _saving.Release();
        }
    }

    // ---- Règles ignorées ---------------------------------------------------------------------------------------------

    /// <summary>Un constat de l'IA ne vient pas d'une règle : il peut seulement être marqué « faux positif ».</summary>
    private bool CanIgnoreRule() => Selected is { FromAi: false, Annotation.ExclusionReason: null };

    /// <summary>Ignore la règle du constat sélectionné dans son fichier ou un de ses dossiers, avec un motif.</summary>
    [RelayCommand(CanExecute = nameof(CanIgnoreRule))]
    private async Task IgnoreRuleAsync()
    {
        if (Selected is not { } row || Report is not { } report)
        {
            return;
        }

        var ignore = new IgnoreRuleViewModel(row.RuleId, row.Title, row.Path, report.Roots);
        if (!await _dialogs.AskIgnoreRuleAsync(ignore) || !ignore.CanConfirm)
        {
            return;
        }

        try
        {
            await Task.Run(async () =>
            {
                await using var store = await _env.OpenStoreAsync().ConfigureAwait(false);
                await store.SaveExclusionAsync(ignore.ToEntity()).ConfigureAwait(false);
            });
            var before = _all.Count(r => r.Annotation.ExclusionReason is not null);
            await RefreshExclusionsAsync();
            SetStatus(Loc.Format("Results.RuleIgnored", row.RuleId, _all.Count(r => r.Annotation.ExclusionReason is not null) - before));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or Microsoft.Data.Sqlite.SqliteException or Microsoft.EntityFrameworkCore.DbUpdateException)
        {
            SetStatus(Loc.Format("Common.Error", ex.Message), error: true);
        }
    }

    /// <summary>Relit les règles ignorées et met à jour les constats affichés, sans perdre la sélection.</summary>
    public async Task RefreshExclusionsAsync()
    {
        if (Report is null)
        {
            return;
        }

        RuleExclusions exclusions;
        try
        {
            exclusions = new RuleExclusions(await Task.Run(async () =>
            {
                await using var store = await _env.OpenStoreAsync().ConfigureAwait(false);
                return await store.ListExclusionsAsync().ConfigureAwait(false);
            }));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or Microsoft.Data.Sqlite.SqliteException)
        {
            SetStatus(Loc.Format("Common.Error", ex.Message), error: true);
            return;
        }

        foreach (var row in _all.Where(r => !r.FromAi))
        {
            row.Annotation.ExclusionReason = exclusions.Find(row.Path, row.RuleId)?.Reason;
        }

        foreach (var s in _scripts)
        {
            s.UpdateRisk();
        }

        ApplyFilters();
        IgnoreRuleCommand.NotifyCanExecuteChanged();
    }

    // ---- Effacement (base seulement, jamais les fichiers) ------------------------------------------------------------

    [RelayCommand(CanExecute = nameof(HasChecked))]
    private async Task DeleteCheckedAsync()
    {
        if (Report is not { } report)
        {
            return;
        }

        var paths = _scripts.Where(s => s.IsSelected).Select(s => s.Path).ToList();
        var source = SourceScanId;
        if (await DeleteAsync(Loc.Format("Results.DeleteCheckedConfirm", paths.Count, report.ScanId), store => store.DeleteFilesAsync(report.ScanId, paths)))
        {
            await LoadAsync(report.ScanId);
            SourceScanId = source;
            SetStatus(Loc.Format("Results.DeletedChecked", paths.Count));
        }
    }

    [RelayCommand(CanExecute = nameof(HasReport))]
    private async Task DeleteScanAsync()
    {
        if (Report is { } report && await DeleteAsync(Loc.Format("History.DeleteConfirm", report.ScanId), store => store.DeleteScanAsync(report.ScanId)))
        {
            Clear();
            SetStatus(Loc.Format("History.Deleted", report.ScanId));
        }
    }

    [RelayCommand]
    private async Task DeleteAllAsync()
    {
        if (await DeleteAsync(Loc.Get("History.DeleteAllConfirm"), store => store.DeleteAllScansAsync()))
        {
            Clear();
            SetStatus(Loc.Get("History.DeletedAll"));
        }
    }

    private async Task<bool> DeleteAsync(string question, Func<ScanStore, Task> delete)
    {
        if (IsScanRunning())
        {
            SetStatus(Loc.Get("Results.ScanRunning"), error: true);
            return false;
        }

        if (!await _dialogs.ConfirmAsync(Loc.Get("Results.DeleteTitle"), question))
        {
            return false;
        }

        try
        {
            await FlushAnnotationsAsync();
            await Task.Run(async () =>
            {
                await using var store = await _env.OpenStoreAsync().ConfigureAwait(false);
                await delete(store).ConfigureAwait(false);
            });
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or Microsoft.Data.Sqlite.SqliteException)
        {
            SetStatus(Loc.Format("Common.Error", ex.Message), error: true);
            return false;
        }
    }

    /// <summary>Un scan (ou tous, si <c>null</c>) a été effacé ailleurs : ne plus l'afficher.</summary>
    public void OnScanDeleted(long? scanId)
    {
        if (scanId is null || Report?.ScanId == scanId)
        {
            Clear();
        }
        else if (SourceScanId == scanId)
        {
            SourceScanId = null;
        }
    }

    private void Clear()
    {
        Selected = null;
        SelectedScript = null;
        Report = null;
        Header = null;
        SourceScanId = null;
        _all = [];
        _scripts = [];
        Findings.Clear();
        Scripts.Clear();
        UpdateChecked();
        SeverityTotals.Clear();
        CountText = null;
        SetStatus(null);
    }

    partial void OnMinSeverityChanged(Choice<Severity> value) => ApplyFilters();

    partial void OnCategoryChanged(Choice<FindingCategory?> value) => ApplyFilters();

    partial void OnLanguageChanged(Choice<string?> value)
    {
        if (value is not null)
        {
            ApplyFilters();
        }
    }

    partial void OnSearchTextChanged(string value) => ApplyFilters();

    partial void OnIncludeAiChanged(bool value) => ApplyFilters();

    partial void OnShowFalsePositivesChanged(bool value) => ApplyFilters();

    partial void OnSelectedChanged(FindingRow? value)
    {
        AiSummary = value?.File.Ai is { } ai
            ? (ai.Risk is null ? ai.Summary : $"[{Strings.TryGet("Enum.Severity." + ai.Risk) ?? ai.Risk}] {ai.Summary}")
            : null;
        _ = LoadPreviewAsync(value);
    }

    private async Task LoadPreviewAsync(FindingRow? row)
    {
        if (_previewCts is not null)
        {
            await _previewCts.CancelAsync();
            _previewCts.Dispose();
        }

        _previewCts = new CancellationTokenSource();
        var ct = _previewCts.Token;
        Preview = null;
        PreviewNote = null;
        if (row is null)
        {
            return;
        }

        var analyzer = _analyzer ??= _env.CreateAnalyzer(out _);
        try
        {
            var result = await Task.Run(() => ScriptPreview.LoadAsync(row.Path, row.File.Sha256, analyzer, ct: ct), ct);
            if (ct.IsCancellationRequested)
            {
                return;
            }

            if (result.Text is null)
            {
                PreviewNote = Loc.Get("Results.Preview." + result.Reason);
                return;
            }

            Preview = Excerpt(result.Text, row.Line, 8);
            PreviewNote = result.Changed ? Loc.Get("Results.Preview.Changed") : null;
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>Lignes autour de <paramref name="line"/>, numérotées ; la ligne visée est marquée par ►.</summary>
    internal static string Excerpt(string text, int line, int context)
    {
        var lines = text.Split('\n');
        if (line <= 0)
        {
            line = 1;
        }

        var from = Math.Max(1, line - context);
        var to = Math.Min(lines.Length, line + context);
        var width = to.ToString(CultureInfo.InvariantCulture).Length;
        var sb = new StringBuilder();
        for (var i = from; i <= to; i++)
        {
            sb.Append(i == line ? "► " : "  ")
              .Append(i.ToString(CultureInfo.InvariantCulture).PadLeft(width))
              .Append("  ")
              .Append(lines[i - 1].TrimEnd('\r'))
              .Append('\n');
        }

        return sb.ToString();
    }

    private bool CanExport() => Report is not null;

    [RelayCommand(CanExecute = nameof(CanExport))]
    private async Task ExportAsync(string? format)
    {
        if (Report is null || !Enum.TryParse<ReportFormat>(format, ignoreCase: true, out var f))
        {
            return;
        }

        var selection = ExportSelectionOnly ? _scripts.Where(s => s.IsSelected).Select(s => s.Path).ToHashSet(StringComparer.Ordinal) : null;
        var selectedFindings = ExportSelectionOnly ? _all.Where(r => r.Check is { IsChecked: true }).Select(r => r.Annotation.Key).OfType<string>().ToHashSet(StringComparer.Ordinal) : null;
        var ext = ReportExporter.Extension(f);
        var path = await _dialogs.SaveFileAsync(Loc.Get("Results.ExportTitle"), $"scriptdeepview-scan-{Report.ScanId}{(selection is null ? string.Empty : "-selection")}-{DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture)}.{ext}", ext);
        if (path is null)
        {
            return;
        }

        try
        {
            // Relu depuis la base : le rapport contient les derniers statuts et commentaires.
            await FlushAnnotationsAsync();
            var shown = Report;
            var analyzer = _analyzer ??= _env.CreateAnalyzer(out _);
            var current = await Task.Run(async () =>
            {
                await using var store = await _env.OpenStoreAsync().ConfigureAwait(false);
                return await ScanReportBuilder.BuildAsync(store, shown.ScanId, analyzer.Describe).ConfigureAwait(false);
            });
            var written = await ReportExporter.WriteFileAsync(ReportFilter.Apply(current ?? shown, ShowFalsePositives, selection, selectedFindings), f, path);
            SetStatus(Loc.Format("Results.Exported", written));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or Microsoft.Data.Sqlite.SqliteException)
        {
            SetStatus(Loc.Format("Common.Error", ex.Message), error: true);
        }
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private Task CopyPathAsync() => Selected is null ? Task.CompletedTask : _dialogs.CopyToClipboardAsync(Selected.Path);

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void ChatAboutFinding()
    {
        if (Selected is { } row)
        {
            ChatRequested?.Invoke(this, new ChatRequest(row.File, ChatFindings(row.File), ToChatFinding(row)));
        }
    }

    /// <summary>Une signature rompue ne se corrige pas en réécrivant du code.</summary>
    private bool CanProposeFix() => Selected is not null && Selected.RuleId != Core.Signatures.ScriptSignature.RuleId;

    /// <summary>Demande à l'IA une correction du constat sélectionné ; le fichier n'est pas modifié.</summary>
    [RelayCommand(CanExecute = nameof(CanProposeFix))]
    private void ProposeFix()
    {
        if (Selected is not { } row)
        {
            return;
        }

        if (IsScanRunning())
        {
            SetStatus(Loc.Get("Results.ScanRunning"), error: true);
            return;
        }

        // Pour un constat de l'IA, l'extrait est son explication.
        var advice = row.FromAi ? $"{row.Snippet} {row.Fix}".Trim() : row.Fix;
        FixRequested?.Invoke(this, new FixRequest(row.File, row.RuleId, row.Title, row.Line, advice));
    }

    /// <summary>Affiche les constats du script sélectionné.</summary>
    [RelayCommand(CanExecute = nameof(HasSelectedScript))]
    private void ShowScriptFindings()
    {
        if (SelectedScript is { } script)
        {
            SearchText = script.Path;
            SelectedTab = 0;
            Selected = Findings.FirstOrDefault();
        }
    }

    private bool HasSelectedScript() => SelectedScript is not null;

    [RelayCommand(CanExecute = nameof(HasSelectedScript))]
    private void ChatAboutScript()
    {
        if (SelectedScript is { } script)
        {
            ChatRequested?.Invoke(this, new ChatRequest(script.File, ChatFindings(script.File), null));
        }
    }

    private List<ChatFinding> ChatFindings(FileReport file) => [.. _all.Where(r => ReferenceEquals(r.File, file) && r.Annotation.ExclusionReason is null).Select(ToChatFinding)];

    private static ChatFinding ToChatFinding(FindingRow r) =>
        new(r.RuleId, r.Title, r.Severity, r.Line, r.Annotation.IsToReview ? null : r.Annotation.StatusLabel, r.Annotation.Comment.Length == 0 ? null : r.Annotation.Comment);

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void TeachLanguage()
    {
        if (Selected is not null)
        {
            TeachLanguageRequested?.Invoke(this, Selected.Path);
        }
    }

    internal static string LanguageLabel(string language) => Strings.TryGet("Enum.ScriptLanguage." + language) ?? language;
}
