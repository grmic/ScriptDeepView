using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ScriptDeepView.Core.Archives;
using ScriptDeepView.Core.Localization;

namespace ScriptDeepView.Application.Reporting;

/// <summary>
/// Export SARIF 2.1.0 (OASIS) : lisible par GitHub code scanning, Azure DevOps, VS Code (SARIF Viewer), DefectDojo…
/// Les extraits proviennent de la base, où les secrets sont déjà masqués.
/// </summary>
public static class SarifReportWriter
{
    public const string SchemaUri = "https://json.schemastore.org/sarif-2.1.0.json";
    public const string Version = "2.1.0";

    /// <summary>Identifiant des constats proposés par l'IA (pas de règle statique associée).</summary>
    public const string AiRuleId = "SDV-AI";

    /// <param name="report">Rapport du scan.</param>
    /// <param name="output">Flux de sortie (UTF-8).</param>
    /// <param name="baseDirectory">
    /// Dossier de référence (racine d'un dépôt) : les fichiers qu'il contient sont exprimés en chemins relatifs
    /// (<c>uriBaseId = SRCROOT</c>), comme l'attend GitHub code scanning. <c>null</c> = URI <c>file://</c> absolues.
    /// </param>
    /// <param name="includeAi">Ajoute les constats proposés par l'IA.</param>
    /// <param name="ct">Annulation.</param>
    public static async Task WriteAsync(ScanReport report, Stream output, string? baseDirectory = null, bool includeAi = true, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(output);
        await using var json = new Utf8JsonWriter(output, new JsonWriterOptions { Indented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.Create(System.Text.Unicode.UnicodeRanges.All) });
        Write(report, json, baseDirectory, includeAi);
        await json.FlushAsync(ct).ConfigureAwait(false);
    }

    public static string Render(ScanReport report, string? baseDirectory = null, bool includeAi = true)
    {
        using var stream = new MemoryStream();
        using (var json = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.Create(System.Text.Unicode.UnicodeRanges.All) }))
        {
            Write(report, json, baseDirectory, includeAi);
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static void Write(ScanReport report, Utf8JsonWriter w, string? baseDirectory, bool includeAi)
    {
        var culture = Strings.EffectiveCulture.TwoLetterISOLanguageName;
        var root = baseDirectory is null ? null : Path.TrimEndingDirectorySeparator(Path.GetFullPath(baseDirectory));

        // Règles citées par les constats, dans l'ordre de première apparition (ruleIndex).
        var rules = new List<(string Id, string Title, string Fix, string Category, string Severity)>();
        var ruleIndex = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var f in report.Files.SelectMany(f => f.Findings))
        {
            if (ruleIndex.TryAdd(f.RuleId, rules.Count))
            {
                rules.Add((f.RuleId, f.Title, f.Fix, f.Category, f.Severity));
            }
        }

        var hasAi = includeAi && report.Files.Any(f => f.Ai?.Findings.Count > 0);
        if (hasAi)
        {
            ruleIndex[AiRuleId] = rules.Count;
            rules.Add((AiRuleId, Strings.Get("Report.Sarif.AiRule"), string.Empty, "Security", "Medium"));
        }

        w.WriteStartObject();
        w.WriteString("$schema", SchemaUri);
        w.WriteString("version", Version);
        w.WriteStartArray("runs");
        w.WriteStartObject();

        w.WriteStartObject("tool");
        w.WriteStartObject("driver");
        w.WriteString("name", "ScriptDeepView");
        w.WriteString("semanticVersion", report.ToolVersion);
        w.WriteString("version", report.ToolVersion);
        w.WriteString("informationUri", "https://github.com/grmic/ScriptDeepView");
        w.WriteStartArray("rules");
        foreach (var r in rules)
        {
            w.WriteStartObject();
            w.WriteString("id", r.Id);
            w.WriteStartObject("shortDescription");
            w.WriteString("text", r.Title);
            w.WriteEndObject();
            if (r.Fix.Length > 0)
            {
                w.WriteStartObject("help");
                w.WriteString("text", r.Fix);
                w.WriteEndObject();
            }

            w.WriteStartObject("defaultConfiguration");
            w.WriteString("level", Level(r.Severity));
            w.WriteEndObject();
            w.WriteStartObject("properties");
            w.WriteStartArray("tags");
            w.WriteStringValue(r.Category.ToLowerInvariant());
            w.WriteEndArray();
            if (r.Category == "Security")
            {
                w.WriteString("security-severity", SecuritySeverity(r.Severity));
            }

            w.WriteEndObject();
            w.WriteEndObject();
        }

        w.WriteEndArray();
        w.WriteEndObject();
        w.WriteEndObject();

        if (root is not null)
        {
            w.WriteStartObject("originalUriBaseIds");
            w.WriteStartObject("SRCROOT");
            w.WriteString("uri", new Uri(root + Path.DirectorySeparatorChar).AbsoluteUri);
            w.WriteEndObject();
            w.WriteEndObject();
        }

        w.WriteStartArray("results");
        foreach (var file in report.Files)
        {
            foreach (var f in file.Findings)
            {
                WriteResult(w, f.RuleId, ruleIndex[f.RuleId], f.Severity, f.Title, f.Fix, file.Path, f.Line, f.Column, f.Snippet, root, "static", f.UserStatus, f.UserComment, file.RiskScore, f.ExclusionReason);
            }

            if (!hasAi)
            {
                continue;
            }

            foreach (var a in file.Ai?.Findings ?? [])
            {
                var text = string.IsNullOrWhiteSpace(a.Explanation) ? a.Title : $"{a.Title} — {a.Explanation}";
                WriteResult(w, AiRuleId, ruleIndex[AiRuleId], a.Severity, text, a.Fix, file.Path, a.Line, 0, string.Empty, root, "ai", a.UserStatus, a.UserComment, file.RiskScore, null);
            }
        }

        w.WriteEndArray();

        w.WriteStartArray("invocations");
        w.WriteStartObject();
        w.WriteBoolean("executionSuccessful", report.Status == "Completed");
        w.WriteString("startTimeUtc", DateTime.SpecifyKind(report.StartedAtUtc, DateTimeKind.Utc).ToString("O", System.Globalization.CultureInfo.InvariantCulture));
        if (report.CompletedAtUtc is { } end)
        {
            w.WriteString("endTimeUtc", DateTime.SpecifyKind(end, DateTimeKind.Utc).ToString("O", System.Globalization.CultureInfo.InvariantCulture));
        }

        w.WriteEndObject();
        w.WriteEndArray();

        w.WriteString("language", culture);
        w.WriteStartObject("properties");
        w.WriteNumber("scanId", report.ScanId);
        w.WriteString("rulesetVersion", report.RulesetVersion);
        w.WriteEndObject();

        w.WriteEndObject();
        w.WriteEndArray();
        w.WriteEndObject();
    }

    private static void WriteResult(Utf8JsonWriter w, string ruleId, int index, string severity, string message, string fix, string path, int line, int column, string snippet, string? root, string source, string? status, string? comment, int scriptRisk, string? exclusion)
    {
        w.WriteStartObject();
        w.WriteString("ruleId", ruleId);
        w.WriteNumber("ruleIndex", index);
        w.WriteString("level", Level(severity));
        w.WriteStartObject("message");
        w.WriteString("text", fix.Length > 0 ? $"{message} → {fix}" : message);
        w.WriteEndObject();

        // Entrée d'archive (a.zip!/x/y.sh) : la localisation pointe sur l'archive, le chemin interne est donné en propriété.
        var sep = path.IndexOf(ArchiveExplorer.Separator, StringComparison.Ordinal);
        var physical = sep < 0 ? path : path[..sep];
        var entry = sep < 0 ? null : path[(sep + ArchiveExplorer.Separator.Length)..];

        w.WriteStartArray("locations");
        w.WriteStartObject();
        w.WriteStartObject("physicalLocation");
        w.WriteStartObject("artifactLocation");
        WriteUri(w, physical, root);
        w.WriteEndObject();
        if (line > 0 && entry is null)
        {
            w.WriteStartObject("region");
            w.WriteNumber("startLine", line);
            if (column > 0)
            {
                w.WriteNumber("startColumn", column);
            }

            if (snippet.Length > 0)
            {
                w.WriteStartObject("snippet");
                w.WriteString("text", snippet);
                w.WriteEndObject();
            }

            w.WriteEndObject();
        }

        w.WriteEndObject();
        w.WriteEndObject();
        w.WriteEndArray();

        w.WriteStartObject("partialFingerprints");
        w.WriteString("sdvFindingHash/v1", Fingerprint(ruleId, path, snippet.Length > 0 ? snippet : message));
        w.WriteEndObject();

        if (ReportFilter.IsFalsePositive(status) || exclusion is not null)
        {
            // Faux positif ou règle ignorée, inclus à la demande : signalé comme écarté, pour que les outils ne l'affichent pas comme une alerte.
            w.WriteStartArray("suppressions");
            w.WriteStartObject();
            w.WriteString("kind", "external");
            w.WriteString("status", "accepted");
            if ((exclusion ?? comment) is { } justification)
            {
                w.WriteString("justification", justification);
            }

            w.WriteEndObject();
            w.WriteEndArray();
        }

        w.WriteStartObject("properties");
        w.WriteString("severity", severity);
        w.WriteString("source", source);
        w.WriteNumber("scriptRiskScore", scriptRisk);
        if (status is not null)
        {
            w.WriteString("userStatus", status);
        }

        if (comment is not null)
        {
            w.WriteString("userComment", comment);
        }

        if (entry is not null)
        {
            w.WriteString("archiveEntry", entry);
            if (line > 0)
            {
                w.WriteNumber("archiveEntryLine", line);
            }
        }

        w.WriteEndObject();
        w.WriteEndObject();
    }

    private static void WriteUri(Utf8JsonWriter w, string path, string? root)
    {
        if (root is not null && IsUnder(path, root))
        {
            var relative = Path.GetRelativePath(root, path).Replace(Path.DirectorySeparatorChar, '/');
            w.WriteString("uri", string.Join('/', relative.Split('/').Select(Uri.EscapeDataString)));
            w.WriteString("uriBaseId", "SRCROOT");
            return;
        }

        w.WriteString("uri", Path.IsPathFullyQualified(path) ? new Uri(path).AbsoluteUri : string.Join('/', path.Replace('\\', '/').Split('/').Select(Uri.EscapeDataString)));
    }

    private static bool IsUnder(string path, string root)
    {
        var comparison = OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        return path.StartsWith(root + Path.DirectorySeparatorChar, comparison);
    }

    internal static string Level(string severity) => severity switch
    {
        "Critical" or "High" => "error",
        "Medium" => "warning",
        _ => "note",
    };

    /// <summary>Score CVSS indicatif utilisé par GitHub pour classer les alertes de sécurité.</summary>
    internal static string SecuritySeverity(string severity) => severity switch
    {
        "Critical" => "9.5",
        "High" => "8.0",
        "Medium" => "5.5",
        "Low" => "3.0",
        _ => "1.0",
    };

    private static string Fingerprint(string ruleId, string path, string text)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes($"{ruleId}\n{path}\n{text.Trim()}"));
        return Convert.ToHexStringLower(bytes.AsSpan(0, 16));
    }
}
