using System.Diagnostics;
using ScriptDeepView.Analyzers;
using ScriptDeepView.Application;
using ScriptDeepView.Application.Reporting;
using ScriptDeepView.Cli;
using ScriptDeepView.Core.Discovery;
using ScriptDeepView.Core.Model;
using ScriptDeepView.Storage;
using ScriptDeepView.Storage.Entities;

namespace ScriptDeepView.Tests;

/// <summary>
/// Tests de sécurité du code de ScriptDeepView lui-même : les scripts analysés sont considérés comme hostiles.
/// (Les garde-fous d'archives sont testés dans <see cref="ArchiveTests"/>.)
/// </summary>
public class SecurityTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void ReDoS_pathological_input_is_analysed_in_bounded_time()
    {
        var analyzer = new StaticAnalyzer();
        var hostile = string.Join('\n',
            new string('a', 1_000_000),
            "password=" + new string('"', 50_000),
            "[ " + new string('$', 50_000),
            new string('A', 300_000) + "!",
            string.Concat(Enumerable.Repeat("curl x ", 20_000)));

        foreach (var language in Enum.GetValues<ScriptLanguage>().Where(l => l != ScriptLanguage.Unknown))
        {
            var sw = Stopwatch.StartNew();
            analyzer.Analyze(new ScriptSource("hostile", hostile, language));
            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(10), $"{language} : {sw.Elapsed}");
        }
    }

    [Fact]
    public void Secrets_are_masked_in_stored_snippets()
    {
        var findings = new StaticAnalyzer().Analyze(new ScriptSource("x.py", "api_key = \"sk_live_abcdef123456\"\nk = 'AKIAABCDEFGHIJKLMNOP'", ScriptLanguage.Python));
        Assert.NotEmpty(findings);
        Assert.All(findings, f =>
        {
            Assert.DoesNotContain("abcdef123456", f.Snippet, StringComparison.Ordinal);
            Assert.DoesNotContain("AKIAABCDEFGHIJKLMNOP", f.Snippet, StringComparison.Ordinal);
            Assert.Contains("****", f.Snippet, StringComparison.Ordinal);
        });
    }

    [Fact]
    public void Snippets_are_truncated()
    {
        var findings = new StaticAnalyzer().Analyze(new ScriptSource("x.py", "eval(" + new string('x', 5000) + ")", ScriptLanguage.Python));
        Assert.All(findings, f => Assert.True(f.Snippet.Length <= 160));
    }

    [Theory]
    [InlineData("\u001b[2J\u001b[31mrouge")]
    [InlineData("ligne\rréécrite")]
    [InlineData("abc\u202Eexe.txt")]
    [InlineData("\u0007bip")]
    public void Terminal_control_sequences_from_scripts_are_neutralised(string hostile)
    {
        var safe = ConsoleOutput.Safe(hostile);
        Assert.DoesNotContain(safe, c => char.IsControl(c) || c == '\u202E');
    }

    [Fact]
    public void Json_report_escapes_html_sensitive_characters()
    {
        var scan = new ScanEntity { Id = 1, Roots = "/r", Status = ScanStatus.Completed };
        var file = new ScriptFileEntity
        {
            Path = "/r/</script><script>alert(1)</script>.js",
            Findings = [new FindingEntity { RuleId = "SDV-JS-001", Snippet = "<img src=x onerror=alert(1)>" }],
        };
        var json = ScanReportBuilder.ToJson(ScanReportBuilder.Build(scan, [file], new StaticAnalyzer().Describe));
        Assert.DoesNotContain("<script>", json, StringComparison.Ordinal);
        Assert.DoesNotContain("<img", json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Sql_injection_in_paths_is_stored_verbatim()
    {
        using var dir = new TempDir();
        var name = OperatingSystem.IsWindows() ? "a'; DROP TABLE Scans;--.py" : "a'; DROP TABLE \"Scans\";--.py";
        dir.Write("s/" + name, "eval(x)\n");
        await using var store = await ScanStore.OpenAsync(dir.Combine("scans.db"), Ct);
        var summary = await new ScanService(new StaticAnalyzer()).RunAsync(new ScanRequest(new DiscoveryOptions { Roots = [dir.Combine("s")] }), store, ct: Ct);

        var file = Assert.Single(await store.GetFilesAsync(summary.ScanId, Ct));
        Assert.EndsWith(name, file.Path, StringComparison.Ordinal);
        Assert.Single(await store.ListScansAsync(10, Ct));
    }

    [Fact]
    public async Task Symlinks_are_not_followed_by_default()
    {
        if (OperatingSystem.IsWindows())
        {
            return; // Créer un lien symbolique exige des droits particuliers sous Windows.
        }

        using var outside = new TempDir();
        outside.Write("secret.sh", "echo secret");
        using var dir = new TempDir();
        dir.Write("ok.sh", "echo ok");
        Directory.CreateSymbolicLink(dir.Combine("link"), outside.Path);
        File.CreateSymbolicLink(dir.Combine("file-link.sh"), outside.Combine("secret.sh"));

        var found = new List<string>();
        await foreach (var f in new ScriptDiscovery(new DiscoveryOptions { Roots = [dir.Path] }).DiscoverAsync(Ct))
        {
            found.Add(Path.GetFileName(f.FullPath));
        }

        Assert.Equal(["ok.sh"], found);
    }

    [Fact]
    public void Binary_content_is_rejected_by_decoder()
    {
        Assert.Null(TextDecoder.TryDecode([0x4D, 0x5A, 0x90, 0x00, 0x03]));
        Assert.Equal("é", TextDecoder.TryDecode([0xE9])); // Latin-1 en repli
        Assert.Equal("é", TextDecoder.TryDecode([0xEF, 0xBB, 0xBF, 0xC3, 0xA9]));
    }

    [Fact]
    public async Task Analysed_scripts_are_never_executed_or_modified()
    {
        using var dir = new TempDir();
        var marker = dir.Combine("executed.txt");
        var script = dir.Write("s/run.sh", $"#!/bin/sh\necho pwned > '{marker}'\n");
        var before = File.ReadAllBytes(script);
        await using var store = await ScanStore.OpenAsync(dir.Combine("scans.db"), Ct);

        await new ScanService(new StaticAnalyzer()).RunAsync(new ScanRequest(new DiscoveryOptions { Roots = [dir.Combine("s")] }), store, ct: Ct);

        Assert.False(File.Exists(marker));
        Assert.Equal(before, File.ReadAllBytes(script));
    }
}
