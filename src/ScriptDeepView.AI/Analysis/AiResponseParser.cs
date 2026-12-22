using System.Text;
using System.Text.Json;
using ScriptDeepView.Core.Model;

namespace ScriptDeepView.AI.Analysis;

/// <summary>
/// Validation de la réponse du modèle. Elle est traitée comme une donnée non fiable (le script analysé peut avoir influencé
/// le modèle) : profondeur JSON limitée, valeurs inconnues écartées, textes tronqués et sans caractères de contrôle,
/// numéros de ligne bornés, nombre de constats limité.
/// </summary>
public static class AiResponseParser
{
    public const int MaxSummaryChars = 2000;
    public const int MaxTitleChars = 200;
    public const int MaxTextChars = 1000;
    public const int MaxFindings = 30;

    private static readonly JsonDocumentOptions Options = new() { MaxDepth = 16, AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip };

    /// <summary>Analyse la réponse. Lève <see cref="LlmException"/> si elle est inexploitable.</summary>
    /// <param name="text">Texte renvoyé par le modèle.</param>
    /// <param name="lineCount">Nombre de lignes du script (borne des numéros de ligne).</param>
    /// <param name="staticRuleIds">Identifiants des constats statiques transmis (seuls ceux-là peuvent être commentés).</param>
    public static AiScriptAnalysis Parse(string text, int lineCount, IReadOnlySet<string> staticRuleIds)
    {
        ArgumentNullException.ThrowIfNull(text);
        var json = ExtractJsonObject(text) ?? throw new LlmException("Réponse du modèle sans objet JSON.");
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(json, Options);
        }
        catch (JsonException ex)
        {
            throw new LlmException("Réponse du modèle : JSON invalide.", ex);
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new LlmException("Réponse du modèle : objet JSON attendu.");
            }

            var summary = Clean(GetString(root, "summary"), MaxSummaryChars, keepNewLines: true);
            if (summary.Length == 0)
            {
                throw new LlmException("Réponse du modèle sans description.");
            }

            Severity? risk = ParseSeverity(GetString(root, "risk"));
            var findings = new List<AiFinding>();
            if (root.TryGetProperty("findings", out var fs) && fs.ValueKind == JsonValueKind.Array)
            {
                foreach (var f in fs.EnumerateArray())
                {
                    if (findings.Count >= MaxFindings)
                    {
                        break;
                    }

                    if (f.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    var title = Clean(GetString(f, "title"), MaxTitleChars);
                    if (title.Length == 0 || ParseCategory(GetString(f, "category")) is not { } category)
                    {
                        continue;
                    }

                    findings.Add(new AiFinding(
                        category,
                        ParseSeverity(GetString(f, "severity")) ?? Severity.Info,
                        ClampLine(f, lineCount),
                        title,
                        Clean(GetString(f, "explanation"), MaxTextChars, keepNewLines: true),
                        Clean(GetString(f, "fix"), MaxTextChars, keepNewLines: true)));
                }
            }

            var reviews = new List<AiReview>();
            if (root.TryGetProperty("reviews", out var rs) && rs.ValueKind == JsonValueKind.Array)
            {
                foreach (var r in rs.EnumerateArray())
                {
                    if (reviews.Count >= MaxFindings)
                    {
                        break;
                    }

                    if (r.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    var ruleId = GetString(r, "ruleId")?.Trim();
                    if (ruleId is null || !staticRuleIds.Contains(ruleId))
                    {
                        continue;
                    }

                    var verdict = GetString(r, "verdict")?.Trim().ToLowerInvariant() switch
                    {
                        "confirmed" => AiVerdict.Confirmed,
                        "false_positive" or "falsepositive" or "false-positive" => AiVerdict.FalsePositive,
                        _ => AiVerdict.Uncertain,
                    };
                    reviews.Add(new AiReview(ruleId, ClampLine(r, lineCount), verdict, Clean(GetString(r, "explanation"), MaxTextChars, keepNewLines: true)));
                }
            }

            return new AiScriptAnalysis(summary, risk, findings, reviews);
        }
    }

    /// <summary>
    /// Isole l'objet JSON : retire un éventuel raisonnement (<c>&lt;think&gt;…&lt;/think&gt;</c>) et les clôtures Markdown,
    /// puis prend du premier « { » au dernier « } ».
    /// </summary>
    internal static string? ExtractJsonObject(string text)
    {
        var t = text;
        var end = t.LastIndexOf("</think>", StringComparison.OrdinalIgnoreCase);
        if (end >= 0)
        {
            t = t[(end + "</think>".Length)..];
        }

        var start = t.IndexOf('{', StringComparison.Ordinal);
        var last = t.LastIndexOf('}');
        return start >= 0 && last > start ? t[start..(last + 1)] : null;
    }

    private static string? GetString(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static int ClampLine(JsonElement obj, int lineCount)
    {
        if (!obj.TryGetProperty("line", out var v))
        {
            return 0;
        }

        var line = v.ValueKind switch
        {
            JsonValueKind.Number when v.TryGetInt32(out var n) => n,
            JsonValueKind.String when int.TryParse(v.GetString(), out var n) => n,
            _ => 0,
        };
        return line < 1 || line > lineCount ? 0 : line;
    }

    internal static Severity? ParseSeverity(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "info" => Severity.Info,
        "low" => Severity.Low,
        "medium" => Severity.Medium,
        "high" => Severity.High,
        "critical" => Severity.Critical,
        _ => null,
    };

    private static FindingCategory? ParseCategory(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "security" => FindingCategory.Security,
        "bug" => FindingCategory.Bug,
        "performance" => FindingCategory.Performance,
        _ => null,
    };

    /// <summary>Supprime les caractères de contrôle et de direction bidirectionnelle, tronque.</summary>
    internal static string Clean(string? text, int max, bool keepNewLines = false)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(Math.Min(text.Length, max + 1));
        foreach (var c in text)
        {
            if (sb.Length >= max)
            {
                break;
            }

            if (c == '\n' && keepNewLines)
            {
                sb.Append('\n');
            }
            else if (char.IsControl(c) || c is '\u2028' or '\u2029' or (>= '\u202A' and <= '\u202E') or (>= '\u2066' and <= '\u2069') or '\u200E' or '\u200F')
            {
                sb.Append(c is '\t' or '\r' or '\n' ? ' ' : '\uFFFD');
            }
            else
            {
                sb.Append(c);
            }
        }

        var result = sb.ToString().Trim();
        return text.Length > max ? result + "…" : result;
    }
}
