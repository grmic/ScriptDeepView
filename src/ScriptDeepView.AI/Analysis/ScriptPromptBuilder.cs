using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using ScriptDeepView.Core.Localization;
using ScriptDeepView.Core.Model;

namespace ScriptDeepView.AI.Analysis;

/// <summary>Contexte fourni au modèle pour un script.</summary>
/// <param name="Source">Script (contenu, langage).</param>
/// <param name="LanguageVersion">Version estimée du langage, si connue.</param>
/// <param name="StaticFindings">Constats des règles statiques, que le modèle confirme ou infirme.</param>
public sealed record ScriptPromptInput(ScriptSource Source, string? LanguageVersion, IReadOnlyList<Finding> StaticFindings);

/// <summary>Options de construction du prompt.</summary>
public sealed record PromptOptions
{
    /// <summary>Nombre maximal de caractères du script envoyés au modèle (le reste est tronqué et signalé).</summary>
    public int MaxScriptChars { get; init; } = ContextBudget.ScriptChars(ContextBudget.Default);

    /// <summary>Découpe un script plus long que <see cref="MaxScriptChars"/> en parties qui se chevauchent, au lieu de n'envoyer que le début.</summary>
    public bool SplitLongScripts { get; init; }

    /// <summary>Nombre maximal de parties d'un script découpé (borne la durée d'analyse d'un très gros fichier).</summary>
    public int MaxParts { get; init; } = 20;

    /// <summary>Nombre maximal de constats statiques transmis, les plus graves d'abord (au plus <c>maxItems</c> de <c>reviews</c>).</summary>
    public int MaxStaticFindings { get; init; } = 20;

    /// <summary>Masque les secrets avant l'envoi (recommandé).</summary>
    public bool RedactSecrets { get; init; } = true;

    /// <summary>Masquage complémentaire (motifs de secrets des règles statiques), appliqué si <see cref="RedactSecrets"/>.</summary>
    public Func<string, string>? ExtraMask { get; init; }

    /// <summary>Langue des consignes et de la réponse ; <c>null</c> = langue de l'interface.</summary>
    public CultureInfo? Culture { get; init; }

    /// <summary>Titre localisé d'une règle statique (par défaut : son identifiant).</summary>
    public Func<string, string?>? RuleTitle { get; init; }
}

/// <summary>Prompt d'un script, ou d'une partie d'un script découpé.</summary>
/// <param name="FirstLine">Première ligne envoyée.</param>
/// <param name="LastLine">Dernière ligne envoyée.</param>
public sealed record ScriptPrompt(string System, string User, int FirstLine, int LastLine);

/// <summary>
/// Construit les prompts localisés. Le script est encadré par une balise contenant un identifiant aléatoire :
/// un script hostile ne peut pas « fermer » la zone de données pour injecter des consignes.
/// </summary>
public static class ScriptPromptBuilder
{
    /// <summary>Version des prompts et du schéma : un changement invalide les analyses IA en cache.</summary>
    public const string PromptVersion = "p1";

    /// <summary>Schéma de la synthèse d'un script découpé.</summary>
    public const string SummarySchema = """
        {
          "type": "object",
          "properties": { "summary": { "type": "string" } },
          "required": ["summary"],
          "additionalProperties": false
        }
        """;

    private const int MaxLineChars = 2000;

    public const string JsonSchema = """
        {
          "type": "object",
          "properties": {
            "summary": { "type": "string" },
            "risk": { "type": "string", "enum": ["none", "low", "medium", "high", "critical"] },
            "findings": {
              "type": "array",
              "maxItems": 10,
              "items": {
                "type": "object",
                "properties": {
                  "category": { "type": "string", "enum": ["security", "bug", "performance"] },
                  "severity": { "type": "string", "enum": ["info", "low", "medium", "high", "critical"] },
                  "line": { "type": "integer" },
                  "title": { "type": "string" },
                  "explanation": { "type": "string" },
                  "fix": { "type": "string" }
                },
                "required": ["category", "severity", "line", "title", "explanation", "fix"],
                "additionalProperties": false
              }
            },
            "reviews": {
              "type": "array",
              "maxItems": 20,
              "items": {
                "type": "object",
                "properties": {
                  "ruleId": { "type": "string" },
                  "line": { "type": "integer" },
                  "verdict": { "type": "string", "enum": ["confirmed", "false_positive", "uncertain"] },
                  "explanation": { "type": "string" }
                },
                "required": ["ruleId", "line", "verdict", "explanation"],
                "additionalProperties": false
              }
            }
          },
          "required": ["summary", "risk", "findings", "reviews"],
          "additionalProperties": false
        }
        """;

    /// <summary>Prompt unique : seul le début d'un script trop long est envoyé.</summary>
    public static (string System, string User, bool Truncated) Build(ScriptPromptInput input, PromptOptions? options = null)
    {
        var (parts, truncated) = BuildParts(input, (options ?? new PromptOptions()) with { SplitLongScripts = false });
        return (parts[0].System, parts[0].User, truncated);
    }

    /// <summary>
    /// Prompts d'un script : un seul, ou un par partie si <see cref="PromptOptions.SplitLongScripts"/> est actif et que le script est trop long.
    /// Chaque constat statique n'est transmis qu'une fois, avec la partie qui contient sa ligne.
    /// </summary>
    /// <returns>Les prompts, et vrai si une partie du script n'est envoyée dans aucun d'eux.</returns>
    public static (IReadOnlyList<ScriptPrompt> Parts, bool Truncated) BuildParts(ScriptPromptInput input, PromptOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(input);
        options ??= new PromptOptions();
        var tag = NewTag();

        var culture = options.Culture ?? Strings.EffectiveCulture;
        var system = Strings.FormatIn(culture, "Ai.Prompt.System", tag, Strings.GetIn(culture, "Ai.Prompt.Language"));

        var content = input.Source.Content;
        if (options.RedactSecrets)
        {
            content = SecretRedactor.Redact(options.ExtraMask is { } mask ? mask(content) : content);
        }

        var (rows, lineCount, cut) = NumberLines(content, tag, wrap: options.SplitLongScripts);
        var ranges = Split(rows, options.MaxScriptChars);
        var maxParts = options.SplitLongScripts ? Math.Max(1, options.MaxParts) : 1;
        var tooLong = ranges.Count > maxParts;
        var split = options.SplitLongScripts && ranges.Count > 1;
        var count = Math.Min(ranges.Count, maxParts);

        var parts = new List<ScriptPrompt>(count);
        var pending = input.StaticFindings.ToList();
        for (var i = 0; i < count; i++)
        {
            var part = rows.GetRange(ranges[i].Start.Value, ranges[i].End.Value - ranges[i].Start.Value);
            var first = part.Count == 0 ? 1 : part[0].Line;
            var last = part.Count == 0 ? 1 : part[^1].Line;
            var findings = pending;
            if (split)
            {
                // Un constat sans ligne (0) accompagne la première partie.
                findings = pending.Where(f => f.Line <= last).ToList();
                pending = pending.Where(f => f.Line > last).ToList();
            }

            var sb = new StringBuilder();
            sb.AppendLine(Strings.FormatIn(culture, "Ai.Prompt.File", Path.GetFileName(input.Source.Path.Replace('\\', '/'))));
            sb.AppendLine(Strings.FormatIn(culture, "Ai.Prompt.LanguageLine", input.Source.Language, input.LanguageVersion ?? "?"));
            sb.AppendLine(Strings.FormatIn(culture, "Ai.Prompt.Lines", lineCount));
            if (split)
            {
                sb.AppendLine(Strings.FormatIn(culture, "Ai.Prompt.Part", i + 1, count, first, last));
            }
            else if (tooLong)
            {
                sb.AppendLine(Strings.GetIn(culture, "Ai.Prompt.Truncated"));
            }

            sb.AppendLine();
            AppendFindings(sb, findings, options, culture);
            sb.AppendLine();
            sb.Append('<').Append(tag).AppendLine(">");
            foreach (var row in part)
            {
                sb.AppendLine(row.Text);
            }

            sb.Append("</").Append(tag).AppendLine(">");
            parts.Add(new ScriptPrompt(system, sb.ToString(), first, last));
        }

        return (parts, tooLong || cut);
    }

    /// <summary>Prompt qui réunit les descriptions des parties d'un script découpé en une seule.</summary>
    public static (string System, string User) BuildSynthesis(ScriptPromptInput input, IReadOnlyList<(int FirstLine, int LastLine, string Summary)> parts, PromptOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(parts);
        options ??= new PromptOptions();
        var tag = NewTag();
        var culture = options.Culture ?? Strings.EffectiveCulture;
        var system = Strings.FormatIn(culture, "Ai.Prompt.Synthesis", tag, Strings.GetIn(culture, "Ai.Prompt.Language"));
        var max = Math.Max(200, options.MaxScriptChars / Math.Max(1, parts.Count));
        var sb = new StringBuilder();
        sb.AppendLine(Strings.FormatIn(culture, "Ai.Prompt.File", Path.GetFileName(input.Source.Path.Replace('\\', '/'))));
        sb.Append('<').Append(tag).AppendLine(">");
        foreach (var (first, last, summary) in parts)
        {
            sb.AppendLine(Strings.FormatIn(culture, "Ai.PartSummary", first, last, summary.Length > max ? summary[..Cut(summary, 0, max)] : summary));
        }

        sb.Append("</").Append(tag).AppendLine(">");
        return (system, sb.ToString());
    }

    private static string NewTag() => "script_" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(6));

    private static void AppendFindings(StringBuilder sb, List<Finding> findings, PromptOptions options, CultureInfo culture)
    {
        if (findings.Count == 0)
        {
            sb.AppendLine(Strings.GetIn(culture, "Ai.Prompt.NoStaticFindings"));
            return;
        }

        sb.AppendLine(Strings.GetIn(culture, "Ai.Prompt.StaticFindings"));
        foreach (var f in findings.OrderByDescending(f => f.Severity).Take(options.MaxStaticFindings))
        {
            sb.Append("- ").Append(f.RuleId).Append(" (")
                .Append(Strings.FormatIn(culture, "Ai.Prompt.FindingLine", f.Line, f.Severity.ToString().ToLowerInvariant()))
                .Append(") : ").Append(options.RuleTitle?.Invoke(f.RuleId) ?? f.RuleId)
                .AppendLine();
        }
    }

    /// <summary>
    /// Préfixe chaque ligne de son numéro et neutralise toute occurrence de la balise dans le contenu. Une ligne très longue est
    /// répartie sur plusieurs rangées de même numéro (<paramref name="wrap"/>), ou coupée.
    /// </summary>
    internal static (List<(int Line, string Text)> Rows, int Lines, bool Cut) NumberLines(string content, string tag, bool wrap)
    {
        var lines = content.ReplaceLineEndings("\n").Split('\n');
        var count = lines.Length > 1 && lines[^1].Length == 0 ? lines.Length - 1 : lines.Length;
        var rows = new List<(int Line, string Text)>(count);
        var cut = false;
        for (var i = 0; i < count; i++)
        {
            var line = lines[i].Replace(tag, "script_xxxx", StringComparison.OrdinalIgnoreCase);
            var prefix = (i + 1).ToString(CultureInfo.InvariantCulture) + ": ";
            if (line.Length <= MaxLineChars)
            {
                rows.Add((i + 1, prefix + line));
                continue;
            }

            if (!wrap)
            {
                rows.Add((i + 1, string.Concat(prefix, line.AsSpan(0, Cut(line, 0, MaxLineChars)), " …")));
                cut = true;
                continue;
            }

            for (var start = 0; start < line.Length;)
            {
                var end = Cut(line, start, MaxLineChars);
                rows.Add((i + 1, string.Concat(prefix, line.AsSpan(start, end - start))));
                start = end;
            }
        }

        return (rows, count, cut);
    }

    /// <summary>Fin d'un morceau d'au plus <paramref name="length"/> caractères, sans couper une paire de substitution (emoji…).</summary>
    internal static int Cut(string text, int start, int length)
    {
        var end = Math.Min(text.Length, start + length);
        return end < text.Length && end - start > 1 && char.IsHighSurrogate(text[end - 1]) ? end - 1 : end;
    }

    /// <summary>Découpe en parties d'au plus <paramref name="maxChars"/> caractères, qui se chevauchent d'environ un dixième.</summary>
    private static List<Range> Split(List<(int Line, string Text)> rows, int maxChars)
    {
        var ranges = new List<Range>();
        var start = 0;
        while (start < rows.Count)
        {
            var end = start;
            var size = 0;
            while (end < rows.Count && (end == start || size + rows[end].Text.Length < maxChars))
            {
                size += rows[end].Text.Length + 1;
                end++;
            }

            ranges.Add(start..end);
            if (end == rows.Count)
            {
                break;
            }

            var next = end;
            var overlap = 0;
            while (next - 1 > start && overlap + rows[next - 1].Text.Length < maxChars / 10)
            {
                next--;
                overlap += rows[next].Text.Length + 1;
            }

            // Le chevauchement ne doit pas empêcher la partie suivante d'avancer.
            start = overlap + rows[end].Text.Length < maxChars ? next : end;
        }

        return ranges;
    }
}
