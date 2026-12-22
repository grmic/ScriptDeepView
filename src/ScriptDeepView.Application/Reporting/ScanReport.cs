using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using ScriptDeepView.Core.Analysis;
using ScriptDeepView.Core.Model;
using ScriptDeepView.Storage;
using ScriptDeepView.Storage.Entities;

namespace ScriptDeepView.Application.Reporting;

/// <summary>Rapport d'un scan, prêt à être sérialisé (JSON) ou affiché. Textes des règles localisés.</summary>
public sealed record ScanReport(
    long ScanId,
    DateTime StartedAtUtc,
    DateTime? CompletedAtUtc,
    string Status,
    IReadOnlyList<string> Roots,
    string ToolVersion,
    string RulesetVersion,
    ScanTotals Totals,
    IReadOnlyList<FileReport> Files,
    string? AiProvider = null,
    string? AiModel = null);

public sealed record ScanTotals(
    int Files,
    int Reused,
    int Findings,
    IReadOnlyDictionary<string, int> BySeverity,
    IReadOnlyDictionary<string, int> ByLanguage);

public sealed record FileReport(
    string Path,
    string Language,
    string? LanguageVersion,
    string? LanguageVersionEvidence,
    double DetectionConfidence,
    string Sha256,
    long SizeBytes,
    int Lines,
    bool Reused,
    IReadOnlyList<FindingReport> Findings,
    AiReport? Ai = null);

/// <summary>Analyse IA d'un fichier : description, risque, constats complémentaires et avis sur les constats statiques.</summary>
public sealed record AiReport(
    string Summary,
    string? Risk,
    bool Truncated,
    IReadOnlyList<AiFindingReport> Findings,
    IReadOnlyList<AiReviewReport> Reviews);

public sealed record AiFindingReport(string Category, string Severity, int Line, string Title, string Explanation, string Fix);

public sealed record AiReviewReport(string RuleId, int Line, string Verdict, string Explanation);

public sealed record FindingReport(
    string RuleId,
    string Category,
    string Severity,
    int Line,
    int Column,
    string Title,
    string Fix,
    string Snippet);

public static class ScanReportBuilder
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        // Les accents restent lisibles ; les caractères HTML sensibles restent échappés.
        Encoder = JavaScriptEncoder.Create(System.Text.Unicode.UnicodeRanges.All),
    };

    /// <param name="store">Base des scans.</param>
    /// <param name="scanId">Scan à restituer.</param>
    /// <param name="describe">Métadonnées des règles (titre, correction) par identifiant ; une règle inconnue est affichée par son identifiant.</param>
    /// <param name="minimumSeverity">Gravité minimale retenue.</param>
    /// <param name="ct">Annulation.</param>
    public static async Task<ScanReport?> BuildAsync(ScanStore store, long scanId, Func<string, RuleDescriptor?> describe, Severity minimumSeverity = Severity.Info, CancellationToken ct = default)
    {
        var scan = await store.GetScanAsync(scanId, ct).ConfigureAwait(false);
        if (scan is null)
        {
            return null;
        }

        var files = await store.GetFilesAsync(scanId, ct).ConfigureAwait(false);
        var culture = (ScriptDeepView.Core.Localization.Strings.Culture ?? System.Globalization.CultureInfo.CurrentUICulture).TwoLetterISOLanguageName;
        var ai = await store.GetAiAnalysesForScanAsync(scan, culture, ct).ConfigureAwait(false);
        return Build(scan, files, describe, minimumSeverity, ai);
    }

    public static ScanReport Build(ScanEntity scan, IReadOnlyList<ScriptFileEntity> files, Func<string, RuleDescriptor?> describe, Severity minimumSeverity = Severity.Info, IReadOnlyDictionary<string, AiAnalysisEntity>? ai = null)
    {
        var fileReports = files.Select(f => new FileReport(
            f.Path,
            f.Language.ToString(),
            f.LanguageVersion,
            f.LanguageVersionEvidence,
            f.DetectionConfidence,
            f.Sha256,
            f.SizeBytes,
            f.LineCount,
            f.Reused,
            f.Findings
                .Where(x => x.Severity >= minimumSeverity)
                .OrderByDescending(x => x.Severity).ThenBy(x => x.Line)
                .Select(x => new FindingReport(
                    x.RuleId,
                    x.Category.ToString(),
                    x.Severity.ToString(),
                    x.Line,
                    x.Column,
                    describe(x.RuleId)?.Title ?? x.RuleId,
                    describe(x.RuleId)?.Fix ?? string.Empty,
                    x.Snippet))
                .ToList(),
            ai is not null && ai.TryGetValue(f.Sha256, out var a) ? ToReport(a, minimumSeverity) : null)).ToList();

        var all = fileReports.SelectMany(f => f.Findings).ToList();
        var totals = new ScanTotals(
            files.Count,
            files.Count(f => f.Reused),
            all.Count,
            Enum.GetValues<Severity>().Reverse().ToDictionary(s => s.ToString(), s => all.Count(x => x.Severity == s.ToString())),
            files.GroupBy(f => f.Language.ToString()).OrderByDescending(g => g.Count()).ToDictionary(g => g.Key, g => g.Count()));

        return new ScanReport(
            scan.Id,
            scan.StartedAtUtc,
            scan.CompletedAtUtc,
            scan.Status.ToString(),
            scan.Roots.Split('\n', StringSplitOptions.RemoveEmptyEntries),
            scan.ToolVersion,
            scan.RulesetVersion,
            totals,
            fileReports,
            scan.AiProvider,
            scan.AiModel);
    }

    private static AiReport ToReport(AiAnalysisEntity a, Severity minimumSeverity)
    {
        var details = AiEnricher.ReadDetails(a.FindingsJson);
        return new AiReport(
            a.Summary,
            a.Risk?.ToString(),
            a.Truncated,
            details.Findings
                .Where(f => f.Severity >= minimumSeverity)
                .OrderByDescending(f => f.Severity).ThenBy(f => f.Line)
                .Select(f => new AiFindingReport(f.Category.ToString(), f.Severity.ToString(), f.Line, f.Title, f.Explanation, f.Fix))
                .ToList(),
            details.Reviews.Select(r => new AiReviewReport(r.RuleId, r.Line, r.Verdict.ToString(), r.Explanation)).ToList());
    }

    public static string ToJson(ScanReport report) => JsonSerializer.Serialize(report, JsonOptions);

    public static Task WriteJsonAsync(ScanReport report, Stream output, CancellationToken ct = default) =>
        JsonSerializer.SerializeAsync(output, report, JsonOptions, ct);
}
