using System.Text.RegularExpressions;
using ScriptDeepView.Core.Analysis;
using ScriptDeepView.Core.Model;

namespace ScriptDeepView.Analyzers.Rules;

/// <summary>
/// Assembleur : un appel suivi immédiatement d'un retour (<c>call x</c> puis <c>ret</c>) peut devenir un simple saut, plus court, plus
/// rapide et sans adresse de retour sur la pile.
/// </summary>
public sealed partial class AssemblyTailCallRule : IRule
{
    private const int MaxFindings = 25;

    public AssemblyTailCallRule(RuleDescriptor descriptor)
    {
        Descriptor = descriptor;
        Fingerprint = string.Join('\u001f', descriptor.Id, descriptor.Severity, Call().ToString(), Return().ToString(), 1);
    }

    public RuleDescriptor Descriptor { get; }

    public string Fingerprint { get; }

    public IEnumerable<Finding> Analyze(ScriptSource source, ICollection<SkippedCheck>? skipped = null)
    {
        var call = -1;
        var column = 0;
        var count = 0;
        for (var i = 0; i < source.Lines.Count && count < MaxFindings; i++)
        {
            var line = source.Lines[i];
            if (line.Length > RegexRule.MaxLineLength || string.IsNullOrWhiteSpace(line) || CommentSyntax.IsCommentLine(source.Language, line))
            {
                continue;
            }

            // Une étiquette avant le retour (« fin: ret ») signifie qu'il sert aussi ailleurs : l'appel reste remplaçable, mais le gain est moindre.
            if (call >= 0 && Return().IsMatch(line))
            {
                count++;
                yield return new Finding(Descriptor.Id, Descriptor.Category, Descriptor.Severity, call + 1, column, SnippetFormatter.Format(source.Lines[call], null));
            }

            var match = Call().Match(line);
            call = match.Success ? i : -1;
            column = match.Success ? match.Groups["op"].Index + 1 : 0;
        }
    }

    // Appel direct et sans condition : « call nz,x » ou « call [bx] » ne se remplacent pas aussi simplement.
    [GeneratedRegex(@"^(?:[\w.$@?]+:?)?\s+(?<op>call|jsr|bsr(\.[bswl])?)\s+(?!far\b|dword\b|(nz|z|nc|c|po|pe|p|m)\s*,)[A-Z_.$@?][\w.$@?]*\s*(;.*)?$", RegexOptions.IgnoreCase)]
    private static partial Regex Call();

    [GeneratedRegex(@"^\s+(ret|rts)\s*(;.*)?$", RegexOptions.IgnoreCase)]
    private static partial Regex Return();
}
