namespace ScriptDeepView.AI.Analysis;

/// <summary>Réglages d'une analyse IA.</summary>
public sealed record AiAnalyzerOptions
{
    public PromptOptions Prompt { get; init; } = new();

    /// <summary>Jetons générés au plus par script.</summary>
    public int MaxTokens { get; init; } = 4096;

    /// <summary>Contexte demandé au fournisseur (doit contenir le prompt et la réponse).</summary>
    public int ContextLength { get; init; } = 16384;

    public double Temperature { get; init; } = 0.1;
}

/// <summary>Résultat d'une analyse IA, avec les métriques de génération.</summary>
public sealed record AiAnalysisOutcome(AiScriptAnalysis Analysis, LlmCompletion Completion, bool Truncated);

/// <summary>Analyse un script avec un modèle : prompt localisé, sortie structurée, réponse validée (un nouvel essai si elle est invalide).</summary>
public sealed class AiScriptAnalyzer(ILlmProvider provider, string model, AiAnalyzerOptions? options = null)
{
    private readonly AiAnalyzerOptions _options = options ?? new AiAnalyzerOptions();

    public ILlmProvider Provider { get; } = provider;

    public string Model { get; } = model;

    public async Task<AiAnalysisOutcome> AnalyzeAsync(ScriptPromptInput input, IProgress<double>? speed = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var (system, user, truncated) = ScriptPromptBuilder.Build(input, _options.Prompt);
        var ruleIds = input.StaticFindings.Select(f => f.RuleId).ToHashSet(StringComparer.Ordinal);
        var request = new LlmRequest(Model, system, user, _options.Temperature, _options.MaxTokens, JsonOutput: true, ScriptPromptBuilder.JsonSchema, _options.ContextLength) { Speed = speed };

        LlmException? last = null;
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var completion = await Provider.CompleteAsync(attempt == 0 ? request : request with { Temperature = 0 }, ct).ConfigureAwait(false);
            try
            {
                var analysis = AiResponseParser.Parse(completion.Text, input.Source.Lines.Count, ruleIds);
                return new AiAnalysisOutcome(analysis, completion, truncated);
            }
            catch (LlmException ex)
            {
                last = ex;
            }
        }

        throw last!;
    }
}
