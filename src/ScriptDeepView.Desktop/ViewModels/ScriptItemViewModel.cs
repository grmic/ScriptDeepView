using CommunityToolkit.Mvvm.ComponentModel;
using ScriptDeepView.Application.Reporting;
using ScriptDeepView.Core.Localization;
using ScriptDeepView.Core.Model;
using ScriptDeepView.Desktop.Localization;
using ScriptDeepView.Storage.Entities;

namespace ScriptDeepView.Desktop.ViewModels;

/// <summary>Scripts à réanalyser, choisis dans l'écran « Résultats ».</summary>
/// <param name="SourceScanId">Scan complet d'où vient la sélection.</param>
public sealed record SelectionRequest(long SourceScanId, IReadOnlyList<FileReport> Files, bool WithAi);

/// <summary>Case à cocher d'un constat.</summary>
public sealed partial class FindingCheck(Action changed) : ObservableObject
{
    [ObservableProperty]
    public partial bool IsChecked { get; set; }

    partial void OnIsCheckedChanged(bool value) => changed();
}

/// <summary>
/// Script du scan affiché, que l'utilisateur peut cocher. Cocher un script coche tous ses constats ; cocher un seul constat
/// laisse les autres et place le script dans l'état intermédiaire.
/// </summary>
public sealed class ScriptItemViewModel(FileReport file, Action changed) : ObservableObject
{
    private readonly List<FindingCheck> _findings = [];
    private bool _updating;
    private bool? _isChecked = false;

    public FileReport File { get; } = file;

    public string Path => File.Path;

    public string FileName => System.IO.Path.GetFileName(File.Path.Replace("!/", "/", StringComparison.Ordinal));

    public string LanguageLabel => ResultsViewModel.LanguageLabel(File.Language);

    /// <summary>Constats retenus : ni faux positif, ni règle ignorée.</summary>
    public int FindingCount => _rows.Count(r => !r.Annotation.IsDismissed);

    private readonly List<FindingRow> _rows = [];

    /// <summary>Score de risque, avec les avis de l'utilisateur.</summary>
    public RiskScore Risk { get; private set; }

    public int RiskValue => Risk.Value;

    /// <summary>Clé de style de la pastille du score.</summary>
    public string RiskClass => (Risk.Level ?? Severity.Info).ToString();

    public string RiskText => Risk.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);

    public void AddRow(FindingRow row) => _rows.Add(row);

    /// <summary>Recalcule le score et le nombre de constats après un changement d'avis ou de règle ignorée.</summary>
    public void UpdateRisk()
    {
        Risk = RiskScore.Compute(_rows.Where(r => !r.Annotation.IsDismissed).Select(r => new RiskInput(r.Severity, r.Annotation.IsPositive, r.FromAi)));
        OnPropertyChanged(nameof(Risk));
        OnPropertyChanged(nameof(RiskValue));
        OnPropertyChanged(nameof(RiskClass));
        OnPropertyChanged(nameof(RiskText));
        OnPropertyChanged(nameof(FindingCount));
    }

    public string? Summary => File.Ai?.Summary;

    /// <summary>État de la signature ; vide si elle n'a pas été contrôlée.</summary>
    public string? SignatureLabel => File.Signature?.Label;

    /// <summary>Coché, décoché, ou <c>null</c> si seuls certains constats le sont.</summary>
    public bool? IsChecked
    {
        get => _isChecked;
        set
        {
            if (value is not { } check || value == _isChecked)
            {
                return;
            }

            _updating = true;
            foreach (var f in _findings)
            {
                f.IsChecked = check;
            }

            _updating = false;
            SetProperty(ref _isChecked, value);
            changed();
        }
    }

    /// <summary>Le script ou au moins un de ses constats est coché.</summary>
    public bool IsSelected => _isChecked != false;

    public int CheckedFindings => _findings.Count(f => f.IsChecked);

    /// <summary>Crée la case d'un constat de ce script.</summary>
    public FindingCheck AddFinding()
    {
        var check = new FindingCheck(OnFindingChanged);
        _findings.Add(check);
        return check;
    }

    private void OnFindingChanged()
    {
        if (_updating)
        {
            return;
        }

        var count = CheckedFindings;
        SetProperty(ref _isChecked, count == 0 ? false : count == _findings.Count ? true : null, nameof(IsChecked));
        changed();
    }
}

/// <summary>Statut et commentaire de l'utilisateur sur un constat.</summary>
public sealed partial class AnnotationViewModel : ObservableObject
{
    public AnnotationViewModel(string? key, string? status, string? comment)
    {
        Key = key;
        Status = Enum.TryParse<FindingStatus>(status, out var s) ? s : FindingStatus.ToReview;
        Comment = comment ?? string.Empty;
        _ready = true;
    }

    private readonly bool _ready;

    /// <summary>Identité du constat ; <c>null</c> = l'avis ne peut pas être enregistré.</summary>
    public string? Key { get; }

    /// <summary>Levé quand l'utilisateur change le statut ou le commentaire.</summary>
    public event EventHandler? Changed;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusLabel))]
    [NotifyPropertyChangedFor(nameof(IsToReview))]
    [NotifyPropertyChangedFor(nameof(IsPositive))]
    [NotifyPropertyChangedFor(nameof(IsFalsePositive))]
    [NotifyPropertyChangedFor(nameof(IsDismissed))]
    public partial FindingStatus Status { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusLabel))]
    public partial string Comment { get; set; }

    public bool IsToReview => Status == FindingStatus.ToReview;

    public bool IsPositive => Status == FindingStatus.Positive;

    public bool IsFalsePositive => Status == FindingStatus.FalsePositive;

    /// <summary>Motif pour lequel la règle est ignorée dans ce fichier ou ce dossier ; <c>null</c> = règle appliquée.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusLabel))]
    [NotifyPropertyChangedFor(nameof(IsDismissed))]
    [NotifyPropertyChangedFor(nameof(ExclusionText))]
    public partial string? ExclusionReason { get; set; }

    public string? ExclusionText => ExclusionReason is null ? null : Loc.Format("Results.Excluded", ExclusionReason);

    /// <summary>L'IA juge que c'est un faux positif. C'est un avis : le constat reste affiché et compté tant que l'utilisateur ne tranche pas.</summary>
    public bool AiDoubt { get; init; }

    /// <summary>Constat écarté par l'utilisateur : faux positif ou règle ignorée.</summary>
    public bool IsDismissed => IsFalsePositive || ExclusionReason is not null;

    /// <summary>Texte de la colonne « Statut » ; ✎ signale un commentaire.</summary>
    public string StatusLabel => (ExclusionReason is not null ? Strings.Get("Report.Excluded") : AiDoubt && IsToReview ? Loc.Get("Results.AiDoubt") : Strings.ForEnum(Status)) + (string.IsNullOrWhiteSpace(Comment) ? string.Empty : " ✎");

    partial void OnStatusChanged(FindingStatus value) => Notify();

    partial void OnCommentChanged(string value) => Notify();

    private void Notify()
    {
        if (_ready)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }
}
