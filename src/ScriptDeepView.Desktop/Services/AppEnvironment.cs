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
    private readonly string _defaultDatabasePath;
    private readonly string _defaultModelsDirectory;
    private readonly SemaphoreSlim _maintenance = new(1, 1);
    private AppSettings _settings;

    public AppEnvironment(string databasePath, string settingsPath, string? modelsDirectory = null, string? userRulesDirectory = null)
    {
        _defaultDatabasePath = Path.GetFullPath(databasePath);
        SettingsPath = Path.GetFullPath(settingsPath);
        _defaultModelsDirectory = modelsDirectory ?? ModelDownloader.DefaultModelsDirectory;
        UserRulesDirectory = userRulesDirectory ?? RuleSources.DefaultUserDirectory;
        _settings = AppSettingsStore.Load(SettingsPath, out var invalid);
        InvalidSettingsCopy = invalid;
    }

    /// <summary>Environnement par défaut (dossiers de données de l'utilisateur, comme la CLI).</summary>
    public static AppEnvironment CreateDefault() => new(ScanStore.DefaultDatabasePath, AppSettingsStore.DefaultPath);

    /// <summary>Base en service : celle des réglages, sinon l'emplacement d'origine.</summary>
    public string DatabasePath => DatabaseLocation.Resolve(Settings, _defaultDatabasePath);

    /// <summary>Emplacement d'origine de la base.</summary>
    public string DefaultDatabasePath => _defaultDatabasePath;

    /// <summary>Copie du fichier de réglages s'il était illisible au démarrage : les valeurs par défaut s'appliquent.</summary>
    public string? InvalidSettingsCopy { get; }

    /// <summary>Levé quand une autre base est mise en service : les résultats affichés ne lui correspondent plus.</summary>
    public event EventHandler? DatabaseChanged;

    public string SettingsPath { get; }

    /// <summary>Dossier des modèles en service : celui des réglages, sinon le dossier d'origine.</summary>
    public string ModelsDirectory => ModelLocation.Resolve(Settings, _defaultModelsDirectory);

    /// <summary>Dossier d'origine des modèles.</summary>
    public string DefaultModelsDirectory => _defaultModelsDirectory;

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

    /// <summary>Modifie et enregistre les réglages. Renvoie faux si le fichier n'a pas pu être écrit.</summary>
    public bool UpdateSettings(Func<AppSettings, AppSettings> change)
    {
        var saved = SaveSettings(change);
        SettingsChanged?.Invoke(this, EventArgs.Empty);
        return saved;
    }

    private bool SaveSettings(Func<AppSettings, AppSettings> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        AppSettings updated;
        lock (_gate)
        {
            updated = change(_settings).Normalize();
            _settings = updated;
        }

        var saved = true;
        try
        {
            AppSettingsStore.Save(SettingsPath, updated);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Réglages conservés en mémoire ; l'enregistrement sera retenté à la prochaine modification.
            saved = false;
        }

        return saved;
    }

    /// <summary>
    /// Met en service la base donnée ; si le réglage ne peut pas être enregistré, l'emplacement précédent est rétabli.
    /// Peut être appelé hors du fil de l'interface : les événements sont levés ensuite par <see cref="NotifyDatabaseChanged"/>.
    /// </summary>
    public void SetDatabasePath(string path)
    {
        var previous = Settings.Database.Path;
        var value = DatabaseMaintenance.SamePath(path, _defaultDatabasePath) ? null : Path.GetFullPath(path);
        if (!SaveSettings(s => s with { Database = s.Database with { Path = value } }))
        {
            SaveSettings(s => s with { Database = s.Database with { Path = previous } });
            throw new DatabaseException(DatabaseProblem.SettingsNotSaved, SettingsPath);
        }
    }

    /// <summary>
    /// Met en service le dossier de modèles donné ; si le réglage ne peut pas être enregistré, le précédent est rétabli.
    /// Peut être appelé hors du fil de l'interface : appeler ensuite <see cref="NotifyModelsDirectoryChanged"/>.
    /// </summary>
    public void SetModelsDirectory(string folder)
    {
        var previous = Settings.Ai.ModelsPath;
        var value = DatabaseMaintenance.SamePath(folder, _defaultModelsDirectory) ? null : folder;
        if (!SaveSettings(s => s with { Ai = s.Ai with { ModelsPath = value } }))
        {
            SaveSettings(s => s with { Ai = s.Ai with { ModelsPath = previous } });
            throw new DatabaseException(DatabaseProblem.SettingsNotSaved, SettingsPath);
        }
    }

    /// <summary>À appeler sur le fil de l'interface après un changement de dossier des modèles.</summary>
    public void NotifyModelsDirectoryChanged() => SettingsChanged?.Invoke(this, EventArgs.Empty);

    /// <summary>Ouvre la base en service ; attend la fin d'un chargement ou d'un déplacement.</summary>
    public async Task<ScanStore> OpenStoreAsync(CancellationToken ct = default)
    {
        await _maintenance.WaitAsync(ct).ConfigureAwait(false);
        _maintenance.Release();
        return await DatabaseLocation.OpenAsync(Settings, _defaultDatabasePath, ct).ConfigureAwait(false);
    }

    /// <summary>Exécute une opération sur le fichier de la base, hors du fil de l'interface ; aucune ouverture ne commence pendant ce temps.</summary>
    public async Task<T> RunMaintenanceAsync<T>(Func<Task<T>> operation)
    {
        await _maintenance.WaitAsync().ConfigureAwait(false);
        try
        {
            return await Task.Run(operation).ConfigureAwait(false);
        }
        finally
        {
            _maintenance.Release();
        }
    }

    /// <summary>À appeler sur le fil de l'interface après un déplacement (même contenu) ou un changement de base.</summary>
    public void NotifyDatabaseChanged(bool contentChanged)
    {
        SettingsChanged?.Invoke(this, EventArgs.Empty);
        if (contentChanged)
        {
            DatabaseChanged?.Invoke(this, EventArgs.Empty);
        }
    }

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
