namespace ScriptDeepView.AI;

/// <summary>
/// Fournisseur de modèle de langage local : Ollama, LM Studio (API compatible OpenAI) ou moteur embarqué (LLamaSharp + GGUF).
/// </summary>
public interface ILlmProvider
{
    /// <summary>Identifiant stable stocké en base (ex. <c>ollama</c>, <c>lmstudio</c>, <c>embedded</c>).</summary>
    string Id { get; }

    /// <summary>Nom affiché.</summary>
    string DisplayName { get; }

    /// <summary>Vrai si le fournisseur est sur la machine locale (adresse de bouclage ou moteur embarqué).</summary>
    bool IsLocal { get; }

    /// <summary>Indique si le fournisseur répond (service lancé, modèle chargeable).</summary>
    Task<bool> IsAvailableAsync(CancellationToken cancellationToken = default);

    /// <summary>Modèles disponibles chez ce fournisseur.</summary>
    Task<IReadOnlyList<LlmModelInfo>> ListModelsAsync(CancellationToken cancellationToken = default);

    /// <summary>Génère une réponse pour la requête donnée.</summary>
    /// <exception cref="LlmException">Le fournisseur a refusé la requête ou a renvoyé une réponse inexploitable.</exception>
    Task<LlmCompletion> CompleteAsync(LlmRequest request, CancellationToken cancellationToken = default);
}

/// <summary>Description d'un modèle.</summary>
/// <param name="Id">Identifiant côté fournisseur (ex. <c>qwen3.5:9b</c>).</param>
/// <param name="ContextLength">Taille de contexte en jetons, si connue.</param>
/// <param name="SizeBytes">Taille sur disque, si connue.</param>
public sealed record LlmModelInfo(string Id, int? ContextLength = null, long? SizeBytes = null);

/// <summary>Auteur d'un message de conversation.</summary>
public enum LlmRole
{
    User,
    Assistant,
}

/// <summary>Message d'une conversation.</summary>
public sealed record LlmMessage(LlmRole Role, string Content);

/// <summary>Requête adressée au modèle.</summary>
/// <param name="Model">Modèle à utiliser.</param>
/// <param name="SystemPrompt">Consignes (localisées dans la langue de l'interface).</param>
/// <param name="UserPrompt">Contenu à analyser.</param>
/// <param name="Temperature">Température d'échantillonnage ; basse pour des analyses reproductibles.</param>
/// <param name="MaxTokens">Nombre maximal de jetons générés.</param>
/// <param name="JsonOutput">Demande une sortie JSON quand le fournisseur le permet.</param>
/// <param name="JsonSchema">Schéma JSON imposé à la réponse (sortie structurée), si le fournisseur le permet.</param>
/// <param name="ContextLength">Taille de contexte demandée (Ollama, moteur embarqué).</param>
public sealed record LlmRequest(
    string Model,
    string SystemPrompt,
    string UserPrompt,
    double Temperature = 0.1,
    int MaxTokens = 1024,
    bool JsonOutput = true,
    string? JsonSchema = null,
    int? ContextLength = null)
{
    /// <summary>Reçoit la vitesse de génération pendant la réponse, si le fournisseur la connaît (moteur intégré).</summary>
    public IProgress<double>? Speed { get; init; }

    /// <summary>Messages placés entre les consignes et <see cref="UserPrompt"/> (discussion).</summary>
    public IReadOnlyList<LlmMessage> Conversation { get; init; } = [];

    /// <summary>Reçoit le texte déjà généré, au fil de la réponse, si le fournisseur le permet (moteur intégré).</summary>
    public IProgress<string>? PartialText { get; init; }

    /// <summary>
    /// Tous les messages dans l'ordre, consignes comprises, avec le nom de rôle attendu par les modèles. Les marqueurs de conversation
    /// présents dans les contenus sont neutralisés.
    /// </summary>
    public IEnumerable<(string Role, string Content)> AllMessages() =>
    [
        ("system", SystemPrompt),
        .. Conversation.Select(m => (m.Role == LlmRole.User ? "user" : "assistant", Analysis.ControlTokens.Neutralize(m.Content))),
        ("user", Analysis.ControlTokens.Neutralize(UserPrompt)),
    ];
}

/// <summary>Réponse du modèle.</summary>
public sealed record LlmCompletion(string Text, int? PromptTokens, int? CompletionTokens, TimeSpan Duration)
{
    /// <summary>Durée de la seule génération (sans le chargement du modèle ni la lecture du prompt) ; <c>null</c> si le fournisseur ne la donne pas.</summary>
    public TimeSpan? GenerationDuration { get; init; }
}

/// <summary>Erreur d'un fournisseur d'IA (service absent, modèle inconnu, réponse invalide ou trop volumineuse…).</summary>
public sealed class LlmException : Exception
{
    /// <summary>Le fournisseur fonctionne, mais sa réponse (ou la taille de ce script) empêche l'analyse : les scripts suivants ne sont pas concernés.</summary>
    public bool IsScriptSpecific { get; init; }

    public LlmException()
    {
    }

    public LlmException(string message)
        : base(message)
    {
    }

    public LlmException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
