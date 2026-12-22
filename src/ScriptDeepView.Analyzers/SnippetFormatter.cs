using System.Text.RegularExpressions;
using ScriptDeepView.Analyzers.Secrets;

namespace ScriptDeepView.Analyzers;

/// <summary>Prépare l'extrait de code stocké avec un constat : sans secret en clair, puis tronqué.</summary>
internal static class SnippetFormatter
{
    public const int MaxLength = 160;

    /// <summary>Masque la valeur capturée par le groupe <c>secret</c> de la règle (la ligne n'est pas encore tronquée).</summary>
    public static string Format(string line, Group? secret)
    {
        if (secret is { Success: true })
        {
            var ranges = secret.Captures.Where(c => c.Length > 0).Select(c => (c.Index, c.Length)).ToList();
            if (ranges.Count > 0)
            {
                return SecretMasker.Apply(line, ranges);
            }
        }

        return line;
    }

    public static string Truncate(string text)
    {
        text = text.Trim();
        return text.Length <= MaxLength ? text : string.Concat(text.AsSpan(0, MaxLength - 1), "…");
    }
}
