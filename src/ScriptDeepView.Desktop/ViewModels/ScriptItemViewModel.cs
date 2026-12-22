using CommunityToolkit.Mvvm.ComponentModel;
using ScriptDeepView.Application.Reporting;
using ScriptDeepView.Core.Localization;
using ScriptDeepView.Storage.Entities;

namespace ScriptDeepView.Desktop.ViewModels;

/// <summary>Scripts à réanalyser, choisis dans l'écran « Résultats ».</summary>
/// <param name="SourceScanId">Scan complet d'où vient la sélection.</param>
public sealed record SelectionRequest(long SourceScanId, IReadOnlyList<FileReport> Files, bool WithAi);

/// <summary>Script du scan affiché, que l'utilisateur peut cocher.</summary>
public sealed partial class ScriptItemViewModel(FileReport file, Action changed) : ObservableObject
{
    public FileReport File { get; } = file;

    public string Path => File.Path;

    public string FileName => System.IO.Path.GetFileName(File.Path.Replace("!/", "/", StringComparison.Ordinal));

    public string LanguageLabel => ResultsViewModel.LanguageLabel(File.Language);

    public int FindingCount => File.Findings.Count + (File.Ai?.Findings.Count ?? 0);

    public string? Summary => File.Ai?.Summary;

    [ObservableProperty]
    public partial bool IsChecked { get; set; }

    partial void OnIsCheckedChanged(bool value) => changed();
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
    public partial FindingStatus Status { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusLabel))]
    public partial string Comment { get; set; }

    public bool IsToReview => Status == FindingStatus.ToReview;

    public bool IsPositive => Status == FindingStatus.Positive;

    public bool IsFalsePositive => Status == FindingStatus.FalsePositive;

    /// <summary>Texte de la colonne « Statut » ; ✎ signale un commentaire.</summary>
    public string StatusLabel => Strings.ForEnum(Status) + (string.IsNullOrWhiteSpace(Comment) ? string.Empty : " ✎");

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
