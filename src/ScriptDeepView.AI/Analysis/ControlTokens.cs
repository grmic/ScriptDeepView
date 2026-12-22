using System.Text.RegularExpressions;

namespace ScriptDeepView.AI.Analysis;

/// <summary>
/// Neutralise les marqueurs de conversation des modèles (<c>&lt;|im_start|&gt;</c>, <c>&lt;start_of_turn&gt;</c>…) dans un contenu envoyé :
/// un script ne doit pas pouvoir fermer son message pour se faire passer pour les consignes ou pour l'utilisateur.
/// </summary>
public static partial class ControlTokens
{
    public static string Neutralize(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.Contains('<', StringComparison.Ordinal) ? Marker().Replace(text, "< ") : text;
    }

    [GeneratedRegex(@"<(?=[|｜][^<>\s]{1,60}>|/?(?:start_of_turn|end_of_turn|think|bos|eos)>)", RegexOptions.IgnoreCase, 2000)]
    private static partial Regex Marker();
}
