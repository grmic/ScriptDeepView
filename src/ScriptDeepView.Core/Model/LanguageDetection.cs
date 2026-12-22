namespace ScriptDeepView.Core.Model;

/// <summary>Résultat de la détection du langage d'un script.</summary>
/// <param name="Language">Langage détecté.</param>
/// <param name="Confidence">Confiance entre 0 et 1.</param>
/// <param name="Method">Indice principal ayant conduit à la décision.</param>
public sealed record LanguageDetection(ScriptLanguage Language, double Confidence, DetectionMethod Method)
{
    public static LanguageDetection Unknown { get; } = new(ScriptLanguage.Unknown, 0, DetectionMethod.None);
}

/// <summary>Indice utilisé pour détecter le langage.</summary>
public enum DetectionMethod
{
    None,
    Extension,
    Shebang,
    Content,

    /// <summary>Correction enregistrée par l'utilisateur (même contenu, extension, interpréteur ou contenu proche).</summary>
    Learned,

    /// <summary>Langage identifié par l'IA locale.</summary>
    Ai,
}

/// <summary>Version (minimale) estimée d'un langage, déduite de la syntaxe.</summary>
/// <param name="Version">Libellé de version, par exemple « 3.8+ » ou « ES2020 ».</param>
/// <param name="Evidence">Élément de syntaxe ayant permis l'estimation.</param>
public sealed record LanguageVersion(string Version, string Evidence);
