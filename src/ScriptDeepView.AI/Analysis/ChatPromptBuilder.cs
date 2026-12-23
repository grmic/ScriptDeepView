using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using ScriptDeepView.Core.Localization;
using ScriptDeepView.Core.Model;
using ScriptDeepView.Core.Vintage;

namespace ScriptDeepView.AI.Analysis;

/// <summary>Sujets acceptés dans une discussion sur un script.</summary>
public enum ChatTolerance
{
    /// <summary>Le script ouvert et sa sécurité seulement.</summary>
    Strict,

    /// <summary>Aussi le développement, les bonnes pratiques et les référentiels de sécurité en général.</summary>
    Balanced,

    /// <summary>Comme <see cref="Balanced"/>, mais en cas de doute le modèle répond : seul ce qui est manifestement hors sujet est refusé.</summary>
    Tolerant,
}

/// <summary>Constat transmis au modèle, avec l'avis de l'utilisateur.</summary>
public sealed record ChatFinding(string RuleId, string Title, Severity Severity, int Line, string? Status = null, string? Comment = null);

/// <summary>Script sur lequel porte la discussion.</summary>
/// <param name="FileName">Nom du fichier, sans son dossier.</param>
/// <param name="Content">Contenu, secrets déjà masqués ; <c>null</c> s'il ne peut pas être lu.</param>
/// <param name="Changed">Le fichier a changé depuis l'analyse : les lignes des constats peuvent être décalées.</param>
public sealed record ChatScript(
    string FileName, string Language, string? LanguageVersion, string? Content, bool Changed, string? Summary, IReadOnlyList<ChatFinding> Findings);

/// <summary>Question et réponse précédentes.</summary>
public sealed record ChatExchange(string Question, string Answer);

/// <summary>Messages prêts à envoyer.</summary>
/// <param name="Partial">Seuls des passages du script sont fournis.</param>
/// <param name="HistoryTrimmed">Le début de la discussion ne tient plus dans le contexte.</param>
public sealed record ChatPrompt(string System, IReadOnlyList<LlmMessage> Conversation, string User, bool Partial, bool HistoryTrimmed);

/// <summary>
/// Construit la demande d'une discussion : consignes selon la tolérance, constats, script (ou les passages utiles à la question
/// s'il est trop long), échanges précédents, question. Le total est borné par le contexte du modèle.
/// </summary>
public static partial class ChatPromptBuilder
{
    /// <summary>Réponse demandée au modèle pour une question hors sujet ; l'interface affiche un texte localisé à la place.</summary>
    public const string OffTopicMarker = "HORS_SUJET";

    public const int MaxQuestionChars = 4000;

    private const int MaxFindings = 20;
    private const int MaxCommentChars = 300;
    private const int PassageChars = 1200;

    public static ChatPrompt Build(ChatScript script, IReadOnlyList<ChatExchange> history, string question, ChatTolerance tolerance, int contextLength, int? focusLine = null, CultureInfo? culture = null)
    {
        ArgumentNullException.ThrowIfNull(script);
        ArgumentNullException.ThrowIfNull(history);
        ArgumentNullException.ThrowIfNull(question);
        culture ??= Strings.EffectiveCulture;
        question = Limit(question, MaxQuestionChars);
        var tag = "script_" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(6));
        var system = Strings.FormatIn(culture, "Ai.Chat.System", tag, Strings.GetIn(culture, "Ai.Prompt.Language"), OffTopicMarker)
            + "\n" + Strings.FormatIn(culture, "Ai.Chat.Tolerance." + tolerance, OffTopicMarker);

        // Même unité que les analyses : caractères disponibles une fois retirées les consignes et la réponse.
        var budget = ContextBudget.ScriptChars(contextLength) - question.Length;
        var numbers = script.Content is null || !Enum.TryParse<ScriptLanguage>(script.Language, out var language)
            ? null
            : BasicLineNumbers.Read(language, FixPromptBuilder.SplitLines(script.Content));
        var header = Header(script, numbers, tag, budget / 4, culture);
        budget -= header.Length;
        var (exchanges, trimmed) = Recent(history, budget / 3);
        budget -= exchanges.Sum(e => e.Question.Length + e.Answer.Length);

        var sb = new StringBuilder(header);
        var partial = false;
        if (script.Content is { } content)
        {
            var (rows, _, _) = ScriptPromptBuilder.NumberLines(content, tag, wrap: true, prefix: numbers is null);
            partial = rows.Sum(r => r.Text.Length + 1) > budget;
            if (partial)
            {
                sb.AppendLine(Strings.GetIn(culture, "Ai.Chat.Passages"));
            }

            sb.Append('<').Append(tag).AppendLine(">");
            if (partial)
            {
                AppendPassages(sb, rows, budget, question, history.Count == 0 ? null : history[^1].Question, script.Findings, focusLine, numbers);
            }
            else
            {
                foreach (var row in rows)
                {
                    sb.AppendLine(row.Text);
                }
            }

            sb.Append("</").Append(tag).AppendLine(">");
        }
        else
        {
            sb.AppendLine(Strings.GetIn(culture, "Ai.Chat.NoContent"));
        }

        var conversation = new List<LlmMessage>
        {
            new(LlmRole.User, sb.ToString()),
            new(LlmRole.Assistant, Strings.GetIn(culture, "Ai.Chat.Ready")),
        };
        foreach (var e in exchanges)
        {
            conversation.Add(new(LlmRole.User, e.Question));
            conversation.Add(new(LlmRole.Assistant, e.Answer));
        }

        return new ChatPrompt(system, conversation, question, partial, trimmed);
    }

    /// <summary>Vrai si le modèle a jugé la question hors sujet.</summary>
    public static bool IsOffTopic(string answer)
    {
        ArgumentNullException.ThrowIfNull(answer);
        return answer.TrimStart(' ', '\r', '\n', '\t', '*', '`', '"', '«', '[', '\u00A0').StartsWith(OffTopicMarker, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Réponse affichable : sans raisonnement du modèle ni caractères de contrôle.</summary>
    public static string CleanAnswer(string answer)
    {
        ArgumentNullException.ThrowIfNull(answer);
        var text = Thinking().Replace(answer, string.Empty);
        // Certains modèles de conversation ouvrent le raisonnement dans le prompt : seule la balise fermante est alors renvoyée.
        var end = text.LastIndexOf("</think>", StringComparison.OrdinalIgnoreCase);
        if (end >= 0)
        {
            text = text[(end + "</think>".Length)..];
        }

        return string.Concat(text.Where(c => c is '\n' or '\t' || (!char.IsControl(c) && c is not (>= '\u202A' and <= '\u202E') and not (>= '\u2066' and <= '\u2069')))).Trim();
    }

    private static string Header(ChatScript script, BasicLineNumbers? numbers, string tag, int maxChars, CultureInfo culture)
    {
        var sb = new StringBuilder();
        sb.AppendLine(Strings.FormatIn(culture, "Ai.Prompt.File", Limit(OneLine(script.FileName, tag), 200)));
        sb.AppendLine(Strings.FormatIn(culture, "Ai.Prompt.LanguageLine", script.Language, script.LanguageVersion ?? "?"));
        if (VintagePrograms.IsVintage(script.Language, script.LanguageVersion))
        {
            sb.AppendLine(Strings.GetIn(culture, "Ai.Prompt.Vintage"));
        }

        if (script.Changed)
        {
            sb.AppendLine(Strings.GetIn(culture, "Ai.Chat.Changed"));
        }

        if (!string.IsNullOrWhiteSpace(script.Summary))
        {
            sb.AppendLine(Strings.FormatIn(culture, "Ai.Chat.Summary", Limit(OneLine(script.Summary, tag), maxChars / 3)));
        }

        if (script.Findings.Count > 0)
        {
            sb.AppendLine(Strings.GetIn(culture, "Ai.Chat.Findings"));
            foreach (var f in script.Findings.OrderByDescending(f => f.Severity).Take(MaxFindings))
            {
                var line = $"- {f.RuleId} ({Strings.FormatIn(culture, "Ai.Prompt.FindingLine", numbers?.NumberAt(f.Line) ?? f.Line, f.Severity.ToString().ToLowerInvariant())}) : {Limit(OneLine(f.Title, tag), 200)}"
                    + (f.Status is null ? string.Empty : $" [{f.Status}]")
                    + (string.IsNullOrWhiteSpace(f.Comment) ? string.Empty : $" « {Limit(OneLine(f.Comment, tag), MaxCommentChars)} »");
                if (sb.Length + line.Length > maxChars)
                {
                    break;
                }

                sb.AppendLine(line);
            }
        }

        sb.AppendLine();
        return sb.ToString();
    }

    /// <summary>Derniers échanges qui tiennent dans la limite ; le tout dernier est raccourci plutôt qu'oublié.</summary>
    private static (List<ChatExchange> Exchanges, bool Trimmed) Recent(IReadOnlyList<ChatExchange> history, int maxChars)
    {
        var result = new List<ChatExchange>();
        for (var i = history.Count - 1; i >= 0; i--)
        {
            var e = history[i];
            if (e.Question.Length + e.Answer.Length > maxChars)
            {
                if (result.Count == 0)
                {
                    var q = Limit(e.Question, maxChars / 3);
                    result.Add(new ChatExchange(q, Limit(e.Answer, maxChars - q.Length)));
                }

                return (result, true);
            }

            result.Insert(0, e);
            maxChars -= e.Question.Length + e.Answer.Length;
        }

        return (result, false);
    }

    /// <summary>
    /// Passages les plus utiles : lignes citées dans la question ou du constat discuté, mots de la question (les plus rares comptent
    /// davantage), lignes des constats, puis le début du script.
    /// </summary>
    private static void AppendPassages(StringBuilder sb, List<(int Line, string Text)> rows, int budget, string question, string? previous, IReadOnlyList<ChatFinding> findings, int? focusLine, BasicLineNumbers? numbers)
    {
        var passages = new List<(int Start, int End, int Size)>();
        for (var start = 0; start < rows.Count;)
        {
            var end = start;
            var size = 0;
            while (end < rows.Count && (end == start || size + rows[end].Text.Length < PassageChars))
            {
                size += rows[end].Text.Length + 1;
                end++;
            }

            passages.Add((start, end, size));
            start = end;
        }

        var texts = passages.ConvertAll(p => string.Join('\n', rows.GetRange(p.Start, p.End - p.Start).Select(r => r.Text)));
        var scores = new double[passages.Count];
        void AddWords(string? text, double weight)
        {
            foreach (var word in Words(text ?? string.Empty))
            {
                var hits = Enumerable.Range(0, texts.Count).Where(i => texts[i].Contains(word, StringComparison.OrdinalIgnoreCase)).ToList();
                foreach (var i in hits)
                {
                    scores[i] += weight * Math.Log(1 + ((double)texts.Count / hits.Count));
                }
            }
        }

        void AddLines(int from, int to, double weight)
        {
            for (var i = 0; i < passages.Count; i++)
            {
                if (rows[passages[i].Start].Line <= to && rows[passages[i].End - 1].Line >= from)
                {
                    scores[i] += weight;
                }
            }
        }

        // Dans un listing BASIC, « ligne 120 » désigne d'abord le numéro BASIC.
        int CitedLine(string value)
        {
            var line = int.Parse(value, CultureInfo.InvariantCulture);
            return numbers?.LineOf(line) is > 0 and var found ? found : line;
        }

        AddWords(question, 1);
        AddWords(previous, 0.4);
        foreach (Match m in LineReference().Matches(question))
        {
            var from = CitedLine(m.Groups["from"].Value);
            AddLines(from, m.Groups["to"].Success ? CitedLine(m.Groups["to"].Value) : from, 1000);
        }

        if (focusLine is > 0)
        {
            AddLines(focusLine.Value, focusLine.Value, 500);
        }

        foreach (var f in findings.Where(f => f.Line > 0))
        {
            AddLines(f.Line, f.Line, 0.3);
        }

        scores[0] += 2;
        var chosen = new SortedSet<int>();
        foreach (var i in Enumerable.Range(0, passages.Count).OrderByDescending(i => scores[i]).ThenBy(i => i))
        {
            // Quelques caractères par passage pour la marque de coupure.
            if (passages[i].Size + 8 <= budget)
            {
                chosen.Add(i);
                budget -= passages[i].Size + 8;
            }
        }

        var next = 0;
        foreach (var i in chosen)
        {
            if (i != next)
            {
                sb.AppendLine("[…]");
            }

            sb.AppendLine(texts[i]);
            next = i + 1;
        }

        if (next < passages.Count)
        {
            sb.AppendLine("[…]");
        }
    }

    private static IEnumerable<string> Words(string text) =>
        Word().Matches(text).Select(m => m.Value.Trim('-', '.')).Where(w => w.Length >= 4).Distinct(StringComparer.OrdinalIgnoreCase).Take(60);

    private static string OneLine(string text, string tag) => text.ReplaceLineEndings(" ").Replace(tag, "script_xxxx", StringComparison.OrdinalIgnoreCase);

    private static string Limit(string text, int max) => text.Length <= max ? text : text[..ScriptPromptBuilder.Cut(text, 0, Math.Max(1, max - 2))] + " …";

    [GeneratedRegex(@"[\p{L}_$][\p{L}\p{N}_.\-]{2,60}", RegexOptions.None, 1000)]
    private static partial Regex Word();

    [GeneratedRegex(@"\b(?:lignes?|lines?)\s+(?<from>[0-9]{1,7})(?:\s*(?:-|à|to|et|and)\s*(?<to>[0-9]{1,7}))?", RegexOptions.IgnoreCase, 1000)]
    private static partial Regex LineReference();

    [GeneratedRegex(@"<think>[\s\S]*?(?:</think>|\z)", RegexOptions.IgnoreCase, 1000)]
    private static partial Regex Thinking();
}
