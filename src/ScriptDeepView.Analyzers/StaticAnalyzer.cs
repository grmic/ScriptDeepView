using System.Security.Cryptography;
using System.Text;
using ScriptDeepView.Analyzers.Loading;
using ScriptDeepView.Analyzers.Rules;
using ScriptDeepView.Analyzers.Secrets;
using ScriptDeepView.Core.Analysis;
using ScriptDeepView.Core.Model;

namespace ScriptDeepView.Analyzers;

/// <summary>
/// Applique les règles pertinentes au langage du script, puis masque les secrets et tronque les extraits.
/// Sans état, utilisable en parallèle.
/// </summary>
public sealed class StaticAnalyzer : IScriptAnalyzer
{
    /// <summary>
    /// Révision du moteur, à augmenter quand les mêmes règles peuvent donner d'autres résultats : les fichiers déjà connus sont réanalysés.
    /// 2 : une ligne n'est plus ignorée quand la machine est chargée.
    /// </summary>
    private const string EngineRevision = "2";

    private readonly SecretMasker _masker;
    private readonly Dictionary<string, RuleDescriptor> _byId;

    /// <summary>Analyseur avec les seules règles livrées (lève une exception si elles sont invalides).</summary>
    public StaticAnalyzer()
        : this(RequireValid(RuleLoader.LoadBuiltIn()).Rules)
    {
    }

    public StaticAnalyzer(IReadOnlyList<IRule> rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        var duplicate = rules.GroupBy(r => r.Descriptor.Id).FirstOrDefault(g => g.Count() > 1);
        if (duplicate is not null)
        {
            throw new ArgumentException($"Identifiant de règle en double : {duplicate.Key}", nameof(rules));
        }

        Rules = rules;
        _byId = rules.ToDictionary(r => r.Descriptor.Id, r => r.Descriptor, StringComparer.Ordinal);
        _masker = new SecretMasker(rules.OfType<RegexRule>().Where(r => r.IsSecret).Select(r => r.Pattern));
        var fingerprint = EngineRevision + '\n' + string.Join('\n', rules.OrderBy(r => r.Descriptor.Id, StringComparer.Ordinal).Select(r => r.Fingerprint));
        RulesetVersion = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(fingerprint)))[..16];
    }

    public string RulesetVersion { get; }

    public IReadOnlyList<IRule> Rules { get; }

    /// <summary>Masqueur construit à partir des règles de secrets.</summary>
    public SecretMasker Masker => _masker;

    /// <summary>Métadonnées d'une règle par identifiant, ou <c>null</c> si elle n'existe pas (ou plus).</summary>
    public RuleDescriptor? Describe(string ruleId) => _byId.GetValueOrDefault(ruleId);

    public IReadOnlyList<Finding> Analyze(ScriptSource source, ICollection<SkippedCheck>? skipped = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (source.Language == ScriptLanguage.Unknown)
        {
            return [];
        }

        var findings = new List<Finding>();
        foreach (var rule in Rules.Where(r => r.Descriptor.AppliesTo(source.Language)))
        {
            foreach (var f in rule.Analyze(source, skipped))
            {
                findings.Add(f.Snippet.Length == 0 ? f : f with { Snippet = SnippetFormatter.Truncate(_masker.Mask(f.Snippet)) });
            }
        }

        findings.Sort(static (a, b) => a.Line != b.Line ? a.Line.CompareTo(b.Line) : b.Severity.CompareTo(a.Severity));
        return findings;
    }

    private static RuleSet RequireValid(RuleSet set) =>
        set.IsValid ? set : throw new InvalidOperationException("Règles livrées invalides :\n" + string.Join('\n', set.Errors));
}
