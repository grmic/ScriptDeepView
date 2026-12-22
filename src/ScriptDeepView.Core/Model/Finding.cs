namespace ScriptDeepView.Core.Model;

/// <summary>Constat produit par une règle d'analyse statique.</summary>
/// <param name="RuleId">Identifiant stable de la règle (ex. SDV-PS-001).</param>
/// <param name="Category">Famille du constat.</param>
/// <param name="Severity">Gravité.</param>
/// <param name="Line">Ligne (base 1), 0 si le constat porte sur tout le fichier.</param>
/// <param name="Column">Colonne (base 1), 0 si inconnue.</param>
/// <param name="Snippet">Extrait du code concerné (tronqué, secrets masqués).</param>
public sealed record Finding(
    string RuleId,
    FindingCategory Category,
    Severity Severity,
    int Line,
    int Column,
    string Snippet);
