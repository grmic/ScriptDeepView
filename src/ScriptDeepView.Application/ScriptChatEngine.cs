using System.Diagnostics;
using ScriptDeepView.AI;
using ScriptDeepView.AI.Analysis;
using ScriptDeepView.Analyzers;
using ScriptDeepView.Core.Localization;

namespace ScriptDeepView.Application;

/// <summary>Question posée sur un script.</summary>
/// <param name="FocusLine">Ligne du constat discuté, si la discussion part d'un constat.</param>
public sealed record ChatQuestion(ChatScript Script, IReadOnlyList<ChatExchange> History, string Text, ChatTolerance Tolerance, int? FocusLine = null);

/// <summary>Réponse du modèle.</summary>
/// <param name="Text">Réponse, ou refus localisé si la question est hors sujet.</param>
/// <param name="Partial">Le modèle n'a lu que les passages du script utiles à la question.</param>
/// <param name="HistoryTrimmed">Le modèle n'a pas relu le début de la discussion, trop longue.</param>
/// <param name="Cut">La réponse a atteint la longueur maximale.</param>
public sealed record ChatReply(string Text, bool Refused, bool Partial, bool HistoryTrimmed, bool Cut, string Model, double? TokensPerSecond);

/// <summary>L'IA n'est pas disponible pour discuter (aucun fournisseur, aucun modèle).</summary>
public sealed class ChatUnavailableException(string message) : Exception(message)
{
    public ChatUnavailableException()
        : this(string.Empty)
    {
    }

    public ChatUnavailableException(string message, Exception innerException)
        : this(message + " " + innerException?.Message)
    {
    }
}

/// <summary>
/// Moteur des discussions et des corrections, partagé par toutes les fenêtres : le modèle n'est chargé qu'une fois et une seule réponse est calculée à
/// la fois. <see cref="ReleaseAsync"/> rend la mémoire (avant un scan avec IA, ou à la fermeture de la dernière discussion).
/// Le modèle ne fait que répondre : aucun outil, aucune commande, aucun accès aux fichiers.
/// </summary>
#pragma warning disable CA1001 // Vit autant que l'application ; ReleaseAsync libère le modèle, seule ressource coûteuse.
public sealed class ScriptChatEngine(Func<AiPreferences, CancellationToken, Task<AiPreparation>> prepare)
#pragma warning restore CA1001
{
    private const int MaxFixAttempts = 3;

    /// <summary>Au-delà, la correction n'est plus redemandée d'elle-même : sur un petit ordinateur, chaque essai peut prendre une minute.</summary>
    private static readonly TimeSpan MaxFixRetryTime = TimeSpan.FromSeconds(45);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private CancellationTokenSource _release = new();
    private AiPreferences? _preferences;
    private AiPreparation? _prepared;

    public ScriptChatEngine(Func<StaticAnalyzer> analyzer)
        : this((preferences, ct) => AiSetup.PrepareAsync(preferences, analyzer(), ct: ct))
    {
    }

    /// <exception cref="ChatUnavailableException">Aucune IA utilisable.</exception>
    /// <exception cref="LlmException">Le modèle n'a pas répondu.</exception>
    public Task<ChatReply> AskAsync(ChatQuestion question, AiPreferences preferences, IProgress<string>? text = null, IProgress<double>? speed = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(question);
        return RunAsync(preferences, (analyzer, token) => AnswerAsync(analyzer, question, text, speed, token), ct);
    }

    /// <summary>Demande une correction du passage d'un constat.</summary>
    /// <param name="retry">Nouvelle proposition : le modèle est laissé un peu plus libre, pour ne pas répéter la précédente.</param>
    /// <exception cref="ChatUnavailableException">Aucune IA utilisable.</exception>
    /// <exception cref="LlmException">Le modèle n'a pas répondu, ou pas par un code utilisable.</exception>
    /// <param name="review">Contrôle d'une proposition ; tant qu'il trouve un défaut, le modèle est relancé, dans la limite de trois essais.</param>
    public Task<FixProposal> FixAsync(FixSubject subject, AiPreferences preferences, bool retry = false, Func<FixProposal, FixProblem>? review = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(subject);
        return RunAsync(preferences, (analyzer, token) => ProposeAsync(analyzer, subject, retry, review, token), ct);
    }

    private static async Task<FixProposal> ProposeAsync(AiScriptAnalyzer analyzer, FixSubject subject, bool retry, Func<FixProposal, FixProblem>? review, CancellationToken ct)
    {
        var watch = Stopwatch.StartNew();
        FixProposal? best = null;
        var (bestProblem, problem) = (FixProblem.None, FixProblem.None);
        for (var attempt = 1; ; attempt++)
        {
            var proposal = await ProposeOnceAsync(analyzer, subject, retry || attempt > 1, problem, ct).ConfigureAwait(false);
            if (proposal is not null)
            {
                problem = review?.Invoke(proposal) ?? FixProblem.None;
                if (best is null || problem < bestProblem)
                {
                    (best, bestProblem) = (proposal, problem);
                }
            }

            // Réponse illisible, dernier essai, ou modèle lent : on s'en tient à la meilleure proposition obtenue.
            if (proposal is null || problem == FixProblem.None || attempt == MaxFixAttempts || watch.Elapsed > MaxFixRetryTime)
            {
                return best ?? throw new LlmException(Strings.Get("Ai.Fix.NoCode")) { IsScriptSpecific = true };
            }
        }
    }

    private static async Task<FixProposal?> ProposeOnceAsync(AiScriptAnalyzer analyzer, FixSubject subject, bool retry, FixProblem previous, CancellationToken ct)
    {
        var context = analyzer.ContextLength;
        var prompt = FixPromptBuilder.Build(subject, context);
        var user = previous == FixProblem.None ? prompt.User : prompt.User + "\n" + Strings.Get("Ai.Fix.Again." + previous);
        var completion = await analyzer.Provider.CompleteAsync(
            new LlmRequest(analyzer.Model, prompt.System, user, Temperature: retry ? 0.7 : 0.1, ContextBudget.ResponseTokens(context), JsonOutput: false, JsonSchema: null, context),
            ct).ConfigureAwait(false);
        return FixPromptBuilder.Parse(completion.Text, prompt.Tag) is { } answer
            ? new FixProposal(prompt.Block, FixPromptBuilder.KeepBlankEdges(prompt.Block.Text, answer.Code), answer.Explanation, analyzer.Model)
            : null;
    }

    private static async Task<ChatReply> AnswerAsync(AiScriptAnalyzer analyzer, ChatQuestion question, IProgress<string>? text, IProgress<double>? speed, CancellationToken ct)
    {
        var context = analyzer.ContextLength;
        var prompt = ChatPromptBuilder.Build(question.Script, question.History, question.Text, question.Tolerance, context, question.FocusLine);
        var maxTokens = ContextBudget.ResponseTokens(context);
        var completion = await analyzer.Provider.CompleteAsync(
            new LlmRequest(analyzer.Model, prompt.System, prompt.User, Temperature: 0.3, maxTokens, JsonOutput: false, JsonSchema: null, context)
            {
                Conversation = prompt.Conversation,
                PartialText = text,
                Speed = speed,
            },
            ct).ConfigureAwait(false);

        var answer = ChatPromptBuilder.CleanAnswer(completion.Text);
        if (answer.Length == 0)
        {
            throw new LlmException(Strings.Get("Ai.Chat.Empty"));
        }

        var refused = ChatPromptBuilder.IsOffTopic(answer);
        var duration = completion.GenerationDuration ?? completion.Duration;
        return new ChatReply(
            refused ? Strings.Get("Ai.Chat.Refused") : answer,
            refused,
            prompt.Partial,
            prompt.HistoryTrimmed,
            !refused && completion.CompletionTokens >= maxTokens,
            analyzer.Model,
            completion.CompletionTokens is { } n && duration > TimeSpan.Zero ? n / duration.TotalSeconds : null);
    }

    /// <summary>Attend son tour, charge le modèle si besoin, puis exécute la demande.</summary>
    private async Task<T> RunAsync<T>(AiPreferences preferences, Func<AiScriptAnalyzer, CancellationToken, Task<T>> request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, _release.Token);
        ct = linked.Token;
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_prepared is null || _preferences != preferences)
            {
                Unload();
                var prepared = await prepare(preferences, ct).ConfigureAwait(false);
                if (!prepared.Succeeded)
                {
                    throw new ChatUnavailableException(prepared.Hint is null ? prepared.Error! : $"{prepared.Error} {prepared.Hint}");
                }

                (_prepared, _preferences) = (prepared, preferences);
            }

            return await request(_prepared.Options!.Analyzer, ct).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Arrête la réponse en cours et décharge le modèle. Une question posée ensuite le recharge.</summary>
    public async Task ReleaseAsync()
    {
        var current = Interlocked.Exchange(ref _release, new CancellationTokenSource());
        await current.CancelAsync().ConfigureAwait(false);
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            Unload();
        }
        finally
        {
            _gate.Release();
        }
    }

    private void Unload()
    {
        (_prepared?.Options?.Analyzer.Provider as IDisposable)?.Dispose();
        _prepared = null;
        _preferences = null;
    }
}
