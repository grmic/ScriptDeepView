using System.Text;
using System.Text.RegularExpressions;
using ScriptDeepView.Analyzers.Rules;

namespace ScriptDeepView.Analyzers.Secrets;

/// <summary>
/// Masque toute valeur secrète reconnue dans un extrait, quelle que soit la règle qui l'a produit :
/// aucun secret en clair ne doit atteindre la base, la console ou les rapports.
/// Les motifs proviennent des règles marquées <c>secret: true</c> ; s'y ajoute l'heuristique d'entropie.
/// </summary>
public sealed class SecretMasker
{
    private readonly Regex[] _patterns;

    public SecretMasker(IEnumerable<Regex> patterns) => _patterns = [.. patterns];

    /// <summary>Partie visible d'un secret masqué : 4 caractères au plus, et jamais plus d'un quart de la valeur.</summary>
    public static string MaskValue(string value) =>
        string.Concat(value.AsSpan(0, Math.Min(4, value.Length / 4)), "****");

    public string Mask(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text;
        }

        var ranges = new List<(int Start, int Length)>();
        var budget = new MatchBudget();
        foreach (var regex in _patterns)
        {
            if (!budget.TryRun(regex, text, static (r, s) => r.Matches(s).ToList(), out var matches))
            {
                // Par prudence, un texte qu'on n'a pas pu examiner n'est pas restitué.
                return "****";
            }

            foreach (var m in matches!)
            {
                foreach (Capture c in m.Groups["secret"].Captures)
                {
                    if (c.Length > 0)
                    {
                        ranges.Add((c.Index, c.Length));
                    }
                }
            }
        }

        ranges.AddRange(HighEntropy.FindCandidates(text));
        return ranges.Count == 0 ? text : Apply(text, ranges);
    }

    /// <summary>Remplace les plages données (fusionnées si elles se chevauchent) par leur version masquée.</summary>
    internal static string Apply(string text, List<(int Start, int Length)> ranges)
    {
        ranges.Sort((a, b) => a.Start.CompareTo(b.Start));
        var sb = new StringBuilder(text.Length);
        var pos = 0;
        var i = 0;
        while (i < ranges.Count)
        {
            var start = Math.Max(ranges[i].Start, pos);
            var end = ranges[i].Start + ranges[i].Length;
            while (++i < ranges.Count && ranges[i].Start <= end)
            {
                end = Math.Max(end, ranges[i].Start + ranges[i].Length);
            }

            if (end <= start)
            {
                continue;
            }

            sb.Append(text, pos, start - pos);
            sb.Append(MaskValue(text[start..end]));
            pos = end;
        }

        sb.Append(text, pos, text.Length - pos);
        return sb.ToString();
    }
}
