using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using ScriptDeepView.Core.Localization;
using ScriptDeepView.Core.Vintage;

namespace ScriptDeepView.AI.Analysis;

/// <summary>Constat à corriger.</summary>
/// <param name="FileName">Nom du fichier, sans son dossier.</param>
/// <param name="Content">Contenu du script, secrets déjà masqués.</param>
/// <param name="Line">Ligne du constat (base 1) ; 0 s'il porte sur tout le fichier.</param>
/// <param name="Advice">Correction conseillée par la règle, ou explication de l'IA.</param>
/// <param name="Example">Modèle de code à suivre, quand les réponses libres sont souvent fausses.</param>
public sealed record FixSubject(string FileName, string Language, string? LanguageVersion, string Content, int Line, string Title, string? Advice, string? Example = null);

/// <summary>Passage du script à remplacer.</summary>
public sealed record FixBlock(int StartLine, int EndLine, string Text);

/// <summary>Demande prête à envoyer.</summary>
public sealed record FixPrompt(string System, string User, FixBlock Block, string Tag);

/// <summary>Correction lue dans la réponse du modèle.</summary>
public sealed record FixAnswer(string Code, string Explanation);

/// <summary>
/// Demande au modèle de réécrire le passage d'un constat. Le passage est choisi ici, pas par le modèle : on sait donc exactement
/// quelles lignes la réponse remplace, et on peut les comparer.
/// </summary>
public static class FixPromptBuilder
{
    private const int LinesBefore = 8;
    private const int LinesAfter = 12;

    /// <summary>Caractères du passage par jeton de réponse : la version corrigée peut être plus longue que l'original.</summary>
    private const double BlockCharsPerToken = 1.2;

    /// <exception cref="LlmException">La ligne à corriger est trop longue pour le modèle.</exception>
    public static FixPrompt Build(FixSubject subject, int contextLength, CultureInfo? culture = null)
    {
        ArgumentNullException.ThrowIfNull(subject);
        culture ??= Strings.EffectiveCulture;
        var lines = SplitLines(subject.Content);
        if (lines.Length > 1 && lines[^1].Length == 0)
        {
            // Retour à la ligne final : pas une ligne à corriger.
            lines = lines[..^1];
        }

        var block = SelectBlock(lines, subject.Line, (int)(ContextBudget.ResponseTokens(contextLength) * BlockCharsPerToken))
            ?? throw new LlmException(Strings.GetIn(culture, "Ai.Fix.TooLong")) { IsScriptSpecific = true };

        var tag = "script_" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(6));
        var system = Strings.FormatIn(culture, "Ai.Fix.System", tag, Strings.GetIn(culture, "Ai.Prompt.Language"));
        var sb = new StringBuilder();
        sb.AppendLine(Strings.FormatIn(culture, "Ai.Prompt.File", OneLine(subject.FileName, 200)));
        sb.AppendLine(Strings.FormatIn(culture, "Ai.Prompt.LanguageLine", subject.Language, subject.LanguageVersion ?? "?"));
        if (VintagePrograms.IsVintage(subject.Language, subject.LanguageVersion))
        {
            sb.AppendLine(Strings.GetIn(culture, "Ai.Prompt.Vintage"));
        }

        sb.AppendLine(Strings.FormatIn(culture, "Ai.Fix.Finding", OneLine(subject.Title, 300)));
        if (subject.Line > 0)
        {
            sb.AppendLine(Strings.FormatIn(culture, "Ai.Fix.Line", OneLine(lines[Math.Min(subject.Line, lines.Length) - 1], 300)));
        }

        if (!string.IsNullOrWhiteSpace(subject.Advice))
        {
            sb.AppendLine(Strings.FormatIn(culture, "Ai.Fix.Advice", OneLine(subject.Advice, 600)));
        }

        if (!string.IsNullOrWhiteSpace(subject.Example))
        {
            sb.AppendLine(Strings.GetIn(culture, "Ai.Fix.Example")).AppendLine(subject.Example);
        }

        // Le reste du script, autour du passage, pour connaître les variables et les fonctions utilisées.
        var budget = ContextBudget.ScriptChars(contextLength) - sb.Length - (2 * block.Text.Length);
        var (before, after) = Surroundings(lines, block, budget);
        if (before.Length + after.Length > 0)
        {
            sb.AppendLine().AppendLine(Strings.GetIn(culture, "Ai.Fix.Context"));
            sb.Append('<').Append(tag).AppendLine("_contexte>");
            sb.Append(before).AppendLine(Strings.GetIn(culture, "Ai.Fix.Here")).Append(after);
            sb.Append("</").Append(tag).AppendLine("_contexte>");
        }

        sb.AppendLine().AppendLine(Strings.GetIn(culture, "Ai.Fix.Block"));
        sb.Append('<').Append(tag).AppendLine(">");
        sb.AppendLine(block.Text);
        sb.Append("</").Append(tag).AppendLine(">");
        return new FixPrompt(system, sb.ToString(), block, tag);
    }

    /// <summary>Lignes autour du constat, dans la limite de taille ; <c>null</c> si la ligne du constat est trop longue à elle seule.</summary>
    internal static FixBlock? SelectBlock(string[] lines, int line, int maxChars)
    {
        var target = Math.Clamp(line, 1, lines.Length) - 1;
        var size = lines[target].Length;
        if (size > maxChars)
        {
            return null;
        }

        var (from, to) = (target, target);
        for (var grown = true; grown;)
        {
            grown = false;
            if (from > 0 && target - from < LinesBefore && size + lines[from - 1].Length + 1 <= maxChars)
            {
                size += lines[--from].Length + 1;
                grown = true;
            }

            if (to < lines.Length - 1 && to - target < LinesAfter && size + lines[to + 1].Length + 1 <= maxChars)
            {
                size += lines[++to].Length + 1;
                grown = true;
            }
        }

        return new FixBlock(from + 1, to + 1, string.Join('\n', lines[from..(to + 1)]));
    }

    private static (string Before, string After) Surroundings(string[] lines, FixBlock block, int budget)
    {
        var (from, to) = (block.StartLine - 1, block.EndLine - 1);
        for (var grown = true; grown;)
        {
            grown = false;
            if (from > 0 && lines[from - 1].Length + 1 <= budget)
            {
                budget -= lines[--from].Length + 1;
                grown = true;
            }

            if (to < lines.Length - 1 && lines[to + 1].Length + 1 <= budget)
            {
                budget -= lines[++to].Length + 1;
                grown = true;
            }
        }

        return (Join(lines[from..(block.StartLine - 1)]), Join(lines[block.EndLine..(to + 1)]));

        static string Join(string[] part) => string.Concat(part.Select(l => l + "\n"));
    }

    /// <summary>
    /// Code entre les premières lignes ``` et explication qui suit ; <c>null</c> si la réponse n'a pas de bloc de code complet, ou s'il est vide.
    /// </summary>
    public static FixAnswer? Parse(string answer, string tag)
    {
        ArgumentNullException.ThrowIfNull(answer);
        var lines = SplitLines(ChatPromptBuilder.CleanAnswer(answer));
        var open = Array.FindIndex(lines, l => l.TrimStart().StartsWith("```", StringComparison.Ordinal));
        var close = open < 0 ? -1 : Array.FindIndex(lines, open + 1, l => l.Trim() == "```");
        if (close < 0)
        {
            return null;
        }

        // Certains modèles recopient les balises qui entouraient le passage.
        var code = lines[(open + 1)..close].Where(l => !l.Contains(tag, StringComparison.OrdinalIgnoreCase));
        var explanation = string.Join('\n', lines[(close + 1)..].Where(l => !l.TrimStart().StartsWith("```", StringComparison.Ordinal))).Trim();
        if (explanation.Length == 0)
        {
            explanation = string.Join('\n', lines[..open]).Trim();
        }

        var text = string.Join('\n', code);
        return string.IsNullOrWhiteSpace(text) ? null : new FixAnswer(text, explanation);
    }

    /// <summary>Remet les lignes vides du début et de la fin du passage, que les modèles suppriment ou ajoutent souvent.</summary>
    public static string KeepBlankEdges(string block, string code)
    {
        var (original, lines) = (SplitLines(block), SplitLines(code));
        var (first, last) = (Array.FindIndex(original, HasText), Array.FindLastIndex(original, HasText));
        var (from, to) = (Array.FindIndex(lines, HasText), Array.FindLastIndex(lines, HasText));
        return first < 0 || from < 0 ? code : string.Join('\n', [.. original[..first], .. lines[from..(to + 1)], .. original[(last + 1)..]]);

        static bool HasText(string line) => !string.IsNullOrWhiteSpace(line);
    }

    public static string[] SplitLines(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.ReplaceLineEndings("\n").Split('\n');
    }

    private static string OneLine(string text, int max)
    {
        text = text.ReplaceLineEndings(" ").Trim();
        return text.Length <= max ? text : text[..ScriptPromptBuilder.Cut(text, 0, max - 2)] + " …";
    }
}
