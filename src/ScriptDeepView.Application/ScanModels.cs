using ScriptDeepView.Core.Discovery;
using ScriptDeepView.Storage.Entities;

namespace ScriptDeepView.Application;

/// <summary>Demande de scan, indépendante de toute interface (CLI, bureau, web).</summary>
/// <param name="Discovery">Emplacements et filtres.</param>
/// <param name="Force">Réanalyse même les contenus déjà connus.</param>
/// <param name="MaxParallelism">Degré de parallélisme ; <c>null</c> = nombre de cœurs.</param>
/// <param name="Ai">Analyse IA des scripts ; <c>null</c> = analyse statique seule.</param>
/// <param name="OnlyPaths">Dans les archives, n'analyse que ces scripts (chemins <c>archive.zip!/interne</c>) ; <c>null</c> = tous.</param>
public sealed record ScanRequest(DiscoveryOptions Discovery, bool Force = false, int? MaxParallelism = null, AiScanOptions? Ai = null, IReadOnlySet<string>? OnlyPaths = null);

/// <summary>Avancement publié pendant le scan.</summary>
/// <param name="AiAnalyzed">Scripts décrits par l'IA.</param>
/// <param name="AiCurrent">Script en cours d'analyse par l'IA.</param>
/// <param name="TokensPerSecond">Vitesse de l'IA, si elle est déjà connue.</param>
public sealed record ScanProgress(int Files, int Reused, int Findings, int Errors, string? CurrentPath, int AiAnalyzed = 0, string? AiCurrent = null, double? TokensPerSecond = null);

/// <summary>Problème non bloquant rencontré pendant le scan.</summary>
/// <param name="Path">Fichier ou archive concerné.</param>
/// <param name="Kind">Type de problème (clé de localisation <c>Issue.&lt;Kind&gt;</c>).</param>
/// <param name="Detail">Message technique éventuel.</param>
public sealed record ScanIssue(string Path, string Kind, string? Detail = null);

/// <summary>Bilan d'un scan terminé.</summary>
public sealed record ScanSummary(
    long ScanId,
    ScanStatus Status,
    int Files,
    int Reused,
    int Findings,
    int Errors,
    IReadOnlyList<ScanIssue> Issues,
    TimeSpan Duration,
    int AiAnalyzed = 0,
    int Unknown = 0,
    double? TokensPerSecond = null);
