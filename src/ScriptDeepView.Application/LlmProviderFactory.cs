using ScriptDeepView.AI;
using ScriptDeepView.AI.Embedded;
using ScriptDeepView.AI.Hardware;
using ScriptDeepView.AI.Models;
using ScriptDeepView.AI.Providers;

namespace ScriptDeepView.Application;

/// <summary>Configuration d'un fournisseur d'IA, quelle que soit l'interface (CLI, bureau…).</summary>
/// <param name="Provider">ollama, lmstudio ou embedded.</param>
/// <param name="Url">Adresse du service (Ollama, LM Studio) ; <c>null</c> = adresse par défaut.</param>
/// <param name="AllowRemote">Autorise une adresse non locale (le contenu des scripts quitte alors la machine).</param>
/// <param name="ModelsDirectory">Dossier des modèles GGUF du moteur embarqué.</param>
public sealed record AiProviderSettings(string Provider, string? Url = null, bool AllowRemote = false, string? ModelsDirectory = null)
{
    public TimeSpan Timeout { get; init; } = TimeSpan.FromMinutes(5);
}

public static class LlmProviderFactory
{
    public static IReadOnlyList<string> ProviderIds { get; } = ["embedded", "ollama", "lmstudio"];

    /// <summary>Crée le fournisseur. Lève <see cref="ArgumentException"/> si le fournisseur ou l'adresse est refusé.</summary>
    public static ILlmProvider Create(AiProviderSettings settings, IHardwareProbe? probe = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return settings.Provider.ToLowerInvariant() switch
        {
            "ollama" => new OllamaProvider(Http(settings, OllamaProvider.DefaultUrl)),
            "lmstudio" or "openai" => new OpenAiCompatibleProvider(Http(settings, OpenAiCompatibleProvider.LmStudioUrl)),
            "embedded" => new EmbeddedLlmProvider(settings.ModelsDirectory ?? ModelDownloader.DefaultModelsDirectory, (probe ?? new HardwareProbe()).Probe()),
            _ => throw new ArgumentException($"Fournisseur inconnu : {settings.Provider} (attendu : {string.Join(", ", ProviderIds)}).", nameof(settings)),
        };
    }

    private static HttpProviderOptions Http(AiProviderSettings s, string defaultUrl) => new()
    {
        BaseUrl = s.Url ?? defaultUrl,
        AllowRemote = s.AllowRemote,
        Timeout = s.Timeout,
        // Clé facultative pour un serveur protégé : lue dans l'environnement, jamais en argument (visible dans la liste des processus).
        ApiKey = Environment.GetEnvironmentVariable("SDV_AI_API_KEY"),
    };

    /// <summary>
    /// Modèle à utiliser : celui demandé, sinon le modèle recommandé pour la machine s'il est installé chez ce fournisseur,
    /// sinon le premier disponible. <c>null</c> si aucun modèle n'est disponible.
    /// </summary>
    public static async Task<string?> ResolveModelAsync(ILlmProvider provider, string? requested, ModelRecommendation recommendation, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(recommendation);
        if (!string.IsNullOrWhiteSpace(requested))
        {
            return requested;
        }

        var models = await provider.ListModelsAsync(ct).ConfigureAwait(false);
        if (models.Count == 0)
        {
            return null;
        }

        // Du modèle recommandé vers les plus petits, puis n'importe quel modèle installé.
        foreach (var candidate in recommendation.Fits.Reverse())
        {
            var match = models.FirstOrDefault(m => Matches(provider.Id, m.Id, candidate));
            if (match is not null)
            {
                return match.Id;
            }
        }

        return models[0].Id;
    }

    internal static bool Matches(string providerId, string installed, CatalogModel model) => providerId switch
    {
        "ollama" => string.Equals(installed, model.OllamaTag, StringComparison.OrdinalIgnoreCase)
            || installed.StartsWith(model.OllamaTag + "-", StringComparison.OrdinalIgnoreCase),
        "embedded" => string.Equals(installed, model.Id, StringComparison.OrdinalIgnoreCase),
        _ => installed.Contains(model.LmStudioId.Split('/')[^1], StringComparison.OrdinalIgnoreCase),
    };
}
