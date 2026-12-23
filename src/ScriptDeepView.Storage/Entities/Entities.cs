using ScriptDeepView.Core.Model;
using ScriptDeepView.Core.Signatures;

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

    /// <summary>
    /// Signature, telle que contrôlée sur l'ordinateur et à la date du scan ; <c>null</c> si elle ne l'a pas été (autre langage que
    /// PowerShell, scan antérieur à la 0.10.0).
    /// </summary>
    public SignatureStatus? Signature { get; set; }

    public string? SignatureSigner { get; set; }

    public string? SignatureIssuer { get; set; }

    public string? SignatureThumbprint { get; set; }

    public DateTime? SignatureTimestampUtc { get; set; }

    /// <summary>Résultats repris d'une analyse précédente du même contenu (même hash, mêmes règles).</summary>
    public bool Reused { get; set; }

    /// <summary>Au moins un contrôle a été abandonné : ce résultat n'est pas repris lors des scans suivants.</summary>
    public bool Incomplete { get; set; }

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

    /// <summary>Le modèle n'a lu qu'une partie du script.</summary>
    public bool Truncated { get; set; }

    /// <summary>Contexte du modèle, en jetons ; <c>null</c> = 16 384 (analyses antérieures à la 0.5.1).</summary>
    public int? ContextLength { get; set; }

    /// <summary>Nombre de parties analysées ; <c>null</c> si le découpage des longs scripts était désactivé.</summary>
    public int? Parts { get; set; }

    /// <summary>Avis de l'utilisateur donnés en exemple à l'IA ; <c>null</c> = aucun.</summary>
    public int? ExampleCount { get; set; }

    /// <summary>Empreinte de ces avis : d'autres avis semblables font refaire l'analyse.</summary>
    public string? ExamplesKey { get; set; }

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

/// <summary>Avis de l'utilisateur sur un constat.</summary>
public enum FindingStatus
{
    ToReview = 0,
    Positive = 1,
    FalsePositive = 2,
}

/// <summary>
/// Statut et commentaire donnés par l'utilisateur à un constat. Indépendants des scans : la clé identifie le fichier, la règle
/// et le code concerné, si bien que l'avis est retrouvé au scan suivant tant que ce code n'a pas changé.
/// </summary>
public sealed class FindingAnnotationEntity
{
    public long Id { get; set; }

    /// <summary>Empreinte du constat (<c>FindingKey</c>).</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>Fichier concerné (information).</summary>
    public string Path { get; set; } = string.Empty;

    public string RuleId { get; set; } = string.Empty;

    public FindingStatus Status { get; set; }

    public string Comment { get; set; } = string.Empty;

    /// <summary>
    /// Code concerné (secrets masqués), ou titre d'un constat de l'IA : sert d'exemple à l'IA. <c>null</c> pour un avis antérieur à la 0.10.0.
    /// </summary>
    public string? Example { get; set; }

    public ScriptLanguage? Language { get; set; }

    public DateTime UpdatedAtUtc { get; set; }
}

/// <summary>Règle que l'utilisateur ignore dans un fichier ou un dossier (sous-dossiers compris), avec son motif.</summary>
public sealed class RuleExclusionEntity
{
    public long Id { get; set; }

    public string RuleId { get; set; } = string.Empty;

    /// <summary>Fichier, dossier ou archive.</summary>
    public string Path { get; set; } = string.Empty;

    /// <summary>Vaut pour tout ce que contient <see cref="Path"/>.</summary>
    public bool IsFolder { get; set; }

    public string Reason { get; set; } = string.Empty;

    public DateTime CreatedAtUtc { get; set; }
}

/// <summary>Mesure de vitesse de l'IA : une ligne par scan ayant produit de nouvelles analyses.</summary>
public sealed class AiBenchmarkEntity
{
    public long Id { get; set; }

    public DateTime CreatedAtUtc { get; set; }

    /// <summary>Scan mesuré (information : la mesure survit à la suppression du scan).</summary>
    public long ScanId { get; set; }

    public string Provider { get; set; } = string.Empty;

    public string Model { get; set; } = string.Empty;

    /// <summary>Matériel utilisé par le moteur intégré ; <c>null</c> pour un service externe, qui ne l'indique pas.</summary>
    public string? Device { get; set; }

    public string ToolVersion { get; set; } = string.Empty;

    public int Scripts { get; set; }

    public long PromptTokens { get; set; }

    public long CompletionTokens { get; set; }

    /// <summary>Durée de génération des jetons, hors chargement du modèle quand le fournisseur la distingue.</summary>
    public long GenerationMs { get; set; }

    /// <summary>Durée totale des analyses.</summary>
    public long TotalMs { get; set; }

    public double TokensPerSecond { get; set; }
}
