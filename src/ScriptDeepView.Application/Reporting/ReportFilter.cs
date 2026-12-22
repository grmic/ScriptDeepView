using ScriptDeepView.Core.Model;
using ScriptDeepView.Storage.Entities;

namespace ScriptDeepView.Application.Reporting;

/// <summary>Restreint un rapport : fichiers choisis, faux positifs masqués. Les totaux sont recalculés.</summary>
public static class ReportFilter
{
    /// <param name="report">Rapport complet.</param>
    /// <param name="includeFalsePositives">Conserve les constats que l'utilisateur a marqués « faux positif ».</param>
    /// <param name="paths">Fichiers à garder ; <c>null</c> = tous.</param>
    public static ScanReport Apply(ScanReport report, bool includeFalsePositives = false, IReadOnlySet<string>? paths = null)
    {
        ArgumentNullException.ThrowIfNull(report);
        var hidden = 0;
        var files = new List<FileReport>();
        foreach (var file in report.Files.Where(f => paths is null || paths.Contains(f.Path)))
        {
            if (includeFalsePositives)
            {
                files.Add(file);
                continue;
            }

            var findings = file.Findings.Where(f => !IsFalsePositive(f.UserStatus)).ToList();
            var aiFindings = file.Ai?.Findings.Where(f => !IsFalsePositive(f.UserStatus)).ToList();
            hidden += file.Findings.Count - findings.Count + ((file.Ai?.Findings.Count - aiFindings?.Count) ?? 0);
            files.Add(file with { Findings = findings, Ai = file.Ai is null ? null : file.Ai with { Findings = aiFindings! } });
        }

        return report with
        {
            Files = files,
            Totals = Totals(files),
            HiddenFalsePositives = hidden == 0 ? null : hidden,
            SelectedFrom = paths is null ? report.SelectedFrom : report.Files.Count,
        };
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
