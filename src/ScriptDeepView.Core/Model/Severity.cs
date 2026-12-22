namespace ScriptDeepView.Core.Model;

/// <summary>Gravité d'un constat, de la plus faible à la plus forte.</summary>
public enum Severity
{
    Info = 0,
    Low = 1,
    Medium = 2,
    High = 3,
    Critical = 4,
}

/// <summary>Famille d'un constat.</summary>
public enum FindingCategory
{
    /// <summary>Problème de sécurité (exécution dynamique, secret en dur, téléchargement puis exécution…).</summary>
    Security,

    /// <summary>Code probablement bogué ou fragile.</summary>
    Bug,

    /// <summary>Code fonctionnel mais peu performant ou obsolète.</summary>
    Performance,
}
