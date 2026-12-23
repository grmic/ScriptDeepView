using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using ScriptDeepView.Core.Analysis;
using ScriptDeepView.Core.Model;
using ScriptDeepView.Storage;
using ScriptDeepView.Storage.Entities;

namespace ScriptDeepView.Application.Reporting;

/// <summary>Rapport d'un scan, prêt à être sérialisé (JSON) ou affiché. Textes des règles localisés.</summary>
/// <param name="HiddenFalsePositives">Constats retirés parce que l'utilisateur les a marqués « faux positif ».</param>
/// <param name="SelectedFrom">Rapport limité à une sélection : nombre de fichiers du scan complet.</param>
/// <param name="OmittedFindings">Constats des fichiers du rapport que l'utilisateur n'a pas sélectionnés.</param>
/// <param name="HiddenExclusions">Constats retirés parce que l'utilisateur ignore leur règle dans ce fichier ou ce dossier.</param>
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
    string? AiModel = null,
    int? HiddenFalsePositives = null,
    int? SelectedFrom = null,
    int? OmittedFindings = null,
    int? HiddenExclusions = null);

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
    AiReport? Ai = null)
{
    /// <summary>Score de risque (0 à 100), calculé sur tous les constats du fichier, avant tout filtre du rapport.</summary>
    public int RiskScore { get; init; }

    /// <summary>Gravité qui fixe la tranche du score ; <c>null</c> sans constat.</summary>
    public string? RiskLevel { get; init; }

    /// <summary>Signature d'un script PowerShell ; <c>null</c> si elle n'a pas été contrôlée.</summary>
    public SignatureReport? Signature { get; init; }
}

/// <summary>Signature d'un script, contrôlée sur l'ordinateur et à la date du scan.</summary>
/// <param name="Status">Nom de <see cref="Core.Signatures.SignatureStatus"/>.</param>
/// <param name="Signer">Nom inscrit dans le certificat ; garanti seulement si la signature est valide.</param>
public sealed record SignatureReport(string Status, string? Signer, string? Issuer, string? Thumbprint, DateTime? TimestampUtc)
{
    /// <summary>Libellé court : « Valide », « Non signé »…</summary>
    [JsonIgnore]
    public string Label => Core.Localization.Strings.TryGet("Enum.SignatureStatus." + Status) ?? Status;

    /// <summary>Phrase complète, avec l'éditeur et la date.</summary>
    [JsonIgnore]
    public string Description
    {
        get
        {
            var text = Core.Localization.Strings.TryGet("Signature." + Status) is { } format
                ? string.Format(Core.Localization.Strings.EffectiveCulture, format, Signer ?? "?", Issuer ?? "?")
                : Label;
            return TimestampUtc is { } at
                ? text + " " + Core.Localization.Strings.Format("Signature.Date", at.ToLocalTime().ToString("d", Core.Localization.Strings.EffectiveCulture))
                : text;
        }
    }
}

/// <summary>Analyse IA d'un fichier : description, risque, constats complémentaires et avis sur les constats statiques.</summary>
public sealed record AiReport(
    string Summary,
    string? Risk,
    bool Truncated,
    IReadOnlyList<AiFindingReport> Findings,
    IReadOnlyList<AiReviewReport> Reviews)
{
    /// <summary>Avis de l'utilisateur sur des constats semblables, donnés en exemple au modèle ; <c>null</c> = aucun.</summary>
    public int? UserExamples { get; init; }
}

public sealed record AiFindingReport(string Category, string Severity, int Line, string Title, string Explanation, string Fix)
{
    /// <summary>Identité du constat pour l'avis de l'utilisateur (<see cref="FindingKey"/>).</summary>
    [JsonIgnore]
    public string? Key { get; init; }

    /// <summary>Statut donné par l'utilisateur (<c>Positive</c>, <c>FalsePositive</c>) ; <c>null</c> = à vérifier.</summary>
    public string? UserStatus { get; init; }

    public string? UserComment { get; init; }
}

public sealed record AiReviewReport(string RuleId, int Line, string Verdict, string Explanation);

public sealed record FindingReport(
    string RuleId,
    string Category,
    string Severity,
    int Line,
    int Column,
    string Title,
    string Fix,
    string Snippet)
{
    /// <summary>Identité du constat pour l'avis de l'utilisateur (<see cref="FindingKey"/>).</summary>
    [JsonIgnore]
    public string? Key { get; init; }

    /// <summary>Statut donné par l'utilisateur (<c>Positive</c>, <c>FalsePositive</c>) ; <c>null</c> = à vérifier.</summary>
    public string? UserStatus { get; init; }

    public string? UserComment { get; init; }

    /// <summary>Motif donné par l'utilisateur pour ignorer cette règle ici ; <c>null</c> = règle appliquée.</summary>
    public string? ExclusionReason { get; init; }
}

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
        // Le score porte sur tous les constats : la gravité minimale n'est appliquée qu'à la fin.
        var report = Build(scan, files, describe, Severity.Info, ai);
        var keys = report.Files.SelectMany(f => f.Findings.Select(x => x.Key).Concat(f.Ai?.Findings.Select(x => x.Key) ?? [])).OfType<string>().ToList();
        var annotations = await store.FindAnnotationsAsync(keys, ct).ConfigureAwait(false);
        report = annotations.Count == 0 ? report : Annotate(report, annotations);
        var exclusions = new RuleExclusions(await store.ListExclusionsAsync(ct).ConfigureAwait(false));
        report = report with { Files = [.. report.Files.Select(f => Score(Exclude(f, exclusions)))] };
        return ReportFilter.AtLeast(report, minimumSeverity);
    }

    private static FileReport Exclude(FileReport file, RuleExclusions exclusions) => exclusions.IsEmpty
        ? file
        : file with { Findings = [.. file.Findings.Select(f => exclusions.Find(file.Path, f.RuleId) is { } e ? f with { ExclusionReason = e.Reason } : f)] };

    private static FileReport Score(FileReport file)
    {
        var risk = RiskScore.Compute(file);
        return file with { RiskScore = risk.Value, RiskLevel = risk.Level?.ToString() };
    }

    private static ScanReport Annotate(ScanReport report, Dictionary<string, FindingAnnotationEntity> annotations)
    {
        return report with
        {
            Files = [.. report.Files.Select(f => f with
            {
                Findings = [.. f.Findings.Select(x => annotations.TryGetValue(x.Key!, out var a) ? x with { UserStatus = Status(a), UserComment = Comment(a) } : x)],
                Ai = f.Ai is null ? null : f.Ai with
                {
                    Findings = [.. f.Ai.Findings.Select(x => annotations.TryGetValue(x.Key!, out var a) ? x with { UserStatus = Status(a), UserComment = Comment(a) } : x)],
                },
            })],
        };

        static string? Status(FindingAnnotationEntity a) => a.Status == FindingStatus.ToReview ? null : a.Status.ToString();
        static string? Comment(FindingAnnotationEntity a) => a.Comment.Length == 0 ? null : a.Comment;
    }

    /// <summary>Constats du fichier avec leur clé, calculée avant tout filtre de gravité.</summary>
    private static IEnumerable<(FindingEntity Finding, string Key)> WithKeys(ScriptFileEntity f) =>
        f.Findings.Zip(FindingKey.ForStatic(f.Path, f.Sha256, [.. f.Findings.Select(x => (x.RuleId, x.Line, x.Column, x.Snippet))]));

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
            WithKeys(f)
                .Where(p => p.Finding.Severity >= minimumSeverity)
                .OrderByDescending(p => p.Finding.Severity).ThenBy(p => p.Finding.Line)
                .Select(p => (x: p.Finding, p.Key))
                .Select(p => new FindingReport(
                    p.x.RuleId,
                    p.x.Category.ToString(),
                    p.x.Severity.ToString(),
                    p.x.Line,
                    p.x.Column,
                    describe(p.x.RuleId)?.Title ?? p.x.RuleId,
                    describe(p.x.RuleId)?.Fix ?? string.Empty,
                    p.x.Snippet) { Key = p.Key })
                .ToList(),
            ai is not null && ai.TryGetValue(f.Sha256, out var a) ? ToReport(a, f.Path, minimumSeverity) : null)
        {
            Signature = f.Signature is { } s ? new SignatureReport(s.ToString(), f.SignatureSigner, f.SignatureIssuer, f.SignatureThumbprint, f.SignatureTimestampUtc) : null,
        }).ToList();

        return new ScanReport(
            scan.Id,
            scan.StartedAtUtc,
            scan.CompletedAtUtc,
            scan.Status.ToString(),
            scan.Roots.Split('\n', StringSplitOptions.RemoveEmptyEntries),
            scan.ToolVersion,
            scan.RulesetVersion,
            ReportFilter.Totals(fileReports),
            fileReports,
            scan.AiProvider,
            scan.AiModel);
    }

    private static AiReport ToReport(AiAnalysisEntity a, string path, Severity minimumSeverity)
    {
        var details = AiEnricher.ReadDetails(a.FindingsJson);
        var keys = FindingKey.ForAi(path, a.Sha256, [.. details.Findings.Select(f => (f.Line, f.Title, f.Explanation))]);
        return new AiReport(
            a.Summary,
            a.Risk?.ToString(),
            a.Truncated,
            details.Findings.Zip(keys, (f, key) => (f, key))
                .Where(p => p.f.Severity >= minimumSeverity)
                .OrderByDescending(p => p.f.Severity).ThenBy(p => p.f.Line)
                .Select(p => new AiFindingReport(p.f.Category.ToString(), p.f.Severity.ToString(), p.f.Line, p.f.Title, p.f.Explanation, p.f.Fix)
                {
                    Key = p.key,
                })
                .ToList(),
            details.Reviews.Select(r => new AiReviewReport(r.RuleId, r.Line, r.Verdict.ToString(), r.Explanation)).ToList())
        {
            UserExamples = a.ExampleCount,
        };
    }

    public static string ToJson(ScanReport report) => JsonSerializer.Serialize(report, JsonOptions);

    public static Task WriteJsonAsync(ScanReport report, Stream output, CancellationToken ct = default) =>
        JsonSerializer.SerializeAsync(output, report, JsonOptions, ct);
}
