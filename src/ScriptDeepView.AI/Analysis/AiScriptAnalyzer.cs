using ScriptDeepView.Core.Localization;
using ScriptDeepView.Core.Vintage;

namespace ScriptDeepView.AI.Analysis;

/// <summary>Réglages d'une analyse IA.</summary>
public sealed record AiAnalyzerOptions
{
    public PromptOptions Prompt { get; init; } = new();

    /// <summary>Jetons générés au plus par script.</summary>
    public int MaxTokens { get; init; } = ContextBudget.ResponseTokens(ContextBudget.Default);

    /// <summary>Contexte demandé au fournisseur (doit contenir le prompt et la réponse).</summary>
    public int ContextLength { get; init; } = ContextBudget.Default;

    public double Temperature { get; init; } = 0.1;

    /// <summary>Réglages adaptés à un contexte : longueur de script envoyée et longueur de réponse.</summary>
    public static AiAnalyzerOptions ForContext(int contextLength, PromptOptions? prompt = null)
    {
        var context = ContextBudget.Clamp(contextLength);
        return new AiAnalyzerOptions
        {
            ContextLength = context,
            MaxTokens = ContextBudget.ResponseTokens(context),
            Prompt = (prompt ?? new PromptOptions()) with { MaxScriptChars = ContextBudget.ScriptChars(context) },
        };
    }
}

/// <summary>Résultat d'une analyse IA, avec les métriques de génération.</summary>
/// <param name="Truncated">Une partie du script n'a pas été lue par le modèle.</param>
public sealed record AiAnalysisOutcome(AiScriptAnalysis Analysis, LlmCompletion Completion, bool Truncated)
{
    /// <summary>Nombre de parties analysées ; <c>null</c> si le découpage des longs scripts est désactivé.</summary>
    public int? Parts { get; init; }
}

/// <summary>
/// Analyse un script avec un modèle : prompt localisé, sortie structurée, réponse validée (un nouvel essai si elle est invalide).
/// Un script plus long que le contexte est analysé par parties si l'option est active, puis les avis sont réunis en un seul.
/// </summary>
public sealed class AiScriptAnalyzer(ILlmProvider provider, string model, AiAnalyzerOptions? options = null)
{
    private const int MaxMergedFindings = 60;

    private readonly AiAnalyzerOptions _options = options ?? new AiAnalyzerOptions();

    public ILlmProvider Provider { get; } = provider;

    public string Model { get; } = model;

    public int ContextLength => _options.ContextLength;

    public bool SplitsLongScripts => _options.Prompt.SplitLongScripts;

    public async Task<AiAnalysisOutcome> AnalyzeAsync(ScriptPromptInput input, IProgress<double>? speed = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var (prompts, truncated) = ScriptPromptBuilder.BuildParts(input, _options.Prompt);
        var ruleIds = input.StaticFindings.Select(f => f.RuleId).ToHashSet(StringComparer.Ordinal);
        var numbers = BasicLineNumbers.Read(input.Source.Language, input.Source.Lines);
        var lines = numbers is null ? input.Source.Lines.Count : int.MaxValue;
        if (prompts.Count == 1)
        {
            var (single, completion) = await AskAsync(prompts[0].System, prompts[0].User, ScriptPromptBuilder.JsonSchema, lines, ruleIds, speed, ct, numbers).ConfigureAwait(false);
            return new AiAnalysisOutcome(single, completion, truncated) { Parts = SplitsLongScripts ? 1 : null };
        }

        var parts = new List<(ScriptPrompt Prompt, AiScriptAnalysis Analysis)>();
        var completions = new List<LlmCompletion>();
        LlmException? last = null;
        foreach (var prompt in prompts)
        {
            try
            {
                var (analysis, completion) = await AskAsync(prompt.System, prompt.User, ScriptPromptBuilder.JsonSchema, lines, ruleIds, speed, ct, numbers).ConfigureAwait(false);
                parts.Add((prompt, analysis));
                completions.Add(completion);
            }
            catch (LlmException ex) when (ex.IsScriptSpecific)
            {
                // Partie illisible : les autres restent utiles, et le script est signalé comme lu en partie.
                last = ex;
                truncated = true;
            }
        }

        if (parts.Count == 0)
        {
            throw last!;
        }

        var summary = await SummarizeAsync(input, parts, completions, speed, ct).ConfigureAwait(false);
        return new AiAnalysisOutcome(Merge(summary, parts), Sum(completions), truncated) { Parts = parts.Count };
    }

    /// <summary>Description unique d'un script découpé ; à défaut de réponse exploitable, les descriptions des parties mises bout à bout.</summary>
    private async Task<string> SummarizeAsync(
        ScriptPromptInput input, List<(ScriptPrompt Prompt, AiScriptAnalysis Analysis)> parts, List<LlmCompletion> completions, IProgress<double>? speed, CancellationToken ct)
    {
        if (parts.Count == 1)
        {
            return parts[0].Analysis.Summary;
        }

        var (system, user) = ScriptPromptBuilder.BuildSynthesis(input, [.. parts.Select(p => (p.Prompt.FirstLine, p.Prompt.LastLine, p.Analysis.Summary))], _options.Prompt);
        try
        {
            var (analysis, completion) = await AskAsync(system, user, ScriptPromptBuilder.SummarySchema, 0, new HashSet<string>(), speed, ct).ConfigureAwait(false);
            completions.Add(completion);
            return analysis.Summary;
        }
        catch (LlmException)
        {
            var culture = _options.Prompt.Culture ?? Strings.EffectiveCulture;
            var text = string.Join('\n', parts.Select(p => Strings.FormatIn(culture, "Ai.PartSummary", p.Prompt.FirstLine, p.Prompt.LastLine, p.Analysis.Summary)));
            return text.Length <= AiResponseParser.MaxSummaryChars ? text : text[..(AiResponseParser.MaxSummaryChars - 2)] + " …";
        }
    }

    /// <summary>Réunit les avis : risque le plus élevé, constats et avis de toutes les parties, sans doublon dans les lignes communes à deux parties.</summary>
    private static AiScriptAnalysis Merge(string summary, List<(ScriptPrompt Prompt, AiScriptAnalysis Analysis)> parts)
    {
        var findings = new List<AiFinding>();
        var reviews = new List<AiReview>();
        var read = 0;
        foreach (var (prompt, analysis) in parts)
        {
            var known = findings.Where(f => f.Line >= prompt.FirstLine && f.Line <= read).Select(f => (f.Category, f.Line)).ToHashSet();
            findings.AddRange(analysis.Findings.Where(f => !known.Contains((f.Category, f.Line))));
            reviews.AddRange(analysis.Reviews.Where(r => !reviews.Any(x => x.RuleId == r.RuleId && x.Line == r.Line)));
            read = prompt.LastLine;
        }

        return new AiScriptAnalysis(
            summary,
            parts.Max(p => p.Analysis.Risk),
            [.. findings.OrderByDescending(f => f.Severity).Take(MaxMergedFindings).OrderBy(f => f.Line)],
            reviews);
    }

    private static LlmCompletion Sum(List<LlmCompletion> all) =>
        new(
            string.Empty,
            all.Any(c => c.PromptTokens is null) ? null : all.Sum(c => c.PromptTokens),
            all.Any(c => c.CompletionTokens is null) ? null : all.Sum(c => c.CompletionTokens),
            TimeSpan.FromTicks(all.Sum(c => c.Duration.Ticks)))
        {
            GenerationDuration = all.Any(c => c.GenerationDuration is null) ? null : TimeSpan.FromTicks(all.Sum(c => c.GenerationDuration!.Value.Ticks)),
        };

    private async Task<(AiScriptAnalysis Analysis, LlmCompletion Completion)> AskAsync(
        string system, string user, string schema, int lineCount, HashSet<string> ruleIds, IProgress<double>? speed, CancellationToken ct, BasicLineNumbers? numbers = null)
    {
        var request = new LlmRequest(Model, system, user, _options.Temperature, _options.MaxTokens, JsonOutput: true, schema, _options.ContextLength) { Speed = speed };
        LlmException? last = null;
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var completion = await Provider.CompleteAsync(attempt == 0 ? request : request with { Temperature = 0 }, ct).ConfigureAwait(false);
            try
            {
                var analysis = AiResponseParser.Parse(completion.Text, lineCount, ruleIds);
                return (numbers is null ? analysis : ToFileLines(analysis, numbers), completion);
            }
            catch (LlmException ex)
            {
                last = ex;
            }
        }

        throw last!;
    }

    /// <summary>Le modèle cite les numéros BASIC ; le reste de l'application compte les lignes du fichier.</summary>
    private static AiScriptAnalysis ToFileLines(AiScriptAnalysis analysis, BasicLineNumbers numbers) => analysis with
    {
        Findings = [.. analysis.Findings.Select(f => f with { Line = numbers.LineOf(f.Line) })],
        Reviews = [.. analysis.Reviews.Select(r => r with { Line = numbers.LineOf(r.Line) })],
    };
}
