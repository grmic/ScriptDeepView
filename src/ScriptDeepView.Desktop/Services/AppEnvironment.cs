using ScriptDeepView.AI.Models;
using ScriptDeepView.Analyzers;
using ScriptDeepView.Analyzers.Loading;
using ScriptDeepView.Application.Settings;
using ScriptDeepView.Storage;

namespace ScriptDeepView.Desktop.Services;

/// <summary>
/// Emplacements et réglages partagés par les écrans : base SQLite, fichier de réglages, dossier des modèles.
/// Une base est ouverte par opération (<see cref="ScanStore"/> n'est pas partagé entre threads).
/// </summary>
public sealed class AppEnvironment
{
    private readonly object _gate = new();
    private AppSettings _settings;

    public AppEnvironment(string databasePath, string settingsPath, string? modelsDirectory = null, string? userRulesDirectory = null)
    {
        DatabasePath = Path.GetFullPath(databasePath);
        SettingsPath = Path.GetFullPath(settingsPath);
        ModelsDirectory = modelsDirectory ?? ModelDownloader.DefaultModelsDirectory;
        UserRulesDirectory = userRulesDirectory ?? RuleSources.DefaultUserDirectory;
        _settings = AppSettingsStore.Load(SettingsPath);
    }

    /// <summary>Environnement par défaut (dossiers de données de l'utilisateur, comme la CLI).</summary>
    public static AppEnvironment CreateDefault() => new(ScanStore.DefaultDatabasePath, AppSettingsStore.DefaultPath);

    public string DatabasePath { get; }

    public string SettingsPath { get; }

    public string ModelsDirectory { get; }

    public string UserRulesDirectory { get; }

    /// <summary>Levé après chaque modification des réglages.</summary>
    public event EventHandler? SettingsChanged;

    public AppSettings Settings
    {
        get
        {
            lock (_gate)
            {
                return _settings;
            }
        }
    }

    /// <summary>Modifie et enregistre les réglages.</summary>
    public void UpdateSettings(Func<AppSettings, AppSettings> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        AppSettings updated;
        lock (_gate)
        {
            updated = change(_settings).Normalize();
            _settings = updated;
        }

        try
        {
            AppSettingsStore.Save(SettingsPath, updated);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Réglages conservés en mémoire ; l'enregistrement sera retenté à la prochaine modification.
        }

        SettingsChanged?.Invoke(this, EventArgs.Empty);
    }

    public Task<ScanStore> OpenStoreAsync(CancellationToken ct = default) => ScanStore.OpenAsync(DatabasePath, ct);

    /// <summary>Charge les règles selon les réglages (y compris les règles désactivées).</summary>
    public RuleSet LoadRules(bool applyDisabled = true)
    {
        var sources = Settings.ToRuleSources();
        if (!applyDisabled)
        {
            sources = new RuleSources { Paths = sources.Paths, IncludeUserDirectory = sources.IncludeUserDirectory };
        }

        if (!string.Equals(UserRulesDirectory, RuleSources.DefaultUserDirectory, StringComparison.Ordinal) && sources.IncludeUserDirectory)
        {
            // Dossier personnel redirigé (tests) : chargé comme un chemin explicite s'il existe.
            sources = new RuleSources
            {
                Paths = Directory.Exists(UserRulesDirectory) ? [.. sources.Paths, UserRulesDirectory] : sources.Paths,
                Disabled = sources.Disabled,
                IncludeUserDirectory = false,
            };
        }

        return RuleLoader.Load(sources);
    }

    /// <summary>Analyseur statique selon les réglages ; en cas d'erreur dans un fichier de règles, les règles livrées seules.</summary>
    public StaticAnalyzer CreateAnalyzer(out IReadOnlyList<RuleLoadError> errors)
    {
        var set = LoadRules();
        errors = set.Errors;
        if (set.IsValid)
        {
            return new StaticAnalyzer(set.Rules);
        }

        var builtIn = RuleLoader.Load(new RuleSources { IncludeUserDirectory = false, Disabled = [.. Settings.DisabledRules] });
        return new StaticAnalyzer(builtIn.Rules);
    }
}
