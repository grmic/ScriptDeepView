using System.Diagnostics;
using System.Text.RegularExpressions;
using ScriptDeepView.Analyzers;
using ScriptDeepView.Analyzers.Rules;
using ScriptDeepView.Application;
using ScriptDeepView.Core.Analysis;
using ScriptDeepView.Core.Discovery;
using ScriptDeepView.Core.Model;
using ScriptDeepView.Storage;

namespace ScriptDeepView.Tests;

/// <summary>Délai des règles : une lenteur passagère ne fait pas perdre un constat, une expression sans fin est abandonnée et signalée.</summary>
public class RuleTimeoutTests
{
    /// <summary>Ligne dont l'examen par <see cref="Slow"/> est exponentiel.</summary>
    private static readonly string Hostile = new string('a', 60) + "!";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static RuleDescriptor Descriptor(string id) => new(
        id,
        FindingCategory.Security,
        Severity.High,
        new HashSet<ScriptLanguage>(),
        new Dictionary<string, string> { ["fr"] = "t" },
        new Dictionary<string, string> { ["fr"] = "f" });

    private static RegexRule Slow() => new(Descriptor("SDV-T-1"), "^(a|aa)+$");

    [Fact]
    public void A_passing_slowdown_is_retried()
    {
        var budget = new MatchBudget();
        var calls = 0;
        Assert.True(budget.TryRun(new Regex("a"), "a", (r, s) => ++calls < MatchBudget.Attempts ? throw new RegexMatchTimeoutException() : r.IsMatch(s), out var found));
        Assert.True(found);
        Assert.False(budget.Exhausted);
    }

    [Fact]
    public void Security_endless_lines_are_reported_and_bounded_while_other_lines_are_still_checked()
    {
        var skipped = new List<SkippedCheck>();
        var findings = Slow().Analyze(new ScriptSource("x.sh", $"{Hostile}\naaa\n", ScriptLanguage.Bash), skipped).ToList();
        Assert.Equal(2, Assert.Single(findings).Line);
        Assert.Equal([new SkippedCheck("SDV-T-1", 1)], skipped);

        skipped.Clear();
        var sw = Stopwatch.StartNew();
        var many = string.Join('\n', Enumerable.Repeat(Hostile, 500));
        Assert.Empty(Slow().Analyze(new ScriptSource("x.sh", many, ScriptLanguage.Bash), skipped));
        Assert.Equal(MatchBudget.MaxAbandoned, skipped.Count);
        Assert.Equal(new SkippedCheck("SDV-T-1", 3, AndAfter: true), skipped[^1]);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(20), sw.Elapsed.ToString());
    }

    [Fact]
    public async Task An_incomplete_check_is_shown_and_never_reused()
    {
        using var dir = new TempDir();
        dir.Write("s/lent.sh", $"#!/bin/bash\n{Hostile}\n");
        dir.Write("s/normal.sh", "#!/bin/bash\naaa\n");
        await using var store = await ScanStore.OpenAsync(dir.Combine("scans.db"), Ct);
        var service = new ScanService(new StaticAnalyzer([Slow()]));
        var request = new ScanRequest(new DiscoveryOptions { Roots = [new ScanRoot(dir.Combine("s"))] });
        for (var i = 0; i < 2; i++)
        {
            var summary = await service.RunAsync(request, store, ct: Ct);
            var issue = Assert.Single(summary.Issues);
            Assert.Equal(("RuleTimeout", "SDV-T-1:2"), (issue.Kind, issue.Detail));
            Assert.EndsWith("lent.sh", issue.Path, StringComparison.Ordinal);
            // Seul le fichier entièrement contrôlé est repris au second scan.
            Assert.Equal(i, summary.Reused);
        }
    }
}
