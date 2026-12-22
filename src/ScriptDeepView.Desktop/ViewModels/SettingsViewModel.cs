using CommunityToolkit.Mvvm.ComponentModel;
using ScriptDeepView.AI.Analysis;
using ScriptDeepView.AI.Hardware;
using ScriptDeepView.AI.Models;
using ScriptDeepView.Application;
using ScriptDeepView.Core.Localization;
using ScriptDeepView.Desktop.Localization;
using ScriptDeepView.Desktop.Services;

namespace ScriptDeepView.Desktop.ViewModels;

/// <summary>Écran « Paramètres » : langue de l'interface, lecture des longs scripts par l'IA et emplacements des données.</summary>
public sealed partial class SettingsViewModel : ViewModelBase
{
    private readonly AppEnvironment _env;
    private readonly bool _loading;
    private readonly ModelRecommendation _recommendation;

    public SettingsViewModel(AppEnvironment env, IHardwareProbe? probe = null)
    {
        _env = env;
        CultureChoices =
        [
            new(string.Empty, Loc.Get("Settings.SystemLanguage")),
            new("fr", "Français"),
            new("en", "English"),
        ];
        _recommendation = new ModelAdvisor().Recommend((probe ?? new HardwareProbe()).Probe());
        var context = env.Settings.Ai.ContextLength;
        ContextChoices = [.. ContextBudget.Choices.Append(context).Distinct().Order().Select(c => new Choice<int>(c, ContextLabel(c)))];
        _loading = true;
        Context = ContextChoices.First(c => c.Value == context);
        SplitLongScripts = env.Settings.Ai.SplitLongScripts;
        Culture = CultureChoices.FirstOrDefault(c => c.Value == (env.Settings.Culture ?? string.Empty)) ?? CultureChoices[0];
        _loading = false;
        UpdateContextTexts();
        // Le modèle choisi dans l'écran « IA locale » change la mémoire nécessaire.
        env.SettingsChanged += (_, _) => UpdateContextTexts();
    }

    /// <summary>Tailles de contexte proposées, en jetons (et la valeur du fichier de réglages si elle est autre).</summary>
    public IReadOnlyList<Choice<int>> ContextChoices { get; }

    [ObservableProperty]
    public partial Choice<int> Context { get; set; }

    [ObservableProperty]
    public partial bool SplitLongScripts { get; set; }

    /// <summary>Longueur de script lue en une fois avec ce contexte.</summary>
    [ObservableProperty]
    public partial string? ContextText { get; set; }

    /// <summary>Avertissement si le modèle et ce contexte dépassent la mémoire utilisable, ou si le contexte se règle dans LM Studio.</summary>
    [ObservableProperty]
    public partial string? ContextWarning { get; set; }

    private static string ContextLabel(int tokens) =>
        Loc.Format(tokens == ContextBudget.Default ? "Settings.ContextDefault" : "Settings.ContextTokens", tokens.ToString("N0", Strings.EffectiveCulture));

    private void UpdateContextTexts()
    {
        var ai = _env.Settings.Ai;
        var chars = ContextBudget.ScriptChars(ai.ContextLength);
        ContextText = Loc.Format(
            "Settings.ContextReads",
            (chars / 1000 * 1000).ToString("N0", Strings.EffectiveCulture),
            (chars / 40 / 50 * 50).ToString("N0", Strings.EffectiveCulture));

        if (ai.Provider == "lmstudio")
        {
            ContextWarning = Strings.Format("Cli.Ai.LmStudioContext", ai.ContextLength);
            return;
        }

        // Modèle hors catalogue : mémoire inconnue, donc pas d'avertissement.
        var model = ai.Model is null
            ? _recommendation.Model
            : ModelCatalog.Models.FirstOrDefault(m => m.Id == ai.Model || m.OllamaTag == ai.Model);
        ContextWarning = model is not null && model.RequiredMemory(ai.ContextLength) > _recommendation.BudgetBytes
            ? Loc.Format("Settings.ContextTooBig", model.DisplayName, AiViewModel.Gb(model.RequiredMemory(ai.ContextLength)), AiViewModel.Gb(_recommendation.BudgetBytes))
            : null;
    }

    partial void OnContextChanged(Choice<int> value)
    {
        if (!_loading && value is not null)
        {
            _env.UpdateSettings(s => s with { Ai = s.Ai with { ContextLength = value.Value } });
        }
    }

    partial void OnSplitLongScriptsChanged(bool value)
    {
        if (!_loading)
        {
            _env.UpdateSettings(s => s with { Ai = s.Ai with { SplitLongScripts = value } });
        }
    }

    public IReadOnlyList<Choice<string>> CultureChoices { get; }

    public string DatabasePath => _env.DatabasePath;

    public string SettingsPath => _env.SettingsPath;

    public string ModelsDirectory => _env.ModelsDirectory;

    public string UserRulesDirectory => _env.UserRulesDirectory;

    public string Version => ScanService.ToolVersion;

    [ObservableProperty]
    public partial Choice<string> Culture { get; set; }

    partial void OnCultureChanged(Choice<string> value)
    {
        if (_loading)
        {
            return;
        }

        _env.UpdateSettings(s => s with { Culture = string.IsNullOrEmpty(value.Value) ? null : value.Value });
        SetStatus(Loc.Get("Settings.RestartNeeded"));
    }
}
