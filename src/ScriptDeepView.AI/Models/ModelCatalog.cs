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
/// <param name="ContextLength">Contexte utilisé pour l'analyse.</param>
public sealed record CatalogModel(
    string Id,
    string DisplayName,
    double ParametersBillions,
    string HuggingFaceRepo,
    string FileName,
    long SizeBytes,
    string OllamaTag,
    string LmStudioId,
    int ContextLength = 16384)
{
    /// <summary>Mémoire nécessaire estimée : poids + cache de contexte + marge d'exécution.</summary>
    public long RequiredMemoryBytes => SizeBytes + (long)(1.5 * ModelCatalog.GiB);
}

/// <summary>
/// Modèles recommandés : famille Qwen3.5 (instruction, bonne compréhension du code, sortie JSON fiable), quantification Q4_K_M,
/// fichiers GGUF publiés par lmstudio-community sur Hugging Face. Le moteur embarqué vérifie l'empreinte SHA-256 annoncée par Hugging Face.
/// </summary>
public static class ModelCatalog
{
    public const long GiB = 1024L * 1024 * 1024;

    public static IReadOnlyList<CatalogModel> Models { get; } =
    [
        new("qwen3.5-2b", "Qwen3.5 2B (Q4_K_M)", 2, "lmstudio-community/Qwen3.5-2B-GGUF", "Qwen3.5-2B-Q4_K_M.gguf", 1_270_808_032, "qwen3.5:2b", "qwen/qwen3.5-2b"),
        new("qwen3.5-4b", "Qwen3.5 4B (Q4_K_M)", 4, "lmstudio-community/Qwen3.5-4B-GGUF", "Qwen3.5-4B-Q4_K_M.gguf", 2_707_513_696, "qwen3.5:4b", "qwen/qwen3.5-4b"),
        new("qwen3.5-9b", "Qwen3.5 9B (Q4_K_M)", 9, "lmstudio-community/Qwen3.5-9B-GGUF", "Qwen3.5-9B-Q4_K_M.gguf", 5_627_044_256, "qwen3.5:9b", "qwen/qwen3.5-9b"),
        new("qwen3.5-27b", "Qwen3.5 27B (Q4_K_M)", 27, "lmstudio-community/Qwen3.5-27B-GGUF", "Qwen3.5-27B-Q4_K_M.gguf", 16_540_271_680, "qwen3.5:27b", "qwen/qwen3.5-27b"),
    ];

    public static CatalogModel? Find(string id) =>
        Models.FirstOrDefault(m => string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase)
            || string.Equals(m.FileName, id, StringComparison.OrdinalIgnoreCase));
}
