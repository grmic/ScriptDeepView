namespace ScriptDeepView.Application.Reporting;

/// <summary>Constat situé dans un fichier, pour la comparaison de deux scans.</summary>
public sealed record LocatedFinding(string Path, FindingReport Finding);

/// <summary>Différences entre un scan de référence (ancien) et un scan plus récent.</summary>
/// <param name="Baseline">Scan de référence.</param>
/// <param name="Current">Scan comparé.</param>
/// <param name="NewFindings">Constats absents du scan de référence.</param>
/// <param name="FixedFindings">Constats du scan de référence qui ont disparu.</param>
/// <param name="Persisting">Nombre de constats présents dans les deux scans.</param>
/// <param name="AddedFiles">Fichiers présents seulement dans le scan comparé.</param>
/// <param name="RemovedFiles">Fichiers présents seulement dans le scan de référence.</param>
/// <param name="ChangedFiles">Fichiers présents dans les deux scans dont le contenu (SHA-256) a changé.</param>
public sealed record ScanDiff(
    long Baseline,
    long Current,
    IReadOnlyList<LocatedFinding> NewFindings,
    IReadOnlyList<LocatedFinding> FixedFindings,
    int Persisting,
    IReadOnlyList<string> AddedFiles,
    IReadOnlyList<string> RemovedFiles,
    IReadOnlyList<string> ChangedFiles);

/// <summary>
/// Compare deux scans. Un constat est identifié par le fichier, la règle et l'extrait de code (sans les espaces de début
/// et de fin) : il reste « le même » si des lignes ont été ajoutées au-dessus. Les doublons sont comptés.
/// </summary>
public static class ScanComparison
{
    public static ScanDiff Compare(ScanReport baseline, ScanReport current)
    {
        ArgumentNullException.ThrowIfNull(baseline);
        ArgumentNullException.ThrowIfNull(current);
        var comparer = OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;

        var before = Index(baseline, comparer);
        var after = Index(current, comparer);
        var added = new List<LocatedFinding>();
        var persisting = 0;
        foreach (var (key, items) in after)
        {
            var previous = before.TryGetValue(key, out var p) ? p.Count : 0;
            persisting += Math.Min(previous, items.Count);
            added.AddRange(items.Skip(previous));
        }

        var removed = new List<LocatedFinding>();
        foreach (var (key, items) in before)
        {
            var still = after.TryGetValue(key, out var a) ? a.Count : 0;
            removed.AddRange(items.Skip(still));
        }

        var oldFiles = baseline.Files.GroupBy(f => f.Path, comparer).ToDictionary(g => g.Key, g => g.First().Sha256, comparer);
        var newFiles = current.Files.GroupBy(f => f.Path, comparer).ToDictionary(g => g.Key, g => g.First().Sha256, comparer);

        return new ScanDiff(
            baseline.ScanId,
            current.ScanId,
            Sort(added),
            Sort(removed),
            persisting,
            [.. newFiles.Keys.Where(k => !oldFiles.ContainsKey(k)).Order(comparer)],
            [.. oldFiles.Keys.Where(k => !newFiles.ContainsKey(k)).Order(comparer)],
            [.. newFiles.Where(kv => oldFiles.TryGetValue(kv.Key, out var sha) && !string.Equals(sha, kv.Value, StringComparison.Ordinal)).Select(kv => kv.Key).Order(comparer)]);
    }

    private static Dictionary<(string Path, string Rule, string Snippet), List<LocatedFinding>> Index(ScanReport report, StringComparer pathComparer)
    {
        var result = new Dictionary<(string, string, string), List<LocatedFinding>>(new KeyComparer(pathComparer));
        foreach (var file in report.Files)
        {
            foreach (var f in file.Findings.OrderBy(f => f.Line))
            {
                var key = (file.Path, f.RuleId, f.Snippet.Trim());
                if (!result.TryGetValue(key, out var list))
                {
                    result[key] = list = [];
                }

                list.Add(new LocatedFinding(file.Path, f));
            }
        }

        return result;
    }

    private static List<LocatedFinding> Sort(List<LocatedFinding> items) =>
        [.. items.OrderByDescending(i => Enum.TryParse<Core.Model.Severity>(i.Finding.Severity, out var s) ? (int)s : 0)
            .ThenBy(i => i.Path, StringComparer.Ordinal)
            .ThenBy(i => i.Finding.Line)];

    private sealed class KeyComparer(StringComparer path) : IEqualityComparer<(string Path, string Rule, string Snippet)>
    {
        public bool Equals((string Path, string Rule, string Snippet) x, (string Path, string Rule, string Snippet) y) =>
            path.Equals(x.Path, y.Path) && string.Equals(x.Rule, y.Rule, StringComparison.Ordinal) && string.Equals(x.Snippet, y.Snippet, StringComparison.Ordinal);

        public int GetHashCode((string Path, string Rule, string Snippet) obj) =>
            HashCode.Combine(path.GetHashCode(obj.Path), StringComparer.Ordinal.GetHashCode(obj.Rule), StringComparer.Ordinal.GetHashCode(obj.Snippet));
    }
}
