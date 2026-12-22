using System.Text.RegularExpressions;

namespace ScriptDeepView.Analyzers.Secrets;

/// <summary>
/// Repère les littéraux qui ressemblent à des clés aléatoires (forte entropie de Shannon), même sans nom évocateur.
/// Les empreintes hexadécimales (hash, GUID) sont volontairement écartées : leur entropie est plafonnée à 4 bits par caractère.
/// </summary>
public static partial class HighEntropy
{
    /// <summary>Entropie minimale, en bits par caractère.</summary>
    public const double Threshold = 4.3;

    public const int MinLength = 24;

    public static IEnumerable<(int Start, int Length)> FindCandidates(string line)
    {
        if (line.Length < MinLength || Context().IsMatch(line))
        {
            yield break;
        }

        foreach (Match m in Literal().Matches(line))
        {
            var value = m.Groups["v"];
            if (IsLikelySecret(value.Value))
            {
                yield return (value.Index, value.Length);
            }
        }
    }

    public static bool IsLikelySecret(string value)
    {
        if (value.Length < MinLength)
        {
            return false;
        }

        if (SnakeCaseIdentifier().IsMatch(value))
        {
            return false;
        }

        bool upper = false, lower = false, digit = false;
        foreach (var c in value)
        {
            upper |= char.IsAsciiLetterUpper(c);
            lower |= char.IsAsciiLetterLower(c);
            digit |= char.IsAsciiDigit(c);
        }

        // Un identifiant lisible (CamelCase sans chiffres, chemin…) n'est pas une clé.
        return upper && lower && digit && ShannonEntropy(value) >= Threshold;
    }

    public static double ShannonEntropy(string value)
    {
        Span<int> counts = stackalloc int[128];
        var n = 0;
        foreach (var c in value)
        {
            if (c < 128)
            {
                counts[c]++;
                n++;
            }
        }

        double entropy = 0;
        foreach (var count in counts)
        {
            if (count > 0)
            {
                var p = count / (double)n;
                entropy -= p * Math.Log2(p);
            }
        }

        return entropy;
    }

    [GeneratedRegex(@"^[A-Za-z][a-z0-9]*(_[A-Za-z0-9]+){2,}$")]
    private static partial Regex SnakeCaseIdentifier();

    [GeneratedRegex(@"[""'`](?<v>[A-Za-z0-9+/=_\-]{24,200})[""'`]")]
    private static partial Regex Literal();

    /// <summary>Contexte d'empreinte ou d'identifiant public : pas un secret.</summary>
    [GeneratedRegex(@"(?i)(sha\d*|md5|hash|checksum|digest|integrity|guid|uuid|nonce|thumbprint|fingerprint|example|sample|base64\s*(test|data))")]
    private static partial Regex Context();
}
