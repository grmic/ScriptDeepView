using ScriptDeepView.Core.Analysis;
using ScriptDeepView.Core.Model;
using ScriptDeepView.Core.Signatures;

namespace ScriptDeepView.Analyzers.Rules;

/// <summary>
/// PowerShell : signature numérique qui ne correspond plus au contenu. Un script non signé, ou signé par un éditeur que cet
/// ordinateur ne connaît pas, n'est pas signalé : ce n'est pas un défaut du script.
/// </summary>
public sealed class PowerShellSignatureRule : IRule
{
    public PowerShellSignatureRule(RuleDescriptor descriptor)
    {
        Descriptor = descriptor;
        Fingerprint = string.Join('\u001f', descriptor.Id, descriptor.Severity, "signature", 1);
    }

    public RuleDescriptor Descriptor { get; }

    public string Fingerprint { get; }

    public IEnumerable<Finding> Analyze(ScriptSource source, ICollection<SkippedCheck>? skipped = null)
    {
        if (source.Signature is not { IsBroken: true } || SignatureBlock.Find(source.Content) is not { } block)
        {
            return [];
        }

        var line = source.Content.AsSpan(0, block.Start).Count('\n') + 1;
        // « … » : l'avis de l'utilisateur ne vaut que pour ce contenu exact (FindingKey), pas pour une modification ultérieure.
        return [new Finding(Descriptor.Id, Descriptor.Category, Descriptor.Severity, line, 1, "# SIG # Begin signature block …")];
    }
}
