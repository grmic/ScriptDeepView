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
    private readonly int _maxFindings;

    /// <param name="descriptor">Métadonnées.</param>
    /// <param name="pattern">Motif recherché sur chaque ligne.</param>
    /// <param name="ignoreCase">Recherche insensible à la casse.</param>
    /// <param name="excludeLine">Ignore la ligne si ce motif y figure aussi (ex. <c>Loader=SafeLoader</c>).</param>
    /// <param name="skipIfFile">N'applique pas la règle si le fichier contient ce motif (ex. <c>set -e</c>).</param>
    /// <param name="requireFile">N'applique la règle que si le fichier contient ce motif.</param>
    /// <param name="includeComments">Analyse aussi les lignes de commentaire (secrets).</param>
    /// <param name="secret">Le motif détecte un secret : il sert aussi à masquer les extraits de toutes les règles.</param>
    /// <param name="once">Un seul constat par fichier, pour un défaut qui concerne le programme entier.</param>
    public RegexRule(
        RuleDescriptor descriptor,
        string pattern,
        bool ignoreCase = false,
        string? excludeLine = null,
        string? skipIfFile = null,
        string? requireFile = null,
        bool includeComments = false,
        bool secret = false,
        bool once = false)
    {
        Descriptor = descriptor;
        var options = RegexOptions.CultureInvariant | RegexOptions.Compiled | (ignoreCase ? RegexOptions.IgnoreCase : RegexOptions.None);
        _pattern = new Regex(pattern, options, MatchTimeout);
        _excludeLine = excludeLine is null ? null : new Regex(excludeLine, options, MatchTimeout);
        _skipIfFile = skipIfFile is null ? null : new Regex(skipIfFile, options | RegexOptions.Multiline, MatchTimeout);
        _requireFile = requireFile is null ? null : new Regex(requireFile, options | RegexOptions.Multiline, MatchTimeout);
        _maxFindings = once ? 1 : MaxFindingsPerFile;
        IncludeComments = includeComments;
        IsSecret = secret;
        Fingerprint = string.Join('\u001f', descriptor.Id, descriptor.Severity, descriptor.Category, string.Join(',', descriptor.Languages.Order()), pattern, ignoreCase, excludeLine, skipIfFile, requireFile, includeComments, secret) + (once ? "\u001fonce" : string.Empty);
    }

    public RuleDescriptor Descriptor { get; }

    public string Fingerprint { get; }

    public bool IncludeComments { get; }

    public bool IsSecret { get; }

    /// <summary>Motif principal (utilisé pour le masquage des secrets).</summary>
    public Regex Pattern => _pattern;

    public IEnumerable<Finding> Analyze(ScriptSource source, ICollection<SkippedCheck>? skipped = null)
    {
        var budget = new MatchBudget();
        var skip = false;
        var required = true;
        if ((_skipIfFile is not null && !budget.TryRun(_skipIfFile, source.Content, static (r, s) => r.IsMatch(s), out skip))
            || (_requireFile is not null && !budget.TryRun(_requireFile, source.Content, static (r, s) => r.IsMatch(s), out required)))
        {
            skipped?.Add(new SkippedCheck(Descriptor.Id, 0));
            return [];
        }

        return skip || !required ? [] : AnalyzeLines(source, budget, skipped);
    }

    private IEnumerable<Finding> AnalyzeLines(ScriptSource source, MatchBudget budget, ICollection<SkippedCheck>? skipped)
    {
        var count = 0;
        var lines = source.Lines;
        for (var i = 0; i < lines.Count && count < _maxFindings; i++)
        {
            var line = lines[i].Length > MaxLineLength ? lines[i][..MaxLineLength] : lines[i];
            if (!IncludeComments && CommentSyntax.IsCommentLine(source.Language, line))
            {
                continue;
            }

            var excluded = false;
            if (!budget.TryRun(_pattern, line, static (r, s) => r.Match(s), out var match)
                || (match!.Success && _excludeLine is not null && !budget.TryRun(_excludeLine, line, static (r, s) => r.IsMatch(s), out excluded)))
            {
                skipped?.Add(new SkippedCheck(Descriptor.Id, i + 1, budget.Exhausted));
                if (budget.Exhausted)
                {
                    yield break;
                }

                continue;
            }

            if (!match.Success || excluded)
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
