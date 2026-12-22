using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ScriptDeepView.Analyzers;
using ScriptDeepView.Application;
using ScriptDeepView.Application.Reporting;
using ScriptDeepView.Core.Localization;
using ScriptDeepView.Core.Model;
using ScriptDeepView.Desktop.Localization;
using ScriptDeepView.Desktop.Services;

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
    public string Path => File.Path;

    public string FileName => System.IO.Path.GetFileName(File.Path.Replace("!/", "/", StringComparison.Ordinal));

    public string SeverityLabel => Strings.ForEnum(Severity);

    public string CategoryLabel => Strings.ForEnum(Category);

    public string LanguageLabel => ResultsViewModel.LanguageLabel(File.Language) + (File.LanguageVersion is null ? string.Empty : " " + File.LanguageVersion);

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

    public IReadOnlyList<Choice<Severity>> SeverityChoices { get; }

    public IReadOnlyList<Choice<FindingCategory?>> CategoryChoices { get; }

    public ObservableCollection<Choice<string?>> LanguageChoices { get; } = [];

    public ObservableCollection<FindingRow> Findings { get; } = [];

    /// <summary>Compteurs par gravité du scan affiché (pastilles de synthèse).</summary>
    public ObservableCollection<SeverityTotal> SeverityTotals { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasReport))]
    [NotifyCanExecuteChangedFor(nameof(ExportCommand))]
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

    [ObservableProperty]
    public partial string? CountText { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    [NotifyCanExecuteChangedFor(nameof(CopyPathCommand))]
    [NotifyCanExecuteChangedFor(nameof(TeachLanguageCommand))]
    public partial FindingRow? Selected { get; set; }

    public bool HasSelection => Selected is not null;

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
        try
        {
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

        SeverityTotals.Clear();
        foreach (var (sev, count) in report.Totals.BySeverity)
        {
            if (Enum.TryParse<Severity>(sev, out var s))
            {
                SeverityTotals.Add(new SeverityTotal(sev, $"{Strings.ForEnum(s)} : {count.ToString(culture)}"));
            }
        }

        _all = [.. BuildRows(report)];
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
                    review is null ? null : $"{Strings.TryGet("Enum.AiVerdict." + review.Verdict) ?? review.Verdict} : {review.Explanation}");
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
                    null);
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
                && (search.Length == 0
                    || r.Path.Contains(search, StringComparison.OrdinalIgnoreCase)
                    || r.RuleId.Contains(search, StringComparison.OrdinalIgnoreCase)
                    || r.Title.Contains(search, StringComparison.OrdinalIgnoreCase)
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

        CountText = Loc.Format("Results.Count", filtered.Count, _all.Count);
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

        var ext = ReportExporter.Extension(f);
        var path = await _dialogs.SaveFileAsync(Loc.Get("Results.ExportTitle"), $"scriptdeepview-scan-{Report.ScanId}.{ext}", ext);
        if (path is null)
        {
            return;
        }

        try
        {
            var written = await ReportExporter.WriteFileAsync(Report, f, path);
            SetStatus(Loc.Format("Results.Exported", written));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SetStatus(Loc.Format("Common.Error", ex.Message), error: true);
        }
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private Task CopyPathAsync() => Selected is null ? Task.CompletedTask : _dialogs.CopyToClipboardAsync(Selected.Path);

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
