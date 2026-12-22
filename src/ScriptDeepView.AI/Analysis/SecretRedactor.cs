using System.Text.RegularExpressions;

namespace ScriptDeepView.AI.Analysis;

/// <summary>
/// Masque les secrets évidents (mots de passe, jetons, clés) avant l'envoi d'un script au modèle :
/// même locale, la réponse peut être stockée et affichée ; et une adresse distante peut avoir été autorisée.
/// </summary>
public static partial class SecretRedactor
{
    public const string Mask = "«secret masqué»";

    public static string Redact(string content)
    {
        ArgumentNullException.ThrowIfNull(content);
        try
        {
            var text = PrivateKey().Replace(content, Mask);
            text = KnownToken().Replace(text, Mask);
            text = Assignment().Replace(text, m => m.Groups["prefix"].Value + Mask);
            text = UrlCredentials().Replace(text, m => m.Groups["scheme"].Value + Mask + "@");
            return text;
        }
        catch (RegexMatchTimeoutException)
        {
            // Contenu pathologique : on n'envoie rien plutôt qu'un contenu non masqué.
            return Mask;
        }
    }

    /// <summary>
    /// Masque les secrets d'un texte rédigé (question, commentaire). Contrairement à un script, « le token utilisé » n'y est pas une
    /// affectation : seules les valeurs qui suivent « = » ou « : » et contiennent un chiffre, ou sont entre guillemets, sont masquées.
    /// </summary>
    public static string RedactProse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        try
        {
            text = KnownToken().Replace(PrivateKey().Replace(text, Mask), Mask);
            text = Assignment().Replace(text, m =>
                m.Groups["prefix"].Value.AsSpan().ContainsAny('=', ':') && (m.Groups["quote"].Length > 0 || m.Groups["value"].Value.Any(char.IsAsciiDigit))
                    ? m.Groups["prefix"].Value + Mask
                    : m.Value);
            return UrlCredentials().Replace(text, m => m.Groups["scheme"].Value + Mask + "@");
        }
        catch (RegexMatchTimeoutException)
        {
            return Mask;
        }
    }

    [GeneratedRegex(@"-----BEGIN [A-Z ]*PRIVATE KEY-----[\s\S]{0,10000}?-----END [A-Z ]*PRIVATE KEY-----", RegexOptions.None, 2000)]
    private static partial Regex PrivateKey();

    // AWS, GitHub, Slack, Stripe, Google, OpenAI/Anthropic, JWT.
    [GeneratedRegex(@"\b(?:AKIA[0-9A-Z]{16}|gh[pousr]_[A-Za-z0-9]{36,255}|github_pat_[A-Za-z0-9_]{22,255}|xox[abprs]-[A-Za-z0-9-]{10,200}|sk_(?:live|test)_[A-Za-z0-9]{10,200}|AIza[0-9A-Za-z_\-]{35}|sk-(?:ant-|proj-)?[A-Za-z0-9_\-]{20,200}|eyJ[A-Za-z0-9_\-]{10,2000}\.[A-Za-z0-9_\-]{10,4000}\.[A-Za-z0-9_\-]{10,2000})", RegexOptions.None, 2000)]
    private static partial Regex KnownToken();

    // password = "…", $ApiKey = '…', token: …, -Password …
    [GeneratedRegex(@"(?<prefix>(?i:[\w$.-]{0,40}(?:passw(?:or)?d|pwd|secret|token|api[_-]?key|apikey|access[_-]?key|client[_-]?secret|auth)[\w]{0,20})\s{0,5}(?::=|=|:|\s)\s{0,5}(?<quote>[""']?))(?![$%(\[{])(?<value>[^\s""'`;,()]{4,500})(?=\k<quote>(?:[\s;,)]|$))", RegexOptions.None, 2000)]
    private static partial Regex Assignment();

    [GeneratedRegex(@"(?<scheme>\b[a-z][a-z0-9+.\-]{1,20}://)[^\s/@:]{1,200}:[^\s/@]{1,200}@", RegexOptions.IgnoreCase, 2000)]
    private static partial Regex UrlCredentials();
}
