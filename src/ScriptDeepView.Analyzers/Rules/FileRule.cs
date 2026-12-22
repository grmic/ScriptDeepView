using System.Text.RegularExpressions;
using ScriptDeepView.Core.Analysis;
using ScriptDeepView.Core.Model;

namespace ScriptDeepView.Analyzers.Rules;

/// <summary>
/// Règle portant sur le fichier entier : signale l'absence d'un motif attendu
/// (ex. <c>set -e</c> en Bash, <c>use strict</c> en Perl) dans un script d'une taille minimale.
/// </summary>
public sealed class MissingPatternRule : IRule
{
    private readonly Regex _expected;
    private readonly int _minLines;

    public MissingPatternRule(RuleDescriptor descriptor, string expectedPattern, int minLines = 5, bool ignoreCase = false)
    {
        Descriptor = descriptor;
        _expected = new Regex(
            expectedPattern,
            RegexOptions.Multiline | RegexOptions.CultureInvariant | RegexOptions.Compiled | (ignoreCase ? RegexOptions.IgnoreCase : RegexOptions.None),
            TimeSpan.FromMilliseconds(500));
        _minLines = minLines;
        Fingerprint = string.Join('\u001f', descriptor.Id, descriptor.Severity, descriptor.Category, string.Join(',', descriptor.Languages.Order()), expectedPattern, minLines, ignoreCase);
    }

    public RuleDescriptor Descriptor { get; }

    public string Fingerprint { get; }

    public IEnumerable<Finding> Analyze(ScriptSource source, ICollection<SkippedCheck>? skipped = null)
    {
        if (source.Lines.Count(l => !string.IsNullOrWhiteSpace(l)) < _minLines)
        {
            return [];
        }

        if (!new MatchBudget().TryRun(_expected, source.Content, static (r, s) => r.IsMatch(s), out var found))
        {
            skipped?.Add(new SkippedCheck(Descriptor.Id, 0));
            return [];
        }

        if (found)
        {
            return [];
        }

        return [new Finding(Descriptor.Id, Descriptor.Category, Descriptor.Severity, 0, 0, string.Empty)];
    }
}
