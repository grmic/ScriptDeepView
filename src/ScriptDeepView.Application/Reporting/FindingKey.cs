using System.Security.Cryptography;
using System.Text;

namespace ScriptDeepView.Application.Reporting;

/// <summary>
/// Identité d'un constat d'un scan à l'autre, pour retrouver le statut et le commentaire de l'utilisateur : fichier, règle et
/// extrait de code. Ajouter des lignes ailleurs dans le script ne la change pas ; modifier le code concerné, si.
/// <para>
/// Un avis ne doit jamais s'appliquer à un autre code que celui qui a été vérifié. Quand l'extrait ne suffit pas à le garantir
/// (secret masqué, ligne tronquée, même extrait présent plusieurs fois, constat de l'IA), la clé inclut l'empreinte du fichier :
/// l'avis ne vaut alors que tant que le fichier entier est inchangé.
/// </para>
/// </summary>
public static class FindingKey
{
    /// <summary>Clés des constats statiques d'un fichier, dans l'ordre donné. Tous les constats du fichier doivent être fournis.</summary>
    public static IReadOnlyList<string> ForStatic(string path, string sha256, IReadOnlyList<(string RuleId, int Line, int Column, string Snippet)> findings)
    {
        ArgumentNullException.ThrowIfNull(findings);
        var counts = findings.CountBy(f => (f.RuleId, f.Snippet.Trim())).ToDictionary();
        return Distinct(findings.Select(f =>
        {
            var snippet = f.Snippet.Trim();
            var ambiguous = counts[(f.RuleId, snippet)] > 1
                || snippet.Contains("****", StringComparison.Ordinal)
                || snippet.EndsWith('…');
            return ambiguous
                ? Hash(path, f.RuleId, snippet, sha256, Invariant(f.Line), Invariant(f.Column))
                : Hash(path, f.RuleId, snippet);
        }));
    }

    /// <summary>
    /// Clés des constats proposés par l'IA pour un fichier, dans l'ordre stocké. Leurs textes peuvent changer à chaque analyse.
    /// Tous les constats doivent être fournis : un petit modèle répète parfois le même.
    /// </summary>
    public static IReadOnlyList<string> ForAi(string path, string sha256, IReadOnlyList<(int Line, string Title, string Explanation)> findings) =>
        Distinct(findings.Select(f => Hash(path, SarifReportWriter.AiRuleId, f.Title, sha256, Invariant(f.Line), f.Explanation)));

    /// <summary>Deux constats n'ont jamais la même clé : les répétitions sont numérotées, la première garde la clé simple.</summary>
    private static List<string> Distinct(IEnumerable<string> keys)
    {
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        var result = new List<string>();
        foreach (var key in keys)
        {
            var n = seen[key] = seen.GetValueOrDefault(key) + 1;
            result.Add(n == 1 ? key : Hash(key, Invariant(n)));
        }

        return result;
    }

    private static string Invariant(int value) => value.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static string Hash(string path, params string[] parts)
    {
        var normalized = OperatingSystem.IsLinux() ? path : path.ToUpperInvariant();
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\u001f', [normalized, .. parts]))));
    }
}
