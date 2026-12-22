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
/// Moteur des discussions, partagé par toutes les fenêtres : le modèle n'est chargé qu'une fois et une seule réponse est calculée à
/// la fois. <see cref="ReleaseAsync"/> rend la mémoire (avant un scan avec IA, ou à la fermeture de la dernière discussion).
/// Le modèle ne fait que répondre : aucun outil, aucune commande, aucun accès aux fichiers.
/// </summary>
#pragma warning disable CA1001 // Vit autant que l'application ; ReleaseAsync libère le modèle, seule ressource coûteuse.
public sealed class ScriptChatEngine(Func<AiPreferences, CancellationToken, Task<AiPreparation>> prepare)
#pragma warning restore CA1001
{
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
    public async Task<ChatReply> AskAsync(ChatQuestion question, AiPreferences preferences, IProgress<string>? text = null, IProgress<double>? speed = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(question);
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

            var analyzer = _prepared.Options!.Analyzer;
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
