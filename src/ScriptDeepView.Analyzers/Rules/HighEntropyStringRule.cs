using ScriptDeepView.Analyzers.Secrets;
using ScriptDeepView.Core.Analysis;
using ScriptDeepView.Core.Model;

namespace ScriptDeepView.Analyzers.Rules;

/// <summary>Littéral à forte entropie : clé ou jeton probable, même sans nom de variable évocateur.</summary>
public sealed class HighEntropyStringRule : IRule
{
    private const int MaxFindingsPerFile = 10;

    public HighEntropyStringRule(RuleDescriptor descriptor)
    {
        Descriptor = descriptor;
        Fingerprint = string.Join('\u001f', descriptor.Id, descriptor.Severity, HighEntropy.Threshold, HighEntropy.MinLength, 1);
    }

    public RuleDescriptor Descriptor { get; }

    public string Fingerprint { get; }

    public IEnumerable<Finding> Analyze(ScriptSource source, ICollection<SkippedCheck>? skipped = null)
    {
        var count = 0;
        for (var i = 0; i < source.Lines.Count && count < MaxFindingsPerFile; i++)
        {
            var line = source.Lines[i].Length > RegexRule.MaxLineLength ? source.Lines[i][..RegexRule.MaxLineLength] : source.Lines[i];
            foreach (var (start, _) in HighEntropy.FindCandidates(line))
            {
                count++;
                yield return new Finding(Descriptor.Id, Descriptor.Category, Descriptor.Severity, i + 1, start + 1, line);
                break;
            }
        }
    }
}
