namespace ScriptDeepView.AI.Analysis;

/// <summary>
/// Répartition du contexte du modèle (en jetons) entre le script, les consignes et la réponse.
/// Le contexte est la quantité de texte que le modèle garde en mémoire pendant une analyse.
/// </summary>
public static class ContextBudget
{
    public const int Default = 16_384;
    public const int Min = 8_192;

    /// <summary>Contexte maximal des modèles du catalogue (Qwen3.5).</summary>
    public const int Max = 262_144;

    private const int MaxResponseTokens = 4_096;

    /// <summary>Jetons réservés aux consignes et aux constats statiques.</summary>
    private const int InstructionTokens = 2_288;

    /// <summary>Caractères par jeton, valeur prudente pour du code avec numéros de ligne.</summary>
    private const double CharsPerToken = 2.4;

    /// <summary>Valeurs proposées à l'utilisateur.</summary>
    public static IReadOnlyList<int> Choices { get; } = [8_192, 16_384, 32_768, 65_536, 131_072];

    public static int Clamp(int contextLength) => Math.Clamp(contextLength, Min, Max);

    /// <summary>Jetons laissés à la réponse : un quart du contexte, 4096 au plus.</summary>
    public static int ResponseTokens(int contextLength) => Math.Min(MaxResponseTokens, contextLength / 4);

    /// <summary>Caractères du script (lignes numérotées) envoyés en une fois : 24 000 avec le contexte par défaut.</summary>
    public static int ScriptChars(int contextLength) =>
        (int)((Clamp(contextLength) - ResponseTokens(Clamp(contextLength)) - InstructionTokens) * CharsPerToken);
}
