using CommunityToolkit.Mvvm.ComponentModel;
using ScriptDeepView.Application.Reporting;
using ScriptDeepView.Desktop.Localization;
using ScriptDeepView.Storage;
using ScriptDeepView.Storage.Entities;

namespace ScriptDeepView.Desktop.ViewModels;

/// <summary>Endroit où ignorer la règle.</summary>
public sealed record IgnoreTarget(string Path, bool IsFolder)
{
    public override string ToString() => Loc.Format(IsFolder ? "Ignore.Folder" : "Ignore.File", Path);
}

/// <summary>Fenêtre « Ignorer cette règle » : fichier ou dossier, et motif obligatoire.</summary>
public sealed partial class IgnoreRuleViewModel : ObservableObject
{
    public IgnoreRuleViewModel(string ruleId, string title, string path, IReadOnlyList<string> roots)
    {
        RuleId = ruleId;
        RuleText = $"{ruleId} · {title}";
        Targets = [new IgnoreTarget(path, IsFolder: false), .. RuleExclusions.Folders(path, roots).Select(f => new IgnoreTarget(f, IsFolder: true))];
        Target = Targets[0];
    }

    public string RuleId { get; }

    public string RuleText { get; }

    public IReadOnlyList<IgnoreTarget> Targets { get; }

    public static int MaxReasonLength => ScanStore.MaxReasonLength;

    [ObservableProperty]
    public partial IgnoreTarget Target { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanConfirm))]
    public partial string Reason { get; set; } = string.Empty;

    public bool CanConfirm => !string.IsNullOrWhiteSpace(Reason);

    public RuleExclusionEntity ToEntity() => new() { RuleId = RuleId, Path = Target.Path, IsFolder = Target.IsFolder, Reason = Reason };
}
