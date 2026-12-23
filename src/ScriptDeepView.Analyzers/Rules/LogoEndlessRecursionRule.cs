using System.Text.RegularExpressions;
using ScriptDeepView.Core.Analysis;
using ScriptDeepView.Core.Model;

namespace ScriptDeepView.Analyzers.Rules;

/// <summary>Logo : procédure qui s'appelle elle-même sans aucune condition d'arrêt. Reconnaît aussi le Logo français (POUR… FIN).</summary>
public sealed partial class LogoEndlessRecursionRule : IRule
{
    public LogoEndlessRecursionRule(RuleDescriptor descriptor)
    {
        Descriptor = descriptor;
        Fingerprint = string.Join('\u001f', descriptor.Id, descriptor.Severity, Header().ToString(), Exit().ToString(), 1);
    }

    public RuleDescriptor Descriptor { get; }

    public string Fingerprint { get; }

    public IEnumerable<Finding> Analyze(ScriptSource source, ICollection<SkippedCheck>? skipped = null)
    {
        string? name = null;
        var call = -1;
        var column = 0;
        var exits = false;
        for (var i = 0; i < source.Lines.Count; i++)
        {
            var line = source.Lines[i];
            var comment = line.IndexOf(';', StringComparison.Ordinal);
            var code = comment >= 0 ? line[..comment] : line;
            if (Header().Match(code) is { Success: true } header)
            {
                name = header.Groups["name"].Value;
                call = -1;
                exits = false;
            }
            else if (name is not null && End().IsMatch(code))
            {
                if (call >= 0 && !exits)
                {
                    yield return new Finding(Descriptor.Id, Descriptor.Category, Descriptor.Severity, call + 1, column, SnippetFormatter.Format(source.Lines[call], null));
                }

                name = null;
            }
            else if (name is not null)
            {
                exits |= Exit().IsMatch(code);
                var words = Word().Matches(code).FirstOrDefault(w => w.Value.Equals(name, StringComparison.OrdinalIgnoreCase));
                if (words is not null && call < 0)
                {
                    call = i;
                    column = words.Index + 1;
                }
            }
        }
    }

    [GeneratedRegex(@"^\s*(to|pour)\s+(?<name>[^\s:\[\]()""]+)", RegexOptions.IgnoreCase)]
    private static partial Regex Header();

    [GeneratedRegex(@"^\s*(end|fin)\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex End();

    [GeneratedRegex(@"(?<![\w:""])(if\w*|test|stop|output|op|while|until|do\.\w+|for|foreach|case|cond|catch|throw|bye|si\w*|teste|retourne|rends|ret|tantque|jusqu\w*)(?![\w.])", RegexOptions.IgnoreCase)]
    private static partial Regex Exit();

    // Ni « :nom » (valeur) ni « "nom » (mot cité).
    [GeneratedRegex(@"(?<![^\s\[\](])[^\s:\[\]()""]+")]
    private static partial Regex Word();
}
