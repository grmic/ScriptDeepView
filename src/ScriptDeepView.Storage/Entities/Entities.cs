using ScriptDeepView.Core.Model;

namespace ScriptDeepView.Storage.Entities;

/// <summary>Un scan : une exécution sur un ensemble d'emplacements.</summary>
public sealed class ScanEntity
{
    public long Id { get; set; }

    public DateTime StartedAtUtc { get; set; }

    public DateTime? CompletedAtUtc { get; set; }

    public ScanStatus Status { get; set; }

    /// <summary>Emplacements parcourus, séparés par des retours à la ligne.</summary>
    public string Roots { get; set; } = string.Empty;

    public string ToolVersion { get; set; } = string.Empty;

    public string RulesetVersion { get; set; } = string.Empty;

    public bool ArchivesScanned { get; set; }

    public int FileCount { get; set; }

    public int ReusedCount { get; set; }

    public int FindingCount { get; set; }

    public int ErrorCount { get; set; }

    /// <summary>Fournisseur d'IA utilisé (ex. <c>ollama</c>), <c>null</c> si l'analyse est purement statique.</summary>
    public string? AiProvider { get; set; }

    /// <summary>Modèle d'IA utilisé.</summary>
    public string? AiModel { get; set; }

    /// <summary>Nombre de scripts décrits par l'IA lors de ce scan (analyses reprises comprises).</summary>
    public int AiAnalyzedCount { get; set; }

    public List<ScriptFileEntity> Files { get; set; } = [];
}

public enum ScanStatus
{
    Running = 0,
    Completed = 1,
    Cancelled = 2,
    Failed = 3,
}

/// <summary>Un script trouvé lors d'un scan.</summary>
public sealed class ScriptFileEntity
{
    public long Id { get; set; }

    public long ScanId { get; set; }

    public ScanEntity? Scan { get; set; }

    /// <summary>Chemin complet ; pour une entrée d'archive : <c>archive.zip!/chemin/interne</c>.</summary>
    public string Path { get; set; } = string.Empty;

    public bool InArchive { get; set; }

    public long SizeBytes { get; set; }

    public DateTime? LastWriteTimeUtc { get; set; }

    /// <summary>Empreinte SHA-256 du contenu (hexadécimal minuscule).</summary>
    public string Sha256 { get; set; } = string.Empty;

    public ScriptLanguage Language { get; set; }

    public string? LanguageVersion { get; set; }

    public string? LanguageVersionEvidence { get; set; }

    public double DetectionConfidence { get; set; }

    public DetectionMethod DetectionMethod { get; set; }

    public int LineCount { get; set; }

    /// <summary>Résultats repris d'une analyse précédente du même contenu (même hash, mêmes règles).</summary>
    public bool Reused { get; set; }

    public List<FindingEntity> Findings { get; set; } = [];
}

/// <summary>Constat d'une règle statique.</summary>
public sealed class FindingEntity
{
    public long Id { get; set; }

    public long ScriptFileId { get; set; }

    public ScriptFileEntity? ScriptFile { get; set; }

    public string RuleId { get; set; } = string.Empty;

    public FindingCategory Category { get; set; }

    public Severity Severity { get; set; }

    public int Line { get; set; }

    public int Column { get; set; }

    public string Snippet { get; set; } = string.Empty;
}

/// <summary>
/// Analyse IA d'un contenu. Indexée par hash : une analyse est réutilisée pour tout fichier identique,
/// quel que soit le scan, tant que le fournisseur, le modèle et la langue sont les mêmes.
/// </summary>
public sealed class AiAnalysisEntity
{
    public long Id { get; set; }

    public string Sha256 { get; set; } = string.Empty;

    public string Provider { get; set; } = string.Empty;

    public string Model { get; set; } = string.Empty;

    /// <summary>Culture de la réponse (ex. <c>fr</c>).</summary>
    public string Culture { get; set; } = string.Empty;

    public string PromptVersion { get; set; } = string.Empty;

    public DateTime CreatedAtUtc { get; set; }

    /// <summary>Description de la fonction du script.</summary>
    public string Summary { get; set; } = string.Empty;

    /// <summary>Risque global estimé par le modèle (<c>Severity</c>), <c>null</c> = aucun.</summary>
    public Severity? Risk { get; set; }

    /// <summary>Constats complémentaires et avis sur les constats statiques, au format JSON.</summary>
    public string? FindingsJson { get; set; }

    /// <summary>Le script a été tronqué avant l'envoi au modèle.</summary>
    public bool Truncated { get; set; }

    public int? PromptTokens { get; set; }

    public int? CompletionTokens { get; set; }

    public int? DurationMs { get; set; }
}

/// <summary>
/// Langage indiqué par l'utilisateur pour un fichier non reconnu ou mal reconnu. Sert d'exemple à la détection
/// (même hash, même extension, même interpréteur, contenu proche) et à l'IA.
/// </summary>
public sealed class LanguageCorrectionEntity
{
    public long Id { get; set; }

    public string Sha256 { get; set; } = string.Empty;

    /// <summary>Chemin du fichier corrigé (information).</summary>
    public string Path { get; set; } = string.Empty;

    public string? Extension { get; set; }

    public string? Interpreter { get; set; }

    public ScriptLanguage Language { get; set; }

    /// <summary>Mots caractéristiques du contenu, séparés par des espaces.</summary>
    public string Features { get; set; } = string.Empty;

    /// <summary>Début du contenu (secrets masqués), fourni à l'IA comme exemple.</summary>
    public string Sample { get; set; } = string.Empty;

    public DateTime CreatedAtUtc { get; set; }
}
