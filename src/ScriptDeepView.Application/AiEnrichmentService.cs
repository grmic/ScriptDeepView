using ScriptDeepView.Core.Hashing;
using ScriptDeepView.Core.Model;
using ScriptDeepView.Storage;

namespace ScriptDeepView.Application;

/// <summary>Bilan de l'analyse IA d'un scan existant.</summary>
public sealed record AiEnrichmentSummary(long ScanId, int Analyzed, int NewAnalyses, IReadOnlyList<ScanIssue> Issues, double? TokensPerSecond = null);

/// <summary>
/// Ajoute l'analyse IA à un scan déjà enregistré. Le contenu n'étant pas conservé en base, chaque fichier est relu et
/// son SHA-256 comparé à celui du scan : un fichier modifié depuis est ignoré. Les entrées d'archives sont ignorées
/// (relancer un scan avec <c>--ai --archives</c>).
/// </summary>
public static class AiEnrichmentService
{
    public static async Task<AiEnrichmentSummary?> RunAsync(long scanId, ScanStore store, AiScanOptions options, long maxFileSizeBytes = 5 * 1024 * 1024, IProgress<ScanProgress>? progress = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(store);
        var scan = await store.GetScanAsync(scanId, ct).ConfigureAwait(false);
        if (scan is null)
        {
            return null;
        }

        var files = await store.GetFilesAsync(scanId, ct).ConfigureAwait(false);
        var issues = new List<ScanIssue>();
        var enricher = new AiEnricher(options);
        var candidates = new List<AiCandidate>();
        foreach (var f in files.DistinctBy(f => f.Sha256))
        {
            if (f.InArchive)
            {
                issues.Add(new ScanIssue(f.Path, "AiArchiveSkipped"));
                continue;
            }

            byte[] data;
            try
            {
                var info = new FileInfo(f.Path);
                if (!info.Exists || info.Length > maxFileSizeBytes)
                {
                    issues.Add(new ScanIssue(f.Path, "AiSourceChanged"));
                    continue;
                }

                data = await File.ReadAllBytesAsync(f.Path, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                issues.Add(new ScanIssue(f.Path, "Unreadable", ex.Message));
                continue;
            }

            var text = TextDecoder.Decode(data, f.Path)?.Text;
            if (text is null || !string.Equals(FileHasher.Sha256(data), f.Sha256, StringComparison.Ordinal))
            {
                issues.Add(new ScanIssue(f.Path, "AiSourceChanged"));
                continue;
            }

            var findings = f.Findings.Select(x => new Finding(x.RuleId, x.Category, x.Severity, x.Line, x.Column, x.Snippet)).ToList();
            candidates.Add(new AiCandidate(new ScriptSource(f.Path, text, f.Language), f.Sha256, f.LanguageVersion, findings));
        }

        await enricher.ProcessAsync(
            candidates,
            store,
            issues.Add,
            (path, speed) => progress?.Report(new ScanProgress(files.Count, 0, 0, 0, null, enricher.Analyzed, path, speed)),
            ct).ConfigureAwait(false);

        await store.SetScanAiAsync(scanId, enricher.ProviderId, enricher.Model, enricher.Analyzed, CancellationToken.None).ConfigureAwait(false);
        await enricher.SaveBenchmarkAsync(scanId, store, CancellationToken.None).ConfigureAwait(false);
        return new AiEnrichmentSummary(scanId, enricher.Analyzed, enricher.NewAnalyses, issues, enricher.AverageTokensPerSecond);
    }
}
