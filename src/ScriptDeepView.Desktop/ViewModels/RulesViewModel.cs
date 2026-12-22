using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ScriptDeepView.Core.Analysis;
using ScriptDeepView.Core.Localization;
using ScriptDeepView.Core.Model;
using ScriptDeepView.Desktop.Localization;
using ScriptDeepView.Desktop.Services;

namespace ScriptDeepView.Desktop.ViewModels;

/// <summary>Règle affichée, activable ou désactivable.</summary>
public sealed partial class RuleRowViewModel : ObservableObject
{
    private readonly Action<RuleRowViewModel> _toggled;

    public RuleRowViewModel(RuleDescriptor descriptor, bool enabled, Action<RuleRowViewModel> toggled)
    {
        Descriptor = descriptor;
        _toggled = toggled;
        Enabled = enabled;
    }

    public RuleDescriptor Descriptor { get; }

    public string Id => Descriptor.Id;

    public string Title => Descriptor.Title;

    public string Fix => Descriptor.Fix;

    public string SeverityLabel => Strings.ForEnum(Descriptor.Severity);

    public string SeverityClass => Descriptor.Severity.ToString();

    public string CategoryLabel => Strings.ForEnum(Descriptor.Category);

    public string Languages => Descriptor.Languages.Count == 0
        ? Loc.Get("Rules.AllLanguages")
        : string.Join(", ", Descriptor.Languages.Select(Strings.ForEnum).Order(StringComparer.CurrentCulture));

    public string Source => Descriptor.Source;

    [ObservableProperty]
    public partial bool Enabled { get; set; }

    partial void OnEnabledChanged(bool value) => _toggled(this);
}

/// <summary>Écran « Règles » : règles livrées et personnelles, activation, dossiers de règles YAML, erreurs de chargement.</summary>
public sealed partial class RulesViewModel : ViewModelBase
{
    private readonly AppEnvironment _env;
    private readonly IDialogService _dialogs;
    private List<RuleRowViewModel> _all = [];
    private bool _loading;

    public RulesViewModel(AppEnvironment env, IDialogService dialogs)
    {
        _env = env;
        _dialogs = dialogs;
        CategoryChoices = [new Choice<FindingCategory?>(null, Loc.Get("Common.All")), .. Enum.GetValues<FindingCategory>().Select(c => new Choice<FindingCategory?>(c, Strings.ForEnum(c)))];
        LanguageChoices = [new Choice<ScriptLanguage?>(null, Loc.Get("Common.All")), .. Enum.GetValues<ScriptLanguage>().Where(l => l != ScriptLanguage.Unknown).Select(l => new Choice<ScriptLanguage?>(l, Strings.ForEnum(l))).OrderBy(c => c.Label, StringComparer.CurrentCulture)];
        Category = CategoryChoices[0];
        Language = LanguageChoices[0];
    }

    public IReadOnlyList<Choice<FindingCategory?>> CategoryChoices { get; }

    public IReadOnlyList<Choice<ScriptLanguage?>> LanguageChoices { get; }

    public ObservableCollection<RuleRowViewModel> Rules { get; } = [];

    public ObservableCollection<string> Errors { get; } = [];

    public ObservableCollection<string> RulePaths { get; } = [];

    public string UserRulesDirectory => _env.UserRulesDirectory;

    [ObservableProperty]
    public partial Choice<FindingCategory?> Category { get; set; }

    [ObservableProperty]
    public partial Choice<ScriptLanguage?> Language { get; set; }

    [ObservableProperty]
    public partial string SearchText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool UseUserRulesDirectory { get; set; }

    [ObservableProperty]
    public partial string? SelectedPath { get; set; }

    [ObservableProperty]
    public partial string? CountText { get; set; }

    [ObservableProperty]
    public partial string? RulesetText { get; set; }

    [RelayCommand]
    public void Reload()
    {
        _loading = true;
        try
        {
            var settings = _env.Settings;
            UseUserRulesDirectory = settings.UseUserRulesDirectory;
            RulePaths.Clear();
            foreach (var p in settings.RulePaths)
            {
                RulePaths.Add(p);
            }

            var set = _env.LoadRules(applyDisabled: false);
            var disabled = settings.DisabledRules.ToHashSet(StringComparer.OrdinalIgnoreCase);
            _all = [.. set.Rules.Select(r => new RuleRowViewModel(r.Descriptor, !disabled.Contains(r.Descriptor.Id), OnToggled)).OrderBy(r => r.Id, StringComparer.Ordinal)];
            Errors.Clear();
            foreach (var e in set.Errors)
            {
                Errors.Add(e.ToString());
            }

            RulesetText = Loc.Format("Rules.Loaded", _all.Count, set.Files.Count, _all.Count(r => !r.Enabled));
            ApplyFilters();
        }
        finally
        {
            _loading = false;
        }
    }

    public void ApplyFilters()
    {
        var search = SearchText.Trim();
        Rules.Clear();
        foreach (var r in _all.Where(r =>
                     (Category.Value is null || r.Descriptor.Category == Category.Value)
                     && (Language.Value is null || r.Descriptor.AppliesTo(Language.Value.Value))
                     && (search.Length == 0
                         || r.Id.Contains(search, StringComparison.OrdinalIgnoreCase)
                         || r.Title.Contains(search, StringComparison.OrdinalIgnoreCase))))
        {
            Rules.Add(r);
        }

        CountText = Loc.Format("Rules.Count", Rules.Count, _all.Count);
    }

    partial void OnCategoryChanged(Choice<FindingCategory?> value) => ApplyFilters();

    partial void OnLanguageChanged(Choice<ScriptLanguage?> value) => ApplyFilters();

    partial void OnSearchTextChanged(string value) => ApplyFilters();

    partial void OnUseUserRulesDirectoryChanged(bool value)
    {
        if (_loading)
        {
            return;
        }

        _env.UpdateSettings(s => s with { UseUserRulesDirectory = value });
        Reload();
    }

    private void OnToggled(RuleRowViewModel row)
    {
        if (_loading)
        {
            return;
        }

        _env.UpdateSettings(s => s with
        {
            DisabledRules = row.Enabled
                ? [.. s.DisabledRules.Where(id => !string.Equals(id, row.Id, StringComparison.OrdinalIgnoreCase))]
                : [.. s.DisabledRules, row.Id],
        });
        RulesetText = Loc.Format("Rules.Loaded", _all.Count, _all.Select(r => r.Source).Distinct(StringComparer.Ordinal).Count(), _all.Count(r => !r.Enabled));
    }

    /// <summary>Active ou désactive toutes les règles affichées (après filtrage).</summary>
    [RelayCommand]
    private void SetAllShown(string? enabled)
    {
        var value = string.Equals(enabled, "true", StringComparison.OrdinalIgnoreCase);
        _loading = true;
        try
        {
            foreach (var r in Rules)
            {
                r.Enabled = value;
            }
        }
        finally
        {
            _loading = false;
        }

        var shown = Rules.Select(r => r.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        _env.UpdateSettings(s => s with
        {
            DisabledRules = value
                ? [.. s.DisabledRules.Where(id => !shown.Contains(id))]
                : [.. s.DisabledRules.Union(shown, StringComparer.OrdinalIgnoreCase)],
        });
        Reload();
    }

    [RelayCommand]
    private async Task AddFolderAsync()
    {
        var picked = await _dialogs.PickFoldersAsync(Loc.Get("Rules.PickFolder"));
        AddPaths(picked);
    }

    [RelayCommand]
    private async Task AddFileAsync()
    {
        var picked = await _dialogs.PickFilesAsync(Loc.Get("Rules.PickFile"));
        AddPaths(picked);
    }

    private void AddPaths(IReadOnlyList<string> picked)
    {
        if (picked.Count == 0)
        {
            return;
        }

        _env.UpdateSettings(s => s with { RulePaths = [.. s.RulePaths.Union(picked.Select(Path.GetFullPath), StringComparer.Ordinal)] });
        Reload();
    }

    [RelayCommand]
    private void RemovePath(string? path)
    {
        path ??= SelectedPath;
        if (path is null)
        {
            return;
        }

        _env.UpdateSettings(s => s with { RulePaths = [.. s.RulePaths.Where(p => !string.Equals(p, path, StringComparison.Ordinal))] });
        Reload();
    }
}
