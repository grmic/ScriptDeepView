using ScriptDeepView.AI.Analysis;

namespace ScriptDeepView.AI.Models;

/// <summary>Modèle proposé par ScriptDeepView, disponible pour les trois fournisseurs.</summary>
/// <param name="Id">Identifiant court (ex. <c>qwen3.5-9b</c>).</param>
/// <param name="DisplayName">Nom affiché.</param>
/// <param name="ParametersBillions">Taille du modèle (milliards de paramètres).</param>
/// <param name="HuggingFaceRepo">Dépôt Hugging Face du fichier GGUF (moteur embarqué).</param>
/// <param name="FileName">Nom du fichier GGUF.</param>
/// <param name="SizeBytes">Taille du fichier GGUF.</param>
/// <param name="OllamaTag">Nom du modèle pour <c>ollama pull</c>.</param>
/// <param name="LmStudioId">Identifiant de recherche dans LM Studio.</param>
/// <param name="ContextBytesPerToken">Mémoire du cache de contexte par jeton (estimation).</param>
public sealed record CatalogModel(
    string Id,
    string DisplayName,
    double ParametersBillions,
    string HuggingFaceRepo,
    string FileName,
    long SizeBytes,
    string OllamaTag,
    string LmStudioId,
    int ContextBytesPerToken = 32 * 1024)
{
    /// <summary>Mémoire nécessaire estimée avec le contexte par défaut : poids + cache de contexte + marge d'exécution.</summary>
    public long RequiredMemoryBytes => RequiredMemory(ContextBudget.Default);

    /// <summary>Mémoire nécessaire estimée avec ce contexte.</summary>
    public long RequiredMemory(int contextLength) => SizeBytes + ModelCatalog.WorkingMemory(contextLength, ContextBytesPerToken);
}

/// <summary>
/// Modèles recommandés : famille Qwen3.5 (instruction, bonne compréhension du code, sortie JSON fiable), quantification Q4_K_M,
/// fichiers GGUF publiés par lmstudio-community sur Hugging Face. Le moteur embarqué vérifie l'empreinte SHA-256 annoncée par Hugging Face.
/// </summary>
public static class ModelCatalog
{
    public const long GiB = 1024L * 1024 * 1024;

    /// <summary>Cache de contexte par jeton supposé pour un modèle hors catalogue (32 couches, 8 têtes clé/valeur de 128, sur 16 bits).</summary>
    public const int UnknownContextBytesPerToken = 128 * 1024;

    /// <summary>
    /// Mémoire de travail en plus des poids : 1,5 Gio jusqu'au contexte par défaut, puis le cache des jetons supplémentaires.
    /// Qwen3.5 ne garde un cache complet que pour une couche sur quatre, soit 32 Kio par jeton pour le 9B (8 couches × 4 têtes × 2 × 256 × 16 bits).
    /// </summary>
    public static long WorkingMemory(int contextLength, int bytesPerToken) =>
        (3 * GiB / 2) + (Math.Max(0, contextLength - ContextBudget.Default) * (long)bytesPerToken);

    public static IReadOnlyList<CatalogModel> Models { get; } =
    [
        new("qwen3.5-2b", "Qwen3.5 2B (Q4_K_M)", 2, "lmstudio-community/Qwen3.5-2B-GGUF", "Qwen3.5-2B-Q4_K_M.gguf", 1_270_808_032, "qwen3.5:2b", "qwen/qwen3.5-2b"),
        new("qwen3.5-4b", "Qwen3.5 4B (Q4_K_M)", 4, "lmstudio-community/Qwen3.5-4B-GGUF", "Qwen3.5-4B-Q4_K_M.gguf", 2_707_513_696, "qwen3.5:4b", "qwen/qwen3.5-4b"),
        new("qwen3.5-9b", "Qwen3.5 9B (Q4_K_M)", 9, "lmstudio-community/Qwen3.5-9B-GGUF", "Qwen3.5-9B-Q4_K_M.gguf", 5_627_044_256, "qwen3.5:9b", "qwen/qwen3.5-9b"),
        new("qwen3.5-27b", "Qwen3.5 27B (Q4_K_M)", 27, "lmstudio-community/Qwen3.5-27B-GGUF", "Qwen3.5-27B-Q4_K_M.gguf", 16_540_271_680, "qwen3.5:27b", "qwen/qwen3.5-27b", 128 * 1024),
    ];

    public static CatalogModel? Find(string id) =>
        Models.FirstOrDefault(m => string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase)
            || string.Equals(m.FileName, id, StringComparison.OrdinalIgnoreCase));
}
