using System.Globalization;
using System.Text.RegularExpressions;
using ScriptDeepView.Core.Analysis;
using ScriptDeepView.Core.Model;

namespace ScriptDeepView.Analyzers.Rules;

/// <summary>BASIC : GOTO, GOSUB, THEN… vers un numéro de ligne qui n'existe pas (« Undefined line number » à l'exécution).</summary>
public sealed partial class BasicMissingLineRule : IRule
{
    private const int MaxFindings = 25;

    public BasicMissingLineRule(RuleDescriptor descriptor)
    {
        Descriptor = descriptor;
        Fingerprint = string.Join('\u001f', descriptor.Id, descriptor.Severity, Jump().ToString(), 1);
    }

    public RuleDescriptor Descriptor { get; }

    public string Fingerprint { get; }

    public IEnumerable<Finding> Analyze(ScriptSource source, ICollection<SkippedCheck>? skipped = null)
    {
        var lines = BasicListing.Read(source);
        var numbers = lines.Select(l => l.Number).ToHashSet();

        // Un extrait, ou un module complété par MERGE ou CHAIN, fait référence à des lignes placées dans un autre fichier.
        if (lines.Count < 2 || lines.Any(l => Merge().IsMatch(l.Code)))
        {
            yield break;
        }

        var count = 0;
        foreach (var line in lines)
        {
            foreach (Match jump in Jump().Matches(line.Code))
            {
                foreach (Capture target in jump.Groups["n"].Captures)
                {
                    var number = int.Parse(target.ValueSpan, CultureInfo.InvariantCulture);
                    var isErrorOff = number == 0 && ErrorHandler().IsMatch(jump.Value);
                    if (!isErrorOff && !numbers.Contains(number) && count++ < MaxFindings)
                    {
                        yield return new Finding(Descriptor.Id, Descriptor.Category, Descriptor.Severity, line.Index + 1, target.Index + 1, SnippetFormatter.Format(source.Lines[line.Index], null));
                    }
                }
            }
        }
    }

    [GeneratedRegex(@"(ON\s*ERROR\s*GO\s*TO|GO\s*TO|GO\s*SUB|THEN|ELSE|RESTORE|RESUME|RETURN|RUN)\s*(?<n>\d{1,5})(?![\d.])(\s*,\s*(?<n>\d{1,5})(?![\d.]))*", RegexOptions.IgnoreCase)]
    private static partial Regex Jump();

    [GeneratedRegex(@"^ON\s*ERROR|^RESUME", RegexOptions.IgnoreCase)]
    private static partial Regex ErrorHandler();

    [GeneratedRegex(@"\b(MERGE|CHAIN)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Merge();
}
