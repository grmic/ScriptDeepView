using CommunityToolkit.Mvvm.ComponentModel;
using ScriptDeepView.Application;
using ScriptDeepView.Desktop.Localization;
using ScriptDeepView.Desktop.Services;

namespace ScriptDeepView.Desktop.ViewModels;

/// <summary>Écran « Paramètres » : langue de l'interface et emplacements des données.</summary>
public sealed partial class SettingsViewModel : ViewModelBase
{
    private readonly AppEnvironment _env;
    private readonly bool _loading;

    public SettingsViewModel(AppEnvironment env)
    {
        _env = env;
        CultureChoices =
        [
            new(string.Empty, Loc.Get("Settings.SystemLanguage")),
            new("fr", "Français"),
            new("en", "English"),
        ];
        _loading = true;
        Culture = CultureChoices.FirstOrDefault(c => c.Value == (env.Settings.Culture ?? string.Empty)) ?? CultureChoices[0];
        _loading = false;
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
