using ScriptDeepView.AI.Models;
using ScriptDeepView.Storage.Entities;

namespace ScriptDeepView.Application;

/// <summary>Vitesses mesurées d'un même modèle avec Ollama et avec le moteur intégré, sur un Mac.</summary>
public sealed record EngineComparison(string Model, double Ollama, int OllamaRuns, double Embedded, int EmbeddedRuns)
{
    /// <summary>Gain d'Ollama, en pourcentage (négatif s'il est plus lent).</summary>
    public int GainPercent => (int)Math.Round(100 * ((Ollama / Embedded) - 1));
}

/// <summary>Bilans des mesures de vitesse de l'IA.</summary>
public static class BenchmarkStats
{
    /// <summary>Moyenne pondérée : total des jetons sur total du temps, pour qu'un script très court ne la fausse pas.</summary>
    public static double Average(IReadOnlyCollection<AiBenchmarkEntity> runs) =>
        runs.Sum(b => b.CompletionTokens) / Math.Max(0.001, runs.Sum(b => b.CompletionTokens / b.TokensPerSecond));

    /// <summary>
    /// Compare Ollama et le moteur intégré pour le modèle du catalogue le plus mesuré avec les deux ; <c>null</c> sans mesure des deux.
    /// Seules les mesures du moteur intégré sur une puce Apple comptent : la base peut venir d'un autre ordinateur.
    /// </summary>
    public static EngineComparison? CompareOnMac(IReadOnlyCollection<AiBenchmarkEntity> all)
    {
        ArgumentNullException.ThrowIfNull(all);
        var usable = all.Where(b => b is { TokensPerSecond: > 0, CompletionTokens: > 0 }).ToList();
        return ModelCatalog.Models
            .Select(m => (
                Model: m,
                Ollama: usable.FindAll(b => b.Provider == "ollama" && string.Equals(b.Model, m.OllamaTag, StringComparison.OrdinalIgnoreCase)),
                Embedded: usable.FindAll(b => b.Provider == "embedded" && string.Equals(b.Model, m.Id, StringComparison.OrdinalIgnoreCase) && b.Device?.Contains("Apple", StringComparison.OrdinalIgnoreCase) == true)))
            .Where(x => x.Ollama.Count > 0 && x.Embedded.Count > 0)
            .OrderByDescending(x => Math.Min(x.Ollama.Count, x.Embedded.Count))
            .ThenByDescending(x => x.Ollama.Count + x.Embedded.Count)
            .Select(x => new EngineComparison(x.Model.DisplayName, Average(x.Ollama), x.Ollama.Count, Average(x.Embedded), x.Embedded.Count))
            .FirstOrDefault();
    }
}
