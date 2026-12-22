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
    public int MaxScriptChars { get; init; } = 24_000;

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

/// <summary>
/// Construit les prompts localisés. Le script est encadré par une balise contenant un identifiant aléatoire :
/// un script hostile ne peut pas « fermer » la zone de données pour injecter des consignes.
/// </summary>
public static class ScriptPromptBuilder
{
    /// <summary>Version des prompts et du schéma : un changement invalide les analyses IA en cache.</summary>
    public const string PromptVersion = "p1";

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

    public static (string System, string User, bool Truncated) Build(ScriptPromptInput input, PromptOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(input);
        options ??= new PromptOptions();
        var tag = "script_" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(6));

        var culture = options.Culture ?? Strings.EffectiveCulture;
        var system = Strings.FormatIn(culture, "Ai.Prompt.System", tag, Strings.GetIn(culture, "Ai.Prompt.Language"));

        var content = input.Source.Content;
        if (options.RedactSecrets)
        {
            content = SecretRedactor.Redact(options.ExtraMask is { } mask ? mask(content) : content);
        }

        var (numbered, truncated, lineCount) = NumberLines(content, options.MaxScriptChars, tag);

        var sb = new StringBuilder();
        sb.AppendLine(Strings.FormatIn(culture, "Ai.Prompt.File", Path.GetFileName(input.Source.Path.Replace('\\', '/'))));
        sb.AppendLine(Strings.FormatIn(culture, "Ai.Prompt.LanguageLine", input.Source.Language, input.LanguageVersion ?? "?"));
        sb.AppendLine(Strings.FormatIn(culture, "Ai.Prompt.Lines", lineCount));
        if (truncated)
        {
            sb.AppendLine(Strings.GetIn(culture, "Ai.Prompt.Truncated"));
        }

        sb.AppendLine();
        if (input.StaticFindings.Count == 0)
        {
            sb.AppendLine(Strings.GetIn(culture, "Ai.Prompt.NoStaticFindings"));
        }
        else
        {
            sb.AppendLine(Strings.GetIn(culture, "Ai.Prompt.StaticFindings"));
            foreach (var f in input.StaticFindings.OrderByDescending(f => f.Severity).Take(options.MaxStaticFindings))
            {
                sb.Append("- ").Append(f.RuleId).Append(" (")
                    .Append(Strings.FormatIn(culture, "Ai.Prompt.FindingLine", f.Line, f.Severity.ToString().ToLowerInvariant()))
                    .Append(") : ").Append(options.RuleTitle?.Invoke(f.RuleId) ?? f.RuleId)
                    .AppendLine();
            }
        }

        sb.AppendLine();
        sb.Append('<').Append(tag).AppendLine(">");
        sb.Append(numbered);
        sb.Append("</").Append(tag).AppendLine(">");
        return (system, sb.ToString(), truncated);
    }

    /// <summary>Préfixe chaque ligne de son numéro et neutralise toute occurrence de la balise dans le contenu.</summary>
    private static (string Text, bool Truncated, int Lines) NumberLines(string content, int maxChars, string tag)
    {
        var lines = content.ReplaceLineEndings("\n").Split('\n');
        var count = lines.Length > 1 && lines[^1].Length == 0 ? lines.Length - 1 : lines.Length;
        var sb = new StringBuilder(Math.Min(content.Length, maxChars) + count * 6);
        var truncated = false;
        for (var i = 0; i < count; i++)
        {
            var line = lines[i].Replace(tag, "script_xxxx", StringComparison.OrdinalIgnoreCase);
            if (line.Length > 2000)
            {
                line = string.Concat(line.AsSpan(0, 2000), " …");
            }

            if (sb.Length + line.Length > maxChars)
            {
                truncated = true;
                break;
            }

            sb.Append((i + 1).ToString(CultureInfo.InvariantCulture)).Append(": ").AppendLine(line);
        }

        return (sb.ToString(), truncated, count);
    }
}
