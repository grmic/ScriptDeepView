using System.Text.RegularExpressions;

namespace ScriptDeepView.Analyzers.Rules;

/// <summary>
/// Évaluations d'une règle sur un fichier. Le délai d'une expression régulière est un temps d'horloge : une machine chargée ou en
/// veille peut le dépasser sur une ligne banale. L'évaluation est donc recommencée ; seule une expression vraiment trop coûteuse
/// (ReDoS) échoue à chaque essai. Le nombre d'abandons est borné : au-delà, la règle s'arrête pour ce fichier.
/// </summary>
internal sealed class MatchBudget
{
    /// <summary>Essais par évaluation.</summary>
    internal const int Attempts = 3;

    /// <summary>Évaluations abandonnées avant d'arrêter la règle sur le fichier.</summary>
    internal const int MaxAbandoned = 3;

    private int _abandoned;

    public bool Exhausted => _abandoned >= MaxAbandoned;

    /// <summary>Faux si le délai est dépassé à chaque essai.</summary>
    public bool TryRun<T>(Regex regex, string text, Func<Regex, string, T> evaluate, out T? result)
    {
        for (var i = 0; i < Attempts; i++)
        {
            try
            {
                result = evaluate(regex, text);
                return true;
            }
            catch (RegexMatchTimeoutException)
            {
                // Nouvel essai.
            }
        }

        _abandoned++;
        result = default;
        return false;
    }
}
