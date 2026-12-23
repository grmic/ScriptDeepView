using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using ScriptDeepView.AI.Analysis;
using ScriptDeepView.Application.Reporting;
using ScriptDeepView.Core.Model;
using ScriptDeepView.Core.Signatures;
using ScriptDeepView.Storage;
using ScriptDeepView.Storage.Entities;

namespace ScriptDeepView.Application;

/// <summary>Avis de l'utilisateur retenus pour un script.</summary>
/// <param name="Examples">Avis sur des constats semblables, à donner au modèle.</param>
/// <param name="HasOpenFindings">Au moins un constat du script n'a pas encore d'avis : c'est lui que les exemples éclairent.</param>
/// <param name="Key">Empreinte des avis qui portent sur les règles ; <c>null</c> s'il n'y en a pas.</param>
public sealed record ReviewSelection(IReadOnlyList<ReviewExample> Examples, bool HasOpenFindings, string? Key)
{
    /// <summary>Une analyse faite avec d'autres avis (ou sans) est à refaire. Si tout est déjà jugé par l'utilisateur, elle n'apprendrait rien.</summary>
    public bool IsStale(string? analysisKey) => HasOpenFindings && Key != analysisKey;
}

/// <summary>
/// Choisit, parmi les constats que l'utilisateur a marqués « positif » ou « faux positif », ceux qui ressemblent aux constats d'un
/// script, pour les donner en exemple à l'IA. L'IA donne alors un avis ; elle ne change ni le statut d'un constat, ni le score.
/// </summary>
public sealed partial class ReviewExamples
{
    /// <summary>Avis les plus récents pris en compte.</summary>
    private const int MaxReviews = 5000;

    private const int MaxFalsePositivesPerRule = 2;
    private const int MaxPositivesPerRule = 1;
    private const int MaxRules = 5;
    private const int MaxRejectedRemarks = 3;

    /// <summary>Part de mots communs à partir de laquelle deux extraits se ressemblent.</summary>
    private const double MinSimilarity = 0.25;

    private readonly ILookup<string, (FindingAnnotationEntity Review, HashSet<string> Words)> _byRule;
    private readonly Dictionary<string, FindingStatus> _status;
    private readonly RuleExclusions _exclusions;

    private ReviewExamples(List<FindingAnnotationEntity> reviews, RuleExclusions exclusions)
    {
        _byRule = reviews.Where(r => r.Example is not null).ToLookup(r => r.RuleId, r => (r, Words(r.Example!)), StringComparer.Ordinal);
        _status = reviews.ToDictionary(r => r.Key, r => r.Status, StringComparer.Ordinal);
        _exclusions = exclusions;
    }

    public static async Task<ReviewExamples> LoadAsync(ScanStore store, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(store);
        var reviews = await store.ListReviewedAsync(MaxReviews, ct).ConfigureAwait(false);
        await CompleteAsync(reviews, store, ct).ConfigureAwait(false);
        return new ReviewExamples(reviews, new RuleExclusions(await store.ListExclusionsAsync(ct).ConfigureAwait(false)));
    }

    /// <summary>Les avis antérieurs à la 0.10.0 n'ont pas gardé le code concerné : il est retrouvé dans les scans encore enregistrés.</summary>
    private static async Task CompleteAsync(List<FindingAnnotationEntity> reviews, ScanStore store, CancellationToken ct)
    {
        foreach (var group in reviews.Where(r => r.Example is null && r.RuleId != SarifReportWriter.AiRuleId).GroupBy(r => r.Path, StringComparer.Ordinal))
        {
            var missing = group.ToDictionary(r => r.Key, StringComparer.Ordinal);
            foreach (var file in await store.GetVersionsAsync(group.Key, 20, ct).ConfigureAwait(false))
            {
                var keys = FindingKey.ForStatic(file.Path, file.Sha256, [.. file.Findings.Select(f => (f.RuleId, f.Line, f.Column, f.Snippet))]);
                foreach (var (finding, key) in file.Findings.Zip(keys))
                {
                    if (missing.Remove(key, out var review))
                    {
                        review.Example = finding.Snippet.Length > ScanStore.MaxExampleLength ? finding.Snippet[..ScanStore.MaxExampleLength] : finding.Snippet;
                        review.Language = file.Language;
                        await store.SetAnnotationExampleAsync(review.Id, review.Example, file.Language, ct).ConfigureAwait(false);
                    }
                }

                if (missing.Count == 0)
                {
                    break;
                }
            }
        }
    }

    public ReviewSelection Select(string path, string sha256, ScriptLanguage language, IReadOnlyList<Finding> findings)
    {
        ArgumentNullException.ThrowIfNull(findings);
        if (_status.Count == 0)
        {
            // Même sans avis, une analyse influencée par des avis retirés depuis est à refaire.
            return new ReviewSelection([], findings.Any(f => f.RuleId != ScriptSignature.RuleId), null);
        }

        var keys = FindingKey.ForStatic(path, sha256, [.. findings.Select(f => (f.RuleId, f.Line, f.Column, f.Snippet))]);
        var open = findings.Zip(keys)
            .Where(p => p.First.RuleId != ScriptSignature.RuleId && !_status.ContainsKey(p.Second) && _exclusions.Find(path, p.First.RuleId) is null)
            .Select(p => p.First)
            .ToList();

        var chosen = new List<FindingAnnotationEntity>();
        foreach (var rule in open.GroupBy(f => f.RuleId, StringComparer.Ordinal).OrderByDescending(g => g.Max(f => f.Severity)).ThenBy(g => g.Key, StringComparer.Ordinal))
        {
            var words = rule.Select(f => Words(f.Snippet)).ToList();
            var similar = _byRule[rule.Key]
                .Select(r => (r.Review, Score: words.Max(w => Similarity(w, r.Words))))
                .Where(r => r.Score >= MinSimilarity)
                .OrderByDescending(r => r.Score)
                .ThenByDescending(r => r.Review.Language == language)
                .ThenByDescending(r => r.Review.UpdatedAtUtc)
                .Select(r => r.Review)
                .DistinctBy(r => (r.Status, r.Example, r.Comment))
                .ToList();
            var selected = similar.Where(r => r.Status == FindingStatus.FalsePositive).Take(MaxFalsePositivesPerRule)
                .Concat(similar.Where(r => r.Status == FindingStatus.Positive).Take(MaxPositivesPerRule))
                .ToList();
            chosen.AddRange(selected);
            if (selected.Count > 0 && chosen.DistinctBy(r => r.RuleId).Count() == MaxRules)
            {
                break;
            }
        }

        // Remarques de l'IA jugées fausses : elles ne suffisent pas à refaire une analyse, sinon chacune relancerait tous les scripts du langage.
        var rejected = _byRule[SarifReportWriter.AiRuleId]
            .Select(r => r.Review)
            .Where(r => r.Status == FindingStatus.FalsePositive && r.Language == language)
            .DistinctBy(r => r.Example, StringComparer.OrdinalIgnoreCase)
            .Take(MaxRejectedRemarks);

        return new ReviewSelection(
            [.. chosen.Select(r => ToExample(r, remark: false)), .. rejected.Select(r => ToExample(r, remark: true))],
            open.Count > 0,
            chosen.Count == 0 ? null : Hash(chosen));
    }

    private static ReviewExample ToExample(FindingAnnotationEntity r, bool remark) => new(r.RuleId, r.Status == FindingStatus.FalsePositive, r.Example!, r.Comment, remark);

    private static string Hash(IEnumerable<FindingAnnotationEntity> reviews) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\u001e', reviews.Select(r => $"{r.Key}\u001f{r.Status}\u001f{r.Comment}").Order(StringComparer.Ordinal)))));

    /// <summary>Mots communs aux deux extraits, rapportés à tous leurs mots. Deux constats sans extrait (fichier entier) se ressemblent.</summary>
    private static double Similarity(HashSet<string> a, HashSet<string> b)
    {
        if (a.Count == 0 && b.Count == 0)
        {
            return 1;
        }

        var common = a.Count(b.Contains);
        return (double)common / (a.Count + b.Count - common);
    }

    private static HashSet<string> Words(string text) => Word().Matches(text).Select(m => m.Value.ToLowerInvariant()).ToHashSet(StringComparer.Ordinal);

    [GeneratedRegex(@"[\p{L}\p{N}_-]+")]
    private static partial Regex Word();
}
