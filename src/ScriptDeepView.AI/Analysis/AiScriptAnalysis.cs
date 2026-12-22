using ScriptDeepView.Core.Model;

namespace ScriptDeepView.AI.Analysis;

/// <summary>Résultat validé de l'analyse IA d'un script.</summary>
/// <param name="Summary">Description de la fonction du script.</param>
/// <param name="Risk">Niveau de risque global estimé ; <c>null</c> = aucun risque identifié.</param>
/// <param name="Findings">Constats complémentaires trouvés par le modèle.</param>
/// <param name="Reviews">Avis du modèle sur les constats statiques (confirmé, faux positif, incertain).</param>
public sealed record AiScriptAnalysis(string Summary, Severity? Risk, IReadOnlyList<AiFinding> Findings, IReadOnlyList<AiReview> Reviews);

/// <summary>Constat proposé par le modèle.</summary>
public sealed record AiFinding(FindingCategory Category, Severity Severity, int Line, string Title, string Explanation, string Fix);

/// <summary>Avis du modèle sur un constat statique.</summary>
public sealed record AiReview(string RuleId, int Line, AiVerdict Verdict, string Explanation);

public enum AiVerdict
{
    Uncertain,
    Confirmed,
    FalsePositive,
}

/// <summary>Constats et avis tels que stockés (colonne <c>FindingsJson</c>).</summary>
public sealed record AiStoredDetails(IReadOnlyList<AiFinding> Findings, IReadOnlyList<AiReview> Reviews);
