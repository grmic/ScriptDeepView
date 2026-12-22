using ScriptDeepView.Core.Model;
using ScriptDeepView.Storage.Entities;

namespace ScriptDeepView.Application.Reporting;

/// <summary>Restreint un rapport : fichiers choisis, faux positifs masqués. Les totaux sont recalculés.</summary>
public static class ReportFilter
{
    /// <param name="report">Rapport complet.</param>
    /// <param name="includeFalsePositives">Conserve les constats écartés par l'utilisateur : « faux positif » ou règle ignorée.</param>
    /// <param name="paths">Fichiers à garder ; <c>null</c> = tous.</param>
    /// <param name="findingKeys">Constats à garder dans ces fichiers (<see cref="FindingKey"/>) ; <c>null</c> = tous.</param>
    public static ScanReport Apply(ScanReport report, bool includeFalsePositives = false, IReadOnlySet<string>? paths = null, IReadOnlySet<string>? findingKeys = null)
    {
        ArgumentNullException.ThrowIfNull(report);
        var hidden = 0;
        var excluded = 0;
        var omitted = 0;
        var files = new List<FileReport>();
        foreach (var file in report.Files.Where(f => paths is null || paths.Contains(f.Path)))
        {
            var findings = file.Findings.Where(f => Keep(f.Key, f.UserStatus, f.ExclusionReason)).ToList();
            var aiFindings = file.Ai?.Findings.Where(f => Keep(f.Key, f.UserStatus)).ToList();
            files.Add(file with { Findings = findings, Ai = file.Ai is null ? null : file.Ai with { Findings = aiFindings! } });
        }

        return report with
        {
            Files = files,
            Totals = Totals(files),
            HiddenFalsePositives = hidden == 0 ? null : hidden,
            HiddenExclusions = excluded == 0 ? null : excluded,
            OmittedFindings = omitted == 0 ? null : omitted,
            SelectedFrom = paths is null ? report.SelectedFrom : report.Files.Count,
        };

        bool Keep(string? key, string? status, string? exclusion = null)
        {
            if (!includeFalsePositives && IsFalsePositive(status))
            {
                hidden++;
                return false;
            }

            if (!includeFalsePositives && exclusion is not null)
            {
                excluded++;
                return false;
            }

            if (findingKeys is not null && (key is null || !findingKeys.Contains(key)))
            {
                omitted++;
                return false;
            }

            return true;
        }
    }

    /// <summary>Ne garde que les constats d'au moins cette gravité.</summary>
    internal static ScanReport AtLeast(ScanReport report, Severity minimum)
    {
        if (minimum == Severity.Info)
        {
            return report;
        }

        var files = report.Files.Select(f => f with
        {
            Findings = [.. f.Findings.Where(x => Enum.Parse<Severity>(x.Severity) >= minimum)],
            Ai = f.Ai is null ? null : f.Ai with { Findings = [.. f.Ai.Findings.Where(x => Enum.Parse<Severity>(x.Severity) >= minimum)] },
        }).ToList();
        return report with { Files = files, Totals = Totals(files) };
    }

    public static bool IsFalsePositive(string? status) => status == nameof(FindingStatus.FalsePositive);

    internal static ScanTotals Totals(IReadOnlyList<FileReport> files)
    {
        var all = files.SelectMany(f => f.Findings).ToList();
        return new ScanTotals(
            files.Count,
            files.Count(f => f.Reused),
            all.Count,
            Enum.GetValues<Severity>().Reverse().ToDictionary(s => s.ToString(), s => all.Count(x => x.Severity == s.ToString())),
            files.GroupBy(f => f.Language).OrderByDescending(g => g.Count()).ToDictionary(g => g.Key, g => g.Count()));
    }
}
