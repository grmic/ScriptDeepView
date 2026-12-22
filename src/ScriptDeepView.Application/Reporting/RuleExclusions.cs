using ScriptDeepView.Core.Archives;
using ScriptDeepView.Storage.Entities;

namespace ScriptDeepView.Application.Reporting;

/// <summary>
/// Règles ignorées par l'utilisateur pour un fichier ou un dossier. Appliquées à l'affichage et dans les rapports, jamais pendant
/// l'analyse : les constats restent en base, et retirer une exclusion les fait réapparaître sans nouveau scan.
/// </summary>
public sealed class RuleExclusions(IEnumerable<RuleExclusionEntity> exclusions)
{
    private static readonly StringComparison PathComparison = OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

    // Chemin le plus précis d'abord : c'est son motif qui est affiché.
    private readonly ILookup<string, RuleExclusionEntity> _byRule = exclusions.OrderByDescending(e => e.Path.Length).ToLookup(e => e.RuleId, StringComparer.OrdinalIgnoreCase);

    public bool IsEmpty => _byRule.Count == 0;

    /// <summary>Exclusion qui s'applique à cette règle dans ce fichier, ou <c>null</c>.</summary>
    public RuleExclusionEntity? Find(string path, string ruleId) =>
        _byRule[ruleId].FirstOrDefault(e => e.IsFolder ? IsUnder(path, e.Path) : string.Equals(path, e.Path, PathComparison));

    /// <summary>Vrai si <paramref name="path"/> est dans ce dossier (sous-dossiers compris) ou dans cette archive.</summary>
    internal static bool IsUnder(string path, string folder)
    {
        if (folder.Length == 0 || path.Length <= folder.Length || !path.StartsWith(folder, PathComparison))
        {
            return false;
        }

        return folder[^1] is '/' or '\\'
            || path[folder.Length] is '/' or '\\'
            || path.AsSpan(folder.Length).StartsWith(ArchiveExplorer.Separator, StringComparison.Ordinal);
    }

    /// <summary>
    /// Dossiers (et archives) proposés pour ignorer une règle, du plus proche du fichier à l'emplacement scanné. Hors des emplacements
    /// donnés, seul le dossier du fichier est proposé.
    /// </summary>
    public static IReadOnlyList<string> Folders(string path, IReadOnlyList<string> roots)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(roots);
        var result = new List<string>();
        var limit = roots.Where(r => IsUnder(path, r)).OrderBy(r => r.Length).FirstOrDefault();
        for (var current = Parent(path); current is not null; current = Parent(current))
        {
            if (limit is not null && current.Length < TrimEnd(limit).Length)
            {
                break;
            }

            result.Add(current);
            if (limit is null)
            {
                break;
            }
        }

        return result;
    }

    private static string? Parent(string path)
    {
        var unix = path.StartsWith('/');
        var cut = unix ? path.LastIndexOf('/') : path.LastIndexOfAny(['/', '\\']);
        if (cut < 0 || cut == path.Length - 1)
        {
            return null;
        }

        if (cut == 0)
        {
            return "/";
        }

        // archive.zip!/script.sh : le « dossier » suivant est l'archive elle-même.
        var parent = path[cut] == '/' && path[cut - 1] == '!' ? path[..(cut - 1)] : path[..cut];
        return parent.Length == 2 && parent[1] == ':' ? parent + "\\" : parent;
    }

    private static string TrimEnd(string folder) => folder.Length > 1 ? folder.TrimEnd('/', '\\') : folder;
}
