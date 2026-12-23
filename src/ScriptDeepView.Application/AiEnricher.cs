using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using ScriptDeepView.AI;
using ScriptDeepView.AI.Analysis;
using ScriptDeepView.Core.Detection;
using ScriptDeepView.Core.Localization;
using ScriptDeepView.Core.Model;
using ScriptDeepView.Core.Signatures;
using ScriptDeepView.Storage;
using ScriptDeepView.Storage.Entities;

namespace ScriptDeepView.Application;

/// <summary>Réglages de l'analyse IA pendant (ou après) un scan.</summary>
/// <param name="Analyzer">Analyseur configuré (fournisseur + modèle).</param>
public sealed record AiScanOptions(AiScriptAnalyzer Analyzer)
{
    /// <summary>Matériel utilisé, noté avec les mesures de vitesse ; <c>null</c> si inconnu.</summary>
    public string? Device { get; init; }

    /// <summary>Nombre maximal de nouveaux scripts envoyés au modèle ; <c>null</c> = tous.</summary>
    public int? MaxFiles { get; init; }

    /// <summary>N'analyse que les scripts ayant au moins un constat statique.</summary>
    public bool OnlyWithFindings { get; init; }

    /// <summary>Réanalyse même si une analyse existe déjà pour ce contenu.</summary>
    public bool Force { get; init; }

    /// <summary>Nombre d'échecs consécutifs au-delà duquel l'IA est désactivée pour le reste du scan (service arrêté…).</summary>
    public int MaxConsecutiveFailures { get; init; } = 3;

    /// <summary>
    /// Nombre de réponses illisibles consécutives au-delà duquel l'IA est désactivée : le modèle est alors inadapté.
    /// Bien plus haut que <see cref="MaxConsecutiveFailures"/>, car une réponse illisible ne dit rien des scripts suivants.
    /// </summary>
    public int MaxConsecutiveUnreadable { get; init; } = 25;
}

/// <summary>Script candidat à l'analyse IA.</summary>
public sealed record AiCandidate(ScriptSource Source, string Sha256, string? LanguageVersion, IReadOnlyList<Finding> Findings);

/// <summary>
/// Envoie les scripts au modèle, un à la fois (un modèle local sature déjà la machine), en réutilisant les analyses
/// existantes pour un même contenu. Les échecs sont signalés sans interrompre le scan.
/// </summary>
public sealed class AiEnricher
{
    internal static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly AiScanOptions _options;
    private readonly string _culture;
    private int _newAnalyses;
    private int _consecutiveFailures;
    private int _consecutiveUnreadable;
    private ReviewExamples? _reviews;
    private readonly HashSet<string> _done = new(StringComparer.Ordinal);

    public AiEnricher(AiScanOptions options)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _culture = (Strings.Culture ?? CultureInfo.CurrentUICulture).TwoLetterISOLanguageName;
    }

    public string ProviderId => _options.Analyzer.Provider.Id;

    public string Model => _options.Analyzer.Model;

    /// <summary>Contenus distincts décrits (nouvelles analyses et analyses reprises).</summary>
    public int Analyzed => _done.Count;

    public int NewAnalyses => _newAnalyses;

    public bool Disabled { get; private set; }

    private int _measured;
    private long _promptTokens;
    private long _completionTokens;
    private TimeSpan _generation;
    private TimeSpan _total;

    /// <summary>Vitesse moyenne des analyses de ce scan, en jetons par seconde ; <c>null</c> sans mesure.</summary>
    public double? AverageTokensPerSecond => _generation > TimeSpan.Zero ? _completionTokens / _generation.TotalSeconds : null;

    private void Measure(LlmCompletion completion)
    {
        // LM Studio ne donne que la durée totale : la vitesse inclut alors la lecture du prompt.
        var generation = completion.GenerationDuration ?? completion.Duration;
        if (completion.CompletionTokens is not > 0 || generation <= TimeSpan.Zero)
        {
            return;
        }

        _measured++;
        _promptTokens += completion.PromptTokens ?? 0;
        _completionTokens += completion.CompletionTokens.Value;
        _generation += generation;
        _total += completion.Duration;
    }

    /// <summary>Enregistre la vitesse mesurée ; sans effet si aucun script n'a été envoyé au modèle.</summary>
    public async Task SaveBenchmarkAsync(long scanId, ScanStore store, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (AverageTokensPerSecond is not { } speed)
        {
            return;
        }

        await store.AddBenchmarkAsync(
            new AiBenchmarkEntity
            {
                CreatedAtUtc = DateTime.UtcNow,
                ScanId = scanId,
                Provider = ProviderId,
                Model = Model,
                Device = _options.Device,
                ToolVersion = ScanService.ToolVersion,
                Scripts = _measured,
                PromptTokens = _promptTokens,
                CompletionTokens = _completionTokens,
                GenerationMs = (long)_generation.TotalMilliseconds,
                TotalMs = (long)_total.TotalMilliseconds,
                TokensPerSecond = speed,
            },
            ct).ConfigureAwait(false);
    }

    public async Task ProcessAsync(IEnumerable<AiCandidate> candidates, ScanStore store, Action<ScanIssue> report, Action<string, double?>? onAnalyzing, CancellationToken ct)
    {
        if (Disabled)
        {
            return;
        }

        var list = candidates
            .Where(c => !_done.Contains(c.Sha256) && (!_options.OnlyWithFindings || c.Findings.Count > 0))
            .DistinctBy(c => c.Sha256)
            .ToList();
        if (list.Count == 0)
        {
            return;
        }

        var known = _options.Force
            ? []
            : await store.FindAiAnalysesAsync(list.Select(c => c.Sha256).ToArray(), ProviderId, Model, _culture, ScriptPromptBuilder.PromptVersion, ct).ConfigureAwait(false);

        _reviews ??= await ReviewExamples.LoadAsync(store, ct).ConfigureAwait(false);
        foreach (var c in list)
        {
            ct.ThrowIfCancellationRequested();
            var reviews = _reviews.Select(c.Source.Path, c.Sha256, c.Source.Language, c.Findings);
            if (known.TryGetValue(c.Sha256, out var existing) && !CanReadMore(existing) && !reviews.IsStale(existing.ExamplesKey))
            {
                _done.Add(c.Sha256);
                continue;
            }

            if (_options.MaxFiles is { } max && _newAnalyses >= max)
            {
                continue;
            }

            var path = c.Source.Path;
            onAnalyzing?.Invoke(path, AverageTokensPerSecond);
            var speed = onAnalyzing is null ? null : new SpeedProgress(v => onAnalyzing(path, v));
            var sw = Stopwatch.StartNew();
            try
            {
                // L'état d'une signature se calcule : le modèle ne peut ni le confirmer, ni le contester.
                var input = new ScriptPromptInput(c.Source, c.LanguageVersion, [.. c.Findings.Where(f => f.RuleId != ScriptSignature.RuleId)]) { Examples = reviews.Examples };
                var outcome = await _options.Analyzer.AnalyzeAsync(input, speed, ct).ConfigureAwait(false);
                await store.SaveAiAnalysisAsync(ToEntity(c.Sha256, outcome with { Analysis = WithoutRepeats(outcome.Analysis, c.Findings, reviews) }, reviews, sw.Elapsed), ct).ConfigureAwait(false);
                _done.Add(c.Sha256);
                Measure(outcome.Completion);
                _newAnalyses++;
                _consecutiveFailures = 0;
                _consecutiveUnreadable = 0;
            }
            catch (LlmException ex)
            {
                OnFailure(c.Source.Path, ex, report);
                if (Disabled)
                {
                    return;
                }
            }
        }
    }

    /// <summary>
    /// Le modèle suit un avis de l'utilisateur, puis répète parfois le même problème comme remarque : elle est retirée. Seulement sur la
    /// même ligne et dans la même famille ; le constat de la règle reste affiché et compté, donc rien n'est caché à l'utilisateur.
    /// </summary>
    internal static AiScriptAnalysis WithoutRepeats(AiScriptAnalysis analysis, IReadOnlyList<Finding> findings, ReviewSelection reviews)
    {
        var learned = reviews.Examples.Where(e => e is { IsFalsePositive: true, IsRemark: false }).Select(e => e.RuleId).ToHashSet(StringComparer.Ordinal);
        var settled = findings
            .Where(f => f.Line > 0 && learned.Contains(f.RuleId) && analysis.Reviews.Any(r => r.RuleId == f.RuleId && r.Line == f.Line && r.Verdict == AiVerdict.FalsePositive))
            .Select(f => (f.Line, f.Category))
            .ToHashSet();
        return settled.Count == 0 ? analysis : analysis with { Findings = [.. analysis.Findings.Where(f => !settled.Contains((f.Line, f.Category)))] };
    }

    /// <summary>Vrai si l'analyse enregistrée n'a lu qu'une partie du script et que les réglages actuels en liraient davantage.</summary>
    private bool CanReadMore(AiAnalysisEntity a) =>
        a.Truncated
        && (_options.Analyzer.ContextLength > (a.ContextLength ?? ContextBudget.Default)
            || (_options.Analyzer.SplitsLongScripts && a.Parts is null));

    /// <summary>Demande à l'IA le langage d'un fichier non reconnu, avec les corrections les plus proches comme exemples.</summary>
    public async Task<LanguageDetection?> IdentifyLanguageAsync(ScriptSource source, LearnedLanguages learned, Action<ScanIssue> report, CancellationToken ct)
    {
        if (Disabled)
        {
            return null;
        }

        var examples = learned.Nearest(source.Content, 3).Select(x => (x!.Value.Example.Language, x.Value.Example.Sample));
        try
        {
            var result = await new AiLanguageIdentifier(_options.Analyzer.Provider, Model).IdentifyAsync(source.Content, examples, ct).ConfigureAwait(false);
            _consecutiveFailures = 0;
            _consecutiveUnreadable = 0;
            return result;
        }
        catch (LlmException ex)
        {
            OnFailure(source.Path, ex, report);
            return null;
        }
    }

    private void OnFailure(string path, LlmException ex, Action<ScanIssue> report)
    {
        report(new ScanIssue(path, "AiFailed", ex.Message));
        if (ex.IsScriptSpecific)
        {
            // Le fournisseur a répondu : il n'est pas en panne.
            _consecutiveFailures = 0;
            _consecutiveUnreadable++;
        }
        else
        {
            _consecutiveFailures++;
        }

        if (_consecutiveFailures >= _options.MaxConsecutiveFailures || _consecutiveUnreadable >= _options.MaxConsecutiveUnreadable)
        {
            Disabled = true;
            report(new ScanIssue(string.Empty, "AiDisabled", ex.Message));
        }
    }

    /// <summary>Transmission directe : <see cref="Progress{T}"/> changerait de thread et pourrait inverser l'ordre.</summary>
    private sealed class SpeedProgress(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }

    private AiAnalysisEntity ToEntity(string sha, AiAnalysisOutcome outcome, ReviewSelection reviews, TimeSpan elapsed) => new()
    {
        Sha256 = sha,
        Provider = ProviderId,
        Model = Model,
        Culture = _culture,
        PromptVersion = ScriptPromptBuilder.PromptVersion,
        CreatedAtUtc = DateTime.UtcNow,
        Summary = outcome.Analysis.Summary,
        Risk = outcome.Analysis.Risk,
        FindingsJson = JsonSerializer.Serialize(new AiStoredDetails(outcome.Analysis.Findings, outcome.Analysis.Reviews), JsonOptions),
        Truncated = outcome.Truncated,
        ContextLength = _options.Analyzer.ContextLength,
        Parts = outcome.Parts,
        ExampleCount = reviews.Examples.Count == 0 ? null : reviews.Examples.Count,
        ExamplesKey = reviews.Key,
        PromptTokens = outcome.Completion.PromptTokens,
        CompletionTokens = outcome.Completion.CompletionTokens,
        DurationMs = (int)Math.Min(int.MaxValue, elapsed.TotalMilliseconds),
    };

    /// <summary>Relit les détails stockés ; un contenu illisible donne des listes vides.</summary>
    public static AiStoredDetails ReadDetails(string? json)
    {
        if (string.IsNullOrEmpty(json))
        {
            return new AiStoredDetails([], []);
        }

        try
        {
            return JsonSerializer.Deserialize<AiStoredDetails>(json, JsonOptions) ?? new AiStoredDetails([], []);
        }
        catch (JsonException)
        {
            return new AiStoredDetails([], []);
        }
    }
}
