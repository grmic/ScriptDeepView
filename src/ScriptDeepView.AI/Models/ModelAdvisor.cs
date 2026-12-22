using ScriptDeepView.AI.Hardware;

namespace ScriptDeepView.AI.Models;

/// <summary>Recommandation de modèle pour une machine.</summary>
/// <param name="Model">Modèle recommandé ; <c>null</c> si la machine est trop juste pour une analyse IA confortable.</param>
/// <param name="BudgetBytes">Mémoire jugée utilisable pour le modèle.</param>
/// <param name="ReasonKey">Clé de localisation expliquant le choix.</param>
/// <param name="Fits">Modèles du catalogue qui tiennent dans le budget, du plus petit au plus grand.</param>
public sealed record ModelRecommendation(CatalogModel? Model, long BudgetBytes, string ReasonKey, IReadOnlyList<CatalogModel> Fits);

/// <summary>Recommande un modèle adapté au matériel.</summary>
public interface IModelAdvisor
{
    ModelRecommendation Recommend(HardwareProfile hardware);
}

/// <summary>
/// Règles de recommandation :
/// <list type="bullet">
/// <item>Apple Silicon (Metal) : 60 % de la mémoire unifiée, le reste pour le système et les applications ;</item>
/// <item>GPU NVIDIA : 90 % de la mémoire vidéo (modèle entièrement sur le GPU), sinon repli sur le CPU ;</item>
/// <item>CPU seul : 50 % de la RAM, et pas plus de 9B (au-delà, l'analyse devient trop lente) ; 4B au plus sous 8 cœurs.</item>
/// </list>
/// Le plus grand modèle qui tient dans ce budget est retenu.
/// </summary>
public sealed class ModelAdvisor : IModelAdvisor
{
    public ModelRecommendation Recommend(HardwareProfile hardware)
    {
        ArgumentNullException.ThrowIfNull(hardware);

        long budget;
        double maxParams = double.MaxValue;
        string reason;
        switch (hardware.Accelerator)
        {
            case Accelerator.Metal:
                budget = (long)((hardware.GpuMemoryBytes ?? hardware.TotalMemoryBytes) * 0.6);
                reason = "Ai.Reason.Metal";
                break;
            case Accelerator.Cuda when hardware.GpuMemoryBytes is { } vram && (long)(vram * 0.9) >= ModelCatalog.Models[0].RequiredMemoryBytes:
                budget = (long)(vram * 0.9);
                reason = "Ai.Reason.Cuda";
                break;
            default:
                budget = hardware.TotalMemoryBytes / 2;
                maxParams = hardware.LogicalCores >= 8 ? 9 : 4;
                reason = "Ai.Reason.Cpu";
                break;
        }

        var fits = ModelCatalog.Models
            .Where(m => m.RequiredMemoryBytes <= budget && m.ParametersBillions <= maxParams)
            .OrderBy(m => m.ParametersBillions)
            .ToList();

        return fits.Count == 0
            ? new ModelRecommendation(null, budget, "Ai.Reason.TooSmall", fits)
            : new ModelRecommendation(fits[^1], budget, reason, fits);
    }
}
