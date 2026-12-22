using System.Text.RegularExpressions;
using ScriptDeepView.Core.Analysis;
using ScriptDeepView.Core.Model;

namespace ScriptDeepView.Analyzers.Rules;

/// <summary>
/// PowerShell : <c>$tableau += …</c> sur un tableau initialisé par <c>@()</c> recrée le tableau
/// à chaque ajout (coût quadratique dans une boucle).
/// </summary>
public sealed partial class PowerShellArrayAppendRule : IRule
{
    public PowerShellArrayAppendRule(RuleDescriptor descriptor)
    {
        Descriptor = descriptor;
        Fingerprint = string.Join('\u001f', descriptor.Id, descriptor.Severity, ArrayInit().ToString(), Append().ToString(), 2);
    }

    public RuleDescriptor Descriptor { get; }

    public string Fingerprint { get; }

    public IEnumerable<Finding> Analyze(ScriptSource source, ICollection<SkippedCheck>? skipped = null)
    {
        var arrays = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match m in ArrayInit().Matches(source.Content))
        {
            arrays.Add(m.Groups["name"].Value);
        }

        if (arrays.Count == 0)
        {
            yield break;
        }

        var reported = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < source.Lines.Count; i++)
        {
            var line = source.Lines[i];
            if (CommentSyntax.IsCommentLine(source.Language, line))
            {
                continue;
            }

            var m = Append().Match(line);
            if (m.Success && arrays.Contains(m.Groups["name"].Value) && reported.Add(m.Groups["name"].Value))
            {
                yield return new Finding(Descriptor.Id, Descriptor.Category, Descriptor.Severity, i + 1, m.Index + 1, line);
            }
        }
    }

    [GeneratedRegex(@"\$(?<name>\w+)\s*=\s*@\(\s*\)", RegexOptions.IgnoreCase)]
    private static partial Regex ArrayInit();

    [GeneratedRegex(@"\$(?<name>\w+)\s*\+=", RegexOptions.IgnoreCase)]
    private static partial Regex Append();
}
