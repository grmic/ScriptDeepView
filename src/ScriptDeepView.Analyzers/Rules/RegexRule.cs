using System.Text.RegularExpressions;
using ScriptDeepView.Core.Analysis;
using ScriptDeepView.Core.Model;

namespace ScriptDeepView.Analyzers.Rules;

/// <summary>
/// Règle évaluée ligne par ligne à l'aide d'une expression régulière.
/// Les lignes de commentaire sont ignorées. Un groupe nommé <c>secret</c> est masqué dans l'extrait.
/// </summary>
public sealed class RegexRule : IRule
{
    /// <summary>Lignes plus longues que cette limite (code minifié) : seuls les premiers caractères sont analysés.</summary>
    public const int MaxLineLength = 4000;

    private const int MaxFindingsPerFile = 25;
    private static readonly TimeSpan MatchTimeout = TimeSpan.FromMilliseconds(250);

    private readonly Regex _pattern;
    private readonly Regex? _excludeLine;
    private readonly Regex? _skipIfFile;
    private readonly Regex? _requireFile;

    /// <param name="descriptor">Métadonnées.</param>
    /// <param name="pattern">Motif recherché sur chaque ligne.</param>
    /// <param name="ignoreCase">Recherche insensible à la casse.</param>
    /// <param name="excludeLine">Ignore la ligne si ce motif y figure aussi (ex. <c>Loader=SafeLoader</c>).</param>
    /// <param name="skipIfFile">N'applique pas la règle si le fichier contient ce motif (ex. <c>set -e</c>).</param>
    /// <param name="requireFile">N'applique la règle que si le fichier contient ce motif.</param>
    /// <param name="includeComments">Analyse aussi les lignes de commentaire (secrets).</param>
    /// <param name="secret">Le motif détecte un secret : il sert aussi à masquer les extraits de toutes les règles.</param>
    public RegexRule(
        RuleDescriptor descriptor,
        string pattern,
        bool ignoreCase = false,
        string? excludeLine = null,
        string? skipIfFile = null,
        string? requireFile = null,
        bool includeComments = false,
        bool secret = false)
    {
        Descriptor = descriptor;
        var options = RegexOptions.CultureInvariant | RegexOptions.Compiled | (ignoreCase ? RegexOptions.IgnoreCase : RegexOptions.None);
        _pattern = new Regex(pattern, options, MatchTimeout);
        _excludeLine = excludeLine is null ? null : new Regex(excludeLine, options, MatchTimeout);
        _skipIfFile = skipIfFile is null ? null : new Regex(skipIfFile, options | RegexOptions.Multiline, MatchTimeout);
        _requireFile = requireFile is null ? null : new Regex(requireFile, options | RegexOptions.Multiline, MatchTimeout);
        IncludeComments = includeComments;
        IsSecret = secret;
        Fingerprint = string.Join('\u001f', descriptor.Id, descriptor.Severity, descriptor.Category, string.Join(',', descriptor.Languages.Order()), pattern, ignoreCase, excludeLine, skipIfFile, requireFile, includeComments, secret);
    }

    public RuleDescriptor Descriptor { get; }

    public string Fingerprint { get; }

    public bool IncludeComments { get; }

    public bool IsSecret { get; }

    /// <summary>Motif principal (utilisé pour le masquage des secrets).</summary>
    public Regex Pattern => _pattern;

    public IEnumerable<Finding> Analyze(ScriptSource source)
    {
        try
        {
            if (_skipIfFile?.IsMatch(source.Content) == true || _requireFile?.IsMatch(source.Content) == false)
            {
                return [];
            }
        }
        catch (RegexMatchTimeoutException)
        {
            return [];
        }

        return AnalyzeLines(source);
    }

    private IEnumerable<Finding> AnalyzeLines(ScriptSource source)
    {
        var count = 0;
        var lines = source.Lines;
        for (var i = 0; i < lines.Count && count < MaxFindingsPerFile; i++)
        {
            var line = lines[i].Length > MaxLineLength ? lines[i][..MaxLineLength] : lines[i];
            if (!IncludeComments && CommentSyntax.IsCommentLine(source.Language, line))
            {
                continue;
            }

            Match match;
            try
            {
                match = _pattern.Match(line);
                if (!match.Success || _excludeLine?.IsMatch(line) == true)
                {
                    continue;
                }
            }
            catch (RegexMatchTimeoutException)
            {
                continue;
            }

            count++;
            yield return new Finding(
                Descriptor.Id,
                Descriptor.Category,
                Descriptor.Severity,
                i + 1,
                match.Index + 1,
                SnippetFormatter.Format(line, match.Groups["secret"]));
        }
    }
}
