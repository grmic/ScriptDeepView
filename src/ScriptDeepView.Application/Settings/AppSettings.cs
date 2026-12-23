using System.Text.Json;
using System.Text.Json.Serialization;
using ScriptDeepView.AI.Analysis;
using ScriptDeepView.Analyzers.Loading;
using ScriptDeepView.Core.Archives;
using ScriptDeepView.Core.Discovery;

namespace ScriptDeepView.Application.Settings;

/// <summary>Emplacement à scanner, avec sa profondeur propre.</summary>
/// <param name="Path">Dossier ou fichier.</param>
/// <param name="MaxDepth">Profondeur maximale (0 = le dossier seul) ; <c>null</c> = illimitée.</param>
public sealed record FolderSetting(string Path, int? MaxDepth = null);

/// <summary>Préférences d'IA enregistrées.</summary>
public sealed record AiSettings
{
    public bool Enabled { get; init; }

    /// <summary>auto, embedded, ollama ou lmstudio.</summary>
    public string Provider { get; init; } = "auto";

    public string? Model { get; init; }

    public string? Url { get; init; }

    /// <summary>Dossier des modèles du moteur intégré (chemin complet) ; <c>null</c> = dossier d'origine. Lu aussi par la commande <c>sdv</c>.</summary>
    public string? ModelsPath { get; init; }

    public bool AllowRemote { get; init; }

    public bool OnlyWithFindings { get; init; }

    public int? MaxFiles { get; init; }

    /// <summary>Délai d'une réponse avec le contexte par défaut ; il augmente avec le contexte.</summary>
    public int TimeoutSeconds { get; init; } = 300;

    /// <summary>Contexte du modèle, en jetons.</summary>
    public int ContextLength { get; init; } = ContextBudget.Default;

    /// <summary>Analyse par parties les scripts trop longs pour le contexte.</summary>
    public bool SplitLongScripts { get; init; } = true;

    /// <summary>Sujets acceptés dans les discussions sur un script : strict, balanced ou tolerant.</summary>
    [JsonConverter(typeof(ChatToleranceConverter))]
    public ChatTolerance ChatTolerance { get; init; } = ChatTolerance.Tolerant;
}

/// <summary>Emplacement et sauvegardes de la base des scans.</summary>
public sealed record DatabaseSettings
{
    /// <summary>Plus petite longueur minimale acceptée pour le mot de passe d'une sauvegarde.</summary>
    public const int PasswordLengthFloor = 8;

    /// <summary>Fichier de la base (chemin complet) ; <c>null</c> = emplacement d'origine. Lu aussi par la commande <c>sdv</c>.</summary>
    public string? Path { get; init; }

    /// <summary>Longueur minimale du mot de passe d'une sauvegarde chiffrée. Le mot de passe n'est jamais enregistré.</summary>
    public int MinPasswordLength { get; init; } = 10;
}

/// <summary>
/// Réglages de l'utilisateur pour les interfaces graphiques (bureau, et plus tard web) : emplacements, options de scan,
/// règles désactivées, IA, langue. Fichier JSON dans le dossier de données de l'utilisateur.
/// </summary>
public sealed record AppSettings
{
    public const int CurrentVersion = 1;

    public int Version { get; init; } = CurrentVersion;

    /// <summary>Langue de l'interface (fr, en) ; <c>null</c> = langue du système.</summary>
    public string? Culture { get; init; }

    public IReadOnlyList<FolderSetting> Folders { get; init; } = [];

    public bool Archives { get; init; }

    public int ArchiveDepth { get; init; } = new ArchiveOptions().MaxDepth;

    public double MaxFileSizeMb { get; init; } = 5;

    public bool IncludeExtensionless { get; init; } = true;

    public bool UseDefaultExcludes { get; init; } = true;

    /// <summary>Noms de dossiers ignorés en plus de ceux par défaut.</summary>
    public IReadOnlyList<string> ExcludedDirectories { get; init; } = [];

    /// <summary>Motifs glob de fichiers ignorés.</summary>
    public IReadOnlyList<string> ExcludePatterns { get; init; } = [];

    /// <summary>Identifiants des règles désactivées.</summary>
    public IReadOnlyList<string> DisabledRules { get; init; } = [];

    /// <summary>Dossiers ou fichiers de règles YAML supplémentaires.</summary>
    public IReadOnlyList<string> RulePaths { get; init; } = [];

    /// <summary>Charge aussi le dossier de règles personnelles par défaut.</summary>
    public bool UseUserRulesDirectory { get; init; } = true;

    public AiSettings Ai { get; init; } = new();

    public DatabaseSettings Database { get; init; } = new();

    /// <summary>Options de découverte correspondant à ces réglages.</summary>
    public DiscoveryOptions ToDiscoveryOptions()
    {
        var excluded = UseDefaultExcludes ? new List<string>(DiscoveryOptions.DefaultExcludedDirectories) : [];
        excluded.AddRange(ExcludedDirectories);
        return new DiscoveryOptions
        {
            Roots = [.. Folders.Select(f => new ScanRoot(Path.TrimEndingDirectorySeparator(Path.GetFullPath(f.Path)), f.MaxDepth))],
            ExcludedDirectoryNames = excluded,
            SkipBuildOutput = UseDefaultExcludes,
            ExcludePatterns = [.. ExcludePatterns],
            MaxFileSizeBytes = (long)(MaxFileSizeMb * 1024 * 1024),
            IncludeExtensionlessFiles = IncludeExtensionless,
            Archives = new ArchiveOptions { Enabled = Archives, MaxDepth = ArchiveDepth },
        };
    }

    /// <summary>Sources de règles correspondant à ces réglages.</summary>
    public RuleSources ToRuleSources() => new()
    {
        Paths = [.. RulePaths],
        Disabled = [.. DisabledRules],
        IncludeUserDirectory = UseUserRulesDirectory,
    };

    /// <summary>Préférences d'IA pour <see cref="AiSetup.PrepareAsync"/>.</summary>
    public AiPreferences ToAiPreferences() => new(Ai.Provider, Ai.Model, Ai.Url, Ai.AllowRemote)
    {
        MaxFiles = Ai.MaxFiles,
        OnlyWithFindings = Ai.OnlyWithFindings,
        Timeout = TimeSpan.FromSeconds(Ai.TimeoutSeconds * Math.Max(1, Ai.ContextLength / (double)ContextBudget.Default)),
        ContextLength = Ai.ContextLength,
        SplitLongScripts = Ai.SplitLongScripts,
    };

    /// <summary>Corrige les valeurs hors limites (fichier modifié à la main ou corrompu).</summary>
    public AppSettings Normalize()
    {
        var comparer = OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;
        return this with
        {
            Version = CurrentVersion,
            Culture = Culture is "fr" or "en" ? Culture : null,
            Folders = [.. (Folders ?? []).Where(f => f is not null && !string.IsNullOrWhiteSpace(f.Path) && f.Path.Length <= 4096)
                .Select(f => f with { MaxDepth = f.MaxDepth is { } d ? Math.Clamp(d, 0, 1000) : null })
                .DistinctBy(f => f.Path, comparer)
                .Take(500)],
            ArchiveDepth = Math.Clamp(ArchiveDepth, 1, 10),
            MaxFileSizeMb = double.IsFinite(MaxFileSizeMb) ? Math.Clamp(MaxFileSizeMb, 0.01, 1024) : 5,
            ExcludedDirectories = Clean(ExcludedDirectories),
            ExcludePatterns = Clean(ExcludePatterns),
            DisabledRules = Clean(DisabledRules),
            RulePaths = Clean(RulePaths),
            Database = new DatabaseSettings
            {
                Path = Database?.Path is { Length: > 0 and <= 4096 } db && Path.IsPathFullyQualified(db) ? Path.GetFullPath(db) : null,
                MinPasswordLength = Math.Clamp(Database?.MinPasswordLength ?? 10, DatabaseSettings.PasswordLengthFloor, 128),
            },
            Ai = (Ai ?? new AiSettings()) with
            {
                Provider = Ai?.Provider is "auto" or "embedded" or "ollama" or "lmstudio" ? Ai.Provider : "auto",
                MaxFiles = Ai?.MaxFiles is { } m ? Math.Max(1, m) : null,
                ContextLength = ContextBudget.Clamp(Ai?.ContextLength ?? ContextBudget.Default),
                TimeoutSeconds = Math.Clamp(Ai?.TimeoutSeconds ?? 300, 5, 3600),
                Model = string.IsNullOrWhiteSpace(Ai?.Model) ? null : Ai.Model.Trim(),
                Url = string.IsNullOrWhiteSpace(Ai?.Url) ? null : Ai.Url.Trim(),
                ModelsPath = Ai?.ModelsPath is { Length: > 0 and <= 4096 } models && Path.IsPathFullyQualified(models)
                    ? Path.TrimEndingDirectorySeparator(Path.GetFullPath(models))
                    : null,
            },
        };
    }

    private static string[] Clean(IReadOnlyList<string>? values) =>
        [.. (values ?? []).Where(v => !string.IsNullOrWhiteSpace(v) && v.Length <= 4096).Select(v => v.Trim()).Distinct(StringComparer.Ordinal).Take(1000)];
}

/// <summary>Tolérance écrite en toutes lettres ; une valeur inconnue donne la valeur par défaut, sans perdre les autres réglages.</summary>
internal sealed class ChatToleranceConverter : JsonConverter<ChatTolerance>
{
    public override ChatTolerance Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.String)
        {
            reader.Skip();
            return ChatTolerance.Tolerant;
        }

        return reader.GetString()?.ToUpperInvariant() switch
        {
            "STRICT" => ChatTolerance.Strict,
            "BALANCED" => ChatTolerance.Balanced,
            _ => ChatTolerance.Tolerant,
        };
    }

    public override void Write(Utf8JsonWriter writer, ChatTolerance value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString().ToLowerInvariant());
}

/// <summary>Lecture et écriture du fichier de réglages.</summary>
public static class AppSettingsStore
{
    /// <summary>Taille maximale acceptée du fichier de réglages.</summary>
    public const long MaxBytes = 1024 * 1024;

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        MaxDepth = 16,
    };

    public static string DefaultPath
    {
        get
        {
            var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create);
            return Path.Combine(root, "ScriptDeepView", "settings.json");
        }
    }

    /// <summary>Charge les réglages ; renvoie les valeurs par défaut si le fichier est absent, trop gros ou illisible.</summary>
    public static AppSettings Load(string path) => Load(path, out _);

    /// <summary>
    /// Charge les réglages. Si le JSON est invalide (erreur de saisie), le fichier est copié en <c>.invalid</c> avant que
    /// l'application ne le réécrive, et <paramref name="invalidCopy"/> donne cette copie.
    /// </summary>
    public static AppSettings Load(string path, out string? invalidCopy)
    {
        invalidCopy = null;
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length > MaxBytes)
            {
                return new AppSettings();
            }

            using var stream = info.OpenRead();
            return (JsonSerializer.Deserialize<AppSettings>(stream, Options) ?? new AppSettings()).Normalize();
        }
        catch (JsonException)
        {
            try
            {
                File.Copy(path, path + ".invalid", overwrite: true);
                invalidCopy = path + ".invalid";
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Copie impossible : les valeurs par défaut s'appliquent quand même.
            }

            return new AppSettings();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return new AppSettings();
        }
    }

    /// <summary>Enregistre les réglages (écriture atomique).</summary>
    public static void Save(string path, AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var full = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        var temp = full + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(settings.Normalize(), Options));
        File.Move(temp, full, overwrite: true);
    }
}
