using System.Globalization;
using System.Net;
using System.Text;
using ScriptDeepView.Core.Localization;
using ScriptDeepView.Core.Model;

namespace ScriptDeepView.Application.Reporting;

/// <summary>
/// Rapport HTML autonome (un seul fichier, styles intégrés, aucun script, aucune ressource externe).
/// Tout texte issu des scripts analysés (chemins, extraits, réponses de l'IA) est encodé : le rapport peut être ouvert
/// sans risque même si un script contient du HTML ou du JavaScript. Une politique CSP interdit en plus tout script.
/// </summary>
public static class HtmlReportWriter
{
    private const string Stylesheet = """
        :root{--fg:#1d2330;--muted:#5b6475;--bg:#f6f7f9;--card:#fff;--line:#dfe3ea;--crit:#8b1e3f;--high:#c0392b;--med:#d68910;--low:#2e86c1;--info:#6c7a89}
        @media (prefers-color-scheme:dark){:root{--fg:#e7eaf0;--muted:#a3abb9;--bg:#15181e;--card:#1e222a;--line:#323845}}
        *{box-sizing:border-box}body{margin:0;font:14px/1.5 system-ui,-apple-system,"Segoe UI",Roboto,sans-serif;color:var(--fg);background:var(--bg)}
        header,main{max-width:1200px;margin:0 auto;padding:16px 24px}h1{font-size:22px;margin:8px 0}h2{font-size:17px;margin:24px 0 8px}
        .meta{color:var(--muted);font-size:13px}.cards{display:flex;flex-wrap:wrap;gap:12px;margin:12px 0}
        .card{background:var(--card);border:1px solid var(--line);border-radius:8px;padding:10px 14px;min-width:120px}
        .card b{display:block;font-size:20px}table{border-collapse:collapse;width:100%;background:var(--card);border:1px solid var(--line)}
        th,td{text-align:left;padding:6px 8px;border-bottom:1px solid var(--line);vertical-align:top}th{font-size:12px;text-transform:uppercase;color:var(--muted)}
        details{background:var(--card);border:1px solid var(--line);border-radius:8px;margin:8px 0}summary{cursor:pointer;padding:10px 14px;font-weight:600}
        details>div{padding:0 14px 12px}code,pre{font:12px/1.45 ui-monospace,SFMono-Regular,Menlo,Consolas,monospace}
        pre{white-space:pre-wrap;word-break:break-all;background:var(--bg);border:1px solid var(--line);border-radius:6px;padding:6px 8px;margin:4px 0}
        .sev{display:inline-block;border-radius:4px;padding:0 6px;color:#fff;font-size:12px;font-weight:600}
        .Critical{background:var(--crit)}.High{background:var(--high)}.Medium{background:var(--med)}.Low{background:var(--low)}.Info{background:var(--info)}
        .ai{border-left:3px solid var(--low);padding-left:10px;margin:8px 0}.user{border-left:3px solid var(--med);padding-left:10px;margin:8px 0;white-space:pre-wrap}.path{word-break:break-all}.fix{color:var(--muted)}
        footer{max-width:1200px;margin:24px auto;padding:0 24px;color:var(--muted);font-size:12px}
        """;

    public static string Render(ScanReport report)
    {
        using var writer = new StringWriter(CultureInfo.InvariantCulture);
        Write(report, writer);
        return writer.ToString();
    }

    public static async Task WriteAsync(ScanReport report, Stream output, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(output);
        var html = Render(report);
        var bytes = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(html);
        await output.WriteAsync(bytes, ct).ConfigureAwait(false);
    }

    public static void Write(ScanReport report, TextWriter w)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(w);
        var culture = Strings.EffectiveCulture;
        var title = Strings.Format("Report.Title", report.ScanId);

        w.Write("<!DOCTYPE html>\n<html lang=\"");
        w.Write(E(culture.TwoLetterISOLanguageName));
        w.Write("\">\n<head>\n<meta charset=\"utf-8\">\n");
        // Aucun script, aucune ressource externe, aucun formulaire : seuls les styles intégrés sont autorisés.
        w.Write("<meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'none'; style-src 'unsafe-inline'; img-src data:; base-uri 'none'; form-action 'none'\">\n");
        w.Write("<meta name=\"referrer\" content=\"no-referrer\">\n<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\n");
        w.Write($"<title>{E(title)}</title>\n<style>{Stylesheet}</style>\n</head>\n<body>\n<header>\n");
        w.Write($"<h1>{E(title)}</h1>\n<div class=\"meta\">");
        w.Write(E(Strings.Format(
            "Report.Meta",
            report.StartedAtUtc.ToLocalTime().ToString("g", culture),
            Strings.TryGet($"Enum.ScanStatus.{report.Status}") ?? report.Status,
            report.ToolVersion,
            report.RulesetVersion)));
        if (report.AiProvider is not null)
        {
            w.Write("<br>");
            w.Write(E(Strings.Format("Report.Ai", report.AiProvider, report.AiModel)));
        }

        w.Write("</div>\n<div class=\"meta\">");
        w.Write(E(Strings.Get("Report.Roots")));
        w.Write(" ");
        w.Write(string.Join(" · ", report.Roots.Select(r => $"<code class=\"path\">{E(r)}</code>")));
        w.Write("</div>\n");
        if (report.SelectedFrom is { } total)
        {
            w.Write($"<div class=\"meta\">{E(Strings.Format("Report.Selection", report.Files.Count, total))}</div>\n");
        }

        if (report.OmittedFindings is { } omitted)
        {
            w.Write($"<div class=\"meta\">{E(Strings.Format("Report.OmittedFindings", omitted))}</div>\n");
        }

        if (report.HiddenFalsePositives is { } hidden)
        {
            w.Write($"<div class=\"meta\">{E(Strings.Format("Report.HiddenFalsePositives", hidden))}</div>\n");
        }

        if (report.HiddenExclusions is { } excluded)
        {
            w.Write($"<div class=\"meta\">{E(Strings.Format("Report.HiddenExclusions", excluded))}</div>\n");
        }

        w.Write("</header>\n<main>\n");

        // Synthèse.
        w.Write("<div class=\"cards\">");
        Card(w, Strings.Get("Report.Files"), report.Totals.Files);
        Card(w, Strings.Get("Report.Findings"), report.Totals.Findings);
        foreach (var (severity, count) in report.Totals.BySeverity)
        {
            Card(w, Sev(severity), count);
        }

        w.Write("</div>\n");

        if (report.Totals.ByLanguage.Count > 0)
        {
            w.Write($"<h2>{E(Strings.Get("Report.Languages"))}</h2>\n<table><thead><tr><th>{E(Strings.Get("Report.Language"))}</th><th>{E(Strings.Get("Report.Files"))}</th></tr></thead><tbody>");
            foreach (var (lang, count) in report.Totals.ByLanguage)
            {
                w.Write($"<tr><td>{E(Lang(lang))}</td><td>{count.ToString(culture)}</td></tr>");
            }

            w.Write("</tbody></table>\n");
        }

        // Fichiers : les plus risqués d'abord.
        var files = report.Files
            .OrderByDescending(f => f.RiskScore)
            .ThenByDescending(f => f.Findings.Count == 0 ? -1 : f.Findings.Max(x => (int)Enum.Parse<Severity>(x.Severity)))
            .ThenByDescending(f => f.Findings.Count)
            .ThenBy(f => f.Path, StringComparer.Ordinal)
            .ToList();
        w.Write($"<h2>{E(Strings.Get("Report.FileDetails"))}</h2>\n<div class=\"meta\">{E(Strings.Get("Report.RiskHelp"))}</div>\n");
        foreach (var f in files)
        {
            var open = f.Findings.Any(x => x.Severity is "Critical" or "High") ? " open" : string.Empty;
            w.Write($"<details{open}><summary>");
            if (f.RiskLevel is { } level)
            {
                w.Write($"<span class=\"sev {Css(level)}\">{E(Strings.Format("Report.Risk", f.RiskScore))}</span> ");
            }

            w.Write($"<span class=\"path\">{E(f.Path)}</span> — {E(Lang(f.Language))}");
            if (f.LanguageVersion is not null)
            {
                w.Write($" {E(f.LanguageVersion)}");
            }

            w.Write($" · {E(Strings.Format("Report.FindingCount", f.Findings.Count))}</summary>\n<div>");
            w.Write($"<div class=\"meta\">{E(Strings.Format("Report.FileMeta", f.Lines, f.SizeBytes, f.Sha256))}</div>");
            if (f.Signature is { } signature)
            {
                w.Write($"<div class=\"meta\"><b>{E(Strings.Get("Report.Signature"))}</b> {E(signature.Description)}</div>");
            }

            if (f.Ai is { } ai)
            {
                w.Write("<div class=\"ai\"><b>");
                w.Write(E(Strings.Get("Report.AiSummary")));
                w.Write("</b>");
                if (ai.Risk is not null)
                {
                    w.Write($" <span class=\"sev {Css(ai.Risk)}\">{E(Sev(ai.Risk))}</span>");
                }

                w.Write($"<div>{E(ai.Summary)}</div>");
                if (ai.UserExamples is { } examples)
                {
                    w.Write($"<div class=\"meta\">{E(Strings.Format("Report.AiExamples", examples))}</div>");
                }

                if (ai.Truncated)
                {
                    w.Write($"<div class=\"meta\">{E(Strings.Get("Report.AiTruncated"))}</div>");
                }

                w.Write("</div>");
            }

            if (f.Findings.Count > 0 || f.Ai?.Findings.Count > 0)
            {
                w.Write($"<table><thead><tr><th>{E(Strings.Get("Report.Severity"))}</th><th>{E(Strings.Get("Report.Line"))}</th><th>{E(Strings.Get("Report.Rule"))}</th><th>{E(Strings.Get("Report.Finding"))}</th></tr></thead><tbody>");
                foreach (var x in f.Findings)
                {
                    var review = f.Ai?.Reviews.FirstOrDefault(r => r.RuleId == x.RuleId && r.Line == x.Line);
                    w.Write($"<tr><td><span class=\"sev {Css(x.Severity)}\">{E(Sev(x.Severity))}</span></td><td>{x.Line.ToString(culture)}</td><td><code>{E(x.RuleId)}</code><br><span class=\"meta\">{E(Strings.TryGet($"Enum.FindingCategory.{x.Category}") ?? x.Category)}</span></td><td>{E(x.Title)}");
                    if (x.Snippet.Length > 0)
                    {
                        w.Write($"<pre>{E(x.Snippet)}</pre>");
                    }

                    if (x.Fix.Length > 0)
                    {
                        w.Write($"<div class=\"fix\">→ {E(x.Fix)}</div>");
                    }

                    if (review is not null)
                    {
                        w.Write($"<div class=\"ai\">{E(Strings.TryGet($"Enum.AiVerdict.{review.Verdict}") ?? review.Verdict)} : {E(review.Explanation)}</div>");
                    }

                    WriteUserReview(w, x.UserStatus, x.UserComment);
                    if (x.ExclusionReason is { } reason)
                    {
                        w.Write($"<div class=\"user\"><b>{E(Strings.Get("Report.Excluded"))}</b> : {E(reason)}</div>");
                    }

                    w.Write("</td></tr>");
                }

                foreach (var x in f.Ai?.Findings ?? [])
                {
                    w.Write($"<tr><td><span class=\"sev {Css(x.Severity)}\">{E(Sev(x.Severity))}</span></td><td>{x.Line.ToString(culture)}</td><td><code>IA</code><br><span class=\"meta\">{E(Strings.TryGet($"Enum.FindingCategory.{x.Category}") ?? x.Category)}</span></td><td>{E(x.Title)}<div>{E(x.Explanation)}</div>");
                    if (x.Fix.Length > 0)
                    {
                        w.Write($"<div class=\"fix\">→ {E(x.Fix)}</div>");
                    }

                    WriteUserReview(w, x.UserStatus, x.UserComment);
                    w.Write("</td></tr>");
                }

                w.Write("</tbody></table>");
            }

            w.Write("</div></details>\n");
        }

        w.Write("</main>\n<footer>");
        w.Write(E(Strings.Format("Report.Footer", report.ToolVersion)));
        w.Write("</footer>\n</body>\n</html>\n");
    }

    /// <summary>Statut et commentaire de l'utilisateur.</summary>
    private static void WriteUserReview(TextWriter w, string? status, string? comment)
    {
        if (status is null && comment is null)
        {
            return;
        }

        var label = Strings.TryGet($"Enum.FindingStatus.{status ?? "ToReview"}") ?? status;
        w.Write($"<div class=\"user\"><b>{E(label)}</b>{(comment is null ? string.Empty : " : " + E(comment))}</div>");
    }

    private static void Card(TextWriter w, string label, int value) =>
        w.Write($"<div class=\"card\"><b>{value.ToString(Strings.EffectiveCulture)}</b>{E(label)}</div>");

    /// <summary>Encode un texte pour le HTML (contenu et attributs).</summary>
    internal static string E(string? text) => WebUtility.HtmlEncode(text ?? string.Empty);

    private static string Sev(string severity) => Strings.TryGet($"Enum.Severity.{severity}") ?? severity;

    private static string Lang(string language) => Strings.TryGet($"Enum.ScriptLanguage.{language}") ?? language;

    /// <summary>Classe CSS d'une gravité : uniquement les valeurs connues (jamais un texte arbitraire dans un attribut).</summary>
    private static string Css(string severity) => Enum.TryParse<Severity>(severity, out var s) && Enum.IsDefined(s) ? s.ToString() : "Info";
}
