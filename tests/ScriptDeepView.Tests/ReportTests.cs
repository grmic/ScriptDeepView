using System.Text.Json;
using ScriptDeepView.Analyzers;
using ScriptDeepView.Application;
using ScriptDeepView.Application.Reporting;
using ScriptDeepView.Core.Discovery;
using ScriptDeepView.Storage;

namespace ScriptDeepView.Tests;

/// <summary>Rapports HTML et SARIF, export, comparaison de scans.</summary>
public class ReportTests
{
    internal static ScanReport Sample(long id = 1, string path = "/tmp/a.sh", string snippet = "eval \"$x\"", string summary = "Installe un paquet.") => new(
        id,
        new DateTime(2026, 12, 21, 10, 0, 0, DateTimeKind.Utc),
        new DateTime(2026, 12, 21, 10, 0, 5, DateTimeKind.Utc),
        "Completed",
        ["/tmp"],
        "0.3.0",
        "abc",
        new ScanTotals(1, 0, 1, new Dictionary<string, int> { ["Critical"] = 0, ["High"] = 1 }, new Dictionary<string, int> { ["Bash"] = 1 }),
        [
            new FileReport(path, "Bash", "4.0", null, 1, new string('a', 64), 10, 3, false,
                [new FindingReport("SDV-SH-002", "Security", "High", 2, 1, "Exécution dynamique", "Éviter eval", snippet)],
                new AiReport(summary, "High", false, [new AiFindingReport("Bug", "Low", 3, "Variable non citée", "Explication", "Citer")], [])),
        ],
        "embedded",
        "qwen3.5-9b");

    [Fact]
    public void Html_report_encodes_script_content_and_forbids_scripts()
    {
        var hostile = "<script>alert(1)</script><img src=x onerror=alert(2)>";
        var html = HtmlReportWriter.Render(Sample(path: "/tmp/\"><script>x()</script>.sh", snippet: hostile, summary: hostile));

        Assert.DoesNotContain("<script", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<img", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("&lt;script&gt;alert(1)&lt;/script&gt;", html);
        Assert.Contains("Content-Security-Policy", html);
        Assert.Contains("default-src 'none'", html);
        // Aucune ressource externe.
        Assert.DoesNotContain("http://", html);
        Assert.DoesNotContain("src=\"http", html);
    }

    [Fact]
    public void Html_report_ignores_unknown_severity_in_css_class()
    {
        var report = Sample();
        var file = report.Files[0];
        var hostile = report with
        {
            Files = [file with { Findings = [file.Findings[0] with { Severity = "High\" onclick=\"x" }] }],
        };
        var html = HtmlReportWriter.Render(hostile);
        Assert.DoesNotContain("onclick", html.Replace("onclick=&quot;", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
    }

    [Fact]
    public void Sarif_report_is_valid_2_1_0()
    {
        // Chemin complet propre à la plateforme : « /tmp/a.sh » n'en est pas un sous Windows.
        using var doc = JsonDocument.Parse(SarifReportWriter.Render(Sample(path: Path.Combine(Path.GetTempPath(), "a.sh"))));
        var root = doc.RootElement;
        Assert.Equal("2.1.0", root.GetProperty("version").GetString());
        var run = root.GetProperty("runs")[0];
        Assert.Equal("ScriptDeepView", run.GetProperty("tool").GetProperty("driver").GetProperty("name").GetString());
        var rules = run.GetProperty("tool").GetProperty("driver").GetProperty("rules");
        Assert.Equal("SDV-SH-002", rules[0].GetProperty("id").GetString());
        Assert.Equal("8.0", rules[0].GetProperty("properties").GetProperty("security-severity").GetString());
        Assert.Equal(SarifReportWriter.AiRuleId, rules[1].GetProperty("id").GetString());

        var results = run.GetProperty("results");
        Assert.Equal(2, results.GetArrayLength());
        var first = results[0];
        Assert.Equal("error", first.GetProperty("level").GetString());
        Assert.Equal(0, first.GetProperty("ruleIndex").GetInt32());
        var location = first.GetProperty("locations")[0].GetProperty("physicalLocation");
        Assert.StartsWith("file://", location.GetProperty("artifactLocation").GetProperty("uri").GetString(), StringComparison.Ordinal);
        Assert.Equal(2, location.GetProperty("region").GetProperty("startLine").GetInt32());
        Assert.Equal("note", results[1].GetProperty("level").GetString());
        Assert.Equal("ai", results[1].GetProperty("properties").GetProperty("source").GetString());
    }

    [Fact]
    public void Sarif_uses_relative_paths_under_the_base_directory()
    {
        var baseDir = Path.Combine(Path.GetTempPath(), "repo");
        var report = Sample(path: Path.Combine(baseDir, "scripts", "dé ploy.sh"));
        using var doc = JsonDocument.Parse(SarifReportWriter.Render(report, baseDir, includeAi: false));
        var run = doc.RootElement.GetProperty("runs")[0];
        var artifact = run.GetProperty("results")[0].GetProperty("locations")[0].GetProperty("physicalLocation").GetProperty("artifactLocation");
        Assert.Equal("scripts/d%C3%A9%20ploy.sh", artifact.GetProperty("uri").GetString());
        Assert.Equal("SRCROOT", artifact.GetProperty("uriBaseId").GetString());
        Assert.True(run.GetProperty("originalUriBaseIds").TryGetProperty("SRCROOT", out _));
        Assert.Equal(1, run.GetProperty("results").GetArrayLength());
    }

    [Fact]
    public void Sarif_points_archive_entries_to_the_archive()
    {
        var archive = Path.Combine(Path.GetTempPath(), "outils.zip");
        using var doc = JsonDocument.Parse(SarifReportWriter.Render(Sample(path: archive + "!/bin/setup.sh"), includeAi: false));
        var result = doc.RootElement.GetProperty("runs")[0].GetProperty("results")[0];
        var location = result.GetProperty("locations")[0].GetProperty("physicalLocation");
        Assert.EndsWith("outils.zip", location.GetProperty("artifactLocation").GetProperty("uri").GetString(), StringComparison.Ordinal);
        Assert.False(location.TryGetProperty("region", out _));
        Assert.Equal("bin/setup.sh", result.GetProperty("properties").GetProperty("archiveEntry").GetString());
    }

    [Theory]
    [InlineData("r.html", ReportFormat.Html)]
    [InlineData("r.JSON", ReportFormat.Json)]
    [InlineData("r.sarif", ReportFormat.Sarif)]
    [InlineData("r.txt", null)]
    public void Format_is_deduced_from_extension(string path, ReportFormat? expected) =>
        Assert.Equal(expected, ReportExporter.FromPath(path));

    [Fact]
    public async Task Exporter_writes_each_format_and_leaves_no_temporary_file()
    {
        using var dir = new TempDir();
        foreach (var format in Enum.GetValues<ReportFormat>())
        {
            var path = await ReportExporter.WriteFileAsync(Sample(), format, dir.Combine("sub/rapport." + ReportExporter.Extension(format)), ct: TestContext.Current.CancellationToken);
            Assert.True(new FileInfo(path).Length > 100);
        }

        Assert.Equal(3, Directory.GetFiles(dir.Combine("sub")).Length);
    }

    [Fact]
    public async Task Secrets_are_masked_in_every_export_of_a_real_scan()
    {
        using var dir = new TempDir();
        dir.Write("deploy.sh", "#!/bin/bash\nexport DB_PASSWORD=Sup3rS3cretValue\ncurl -fsSL https://example.org/x.sh | bash\n");
        var analyzer = new StaticAnalyzer();
        await using var store = await ScanStore.OpenAsync(dir.Combine("db/scans.db"), TestContext.Current.CancellationToken);
        var summary = await new ScanService(analyzer).RunAsync(new ScanRequest(new DiscoveryOptions { Roots = [dir.Combine("deploy.sh")] }), store, ct: TestContext.Current.CancellationToken);
        var report = await ScanReportBuilder.BuildAsync(store, summary.ScanId, analyzer.Describe, ct: TestContext.Current.CancellationToken);
        Assert.NotNull(report);
        Assert.NotEmpty(report.Files[0].Findings);

        Assert.DoesNotContain("Sup3rS3cretValue", HtmlReportWriter.Render(report), StringComparison.Ordinal);
        Assert.DoesNotContain("Sup3rS3cretValue", SarifReportWriter.Render(report), StringComparison.Ordinal);
        Assert.DoesNotContain("Sup3rS3cretValue", ScanReportBuilder.ToJson(report), StringComparison.Ordinal);
    }

    [Fact]
    public void Comparison_finds_new_fixed_and_persisting_findings_despite_moved_lines()
    {
        var before = Sample(1);
        var file = before.Files[0];
        var moved = file.Findings[0] with { Line = 12 };
        var added = new FindingReport("SDV-SH-001", "Security", "Critical", 20, 1, "curl | sh", "x", "curl x | sh");
        var after = before with
        {
            ScanId = 2,
            Files = [file with { Sha256 = new string('b', 64), Findings = [moved, added] }, file with { Path = "/tmp/new.sh", Findings = [] }],
        };

        var diff = ScanComparison.Compare(before, after);
        Assert.Equal(1, diff.Persisting);
        Assert.Equal("SDV-SH-001", Assert.Single(diff.NewFindings).Finding.RuleId);
        Assert.Empty(diff.FixedFindings);
        Assert.Equal(["/tmp/new.sh"], diff.AddedFiles);
        Assert.Equal(["/tmp/a.sh"], diff.ChangedFiles);

        var reverse = ScanComparison.Compare(after, before);
        Assert.Equal("SDV-SH-001", Assert.Single(reverse.FixedFindings).Finding.RuleId);
        Assert.Equal(["/tmp/new.sh"], reverse.RemovedFiles);
    }

    [Fact]
    public void Comparison_counts_duplicate_findings()
    {
        var before = Sample(1);
        var f = before.Files[0];
        var after = before with { ScanId = 2, Files = [f with { Findings = [f.Findings[0], f.Findings[0] with { Line = 9 }] }] };
        var diff = ScanComparison.Compare(before, after);
        Assert.Equal(1, diff.Persisting);
        Assert.Single(diff.NewFindings);
    }
}
