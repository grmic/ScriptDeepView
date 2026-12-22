using Microsoft.EntityFrameworkCore;
using ScriptDeepView.Analyzers;
using ScriptDeepView.Application;
using ScriptDeepView.Application.Reporting;
using ScriptDeepView.Core.Archives;
using ScriptDeepView.Core.Discovery;
using ScriptDeepView.Storage;
using ScriptDeepView.Storage.Entities;

namespace ScriptDeepView.Tests;

public class ScanServiceTests
{
    private static readonly ScanService Service = new(new StaticAnalyzer());

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Task<ScanSummary> Run(ScanStore store, string root, bool force = false, bool archives = false) =>
        Service.RunAsync(
            new ScanRequest(new DiscoveryOptions { Roots = [root], Archives = new ArchiveOptions { Enabled = archives } }, force),
            store,
            ct: Ct);

    [Fact]
    public async Task Stores_scan_files_and_findings()
    {
        using var dir = new TempDir();
        dir.Write("s/a.py", "import os\nos.system('ls ' + d)\n");
        dir.Write("s/b.sh", "#!/bin/bash\necho ok\n");
        await using var store = await ScanStore.OpenAsync(dir.Combine("db/scans.db"), Ct);

        var summary = await Run(store, dir.Combine("s"));

        Assert.Equal(ScanStatus.Completed, summary.Status);
        Assert.Equal(2, summary.Files);
        var files = await store.GetFilesAsync(summary.ScanId, Ct);
        var py = Assert.Single(files, f => f.Path.EndsWith("a.py", StringComparison.Ordinal));
        Assert.Equal(64, py.Sha256.Length);
        Assert.Contains(py.Findings, f => f.RuleId == "SDV-PY-003");
        var scan = await store.GetScanAsync(summary.ScanId, Ct);
        Assert.Equal(ScanStatus.Completed, scan!.Status);
        Assert.Equal(summary.Findings, scan.FindingCount);
    }

    [Fact]
    public async Task Unchanged_content_is_reused_and_changed_content_reanalysed()
    {
        using var dir = new TempDir();
        dir.Write("s/a.py", "eval(x)\n");
        dir.Write("s/b.py", "print(1)\n");
        await using var store = await ScanStore.OpenAsync(dir.Combine("scans.db"), Ct);

        var first = await Run(store, dir.Combine("s"));
        Assert.Equal(0, first.Reused);

        var second = await Run(store, dir.Combine("s"));
        Assert.Equal(2, second.Reused);
        Assert.Equal(first.Findings, second.Findings);

        dir.Write("s/b.py", "exec(y)\n");
        var third = await Run(store, dir.Combine("s"));
        Assert.Equal(1, third.Reused);
        var b = (await store.GetFilesAsync(third.ScanId, Ct)).Single(f => f.Path.EndsWith("b.py", StringComparison.Ordinal));
        Assert.False(b.Reused);
        Assert.Contains(b.Findings, f => f.RuleId == "SDV-PY-001");

        var forced = await Run(store, dir.Combine("s"), force: true);
        Assert.Equal(0, forced.Reused);
    }

    [Fact]
    public async Task Identical_content_at_another_path_is_reused()
    {
        using var dir = new TempDir();
        dir.Write("s/a.py", "eval(x)\n");
        await using var store = await ScanStore.OpenAsync(dir.Combine("scans.db"), Ct);
        await Run(store, dir.Combine("s"));

        dir.Write("t/copy.py", "eval(x)\n");
        var summary = await Run(store, dir.Combine("t"));

        Assert.Equal(1, summary.Reused);
        Assert.Equal(1, summary.Findings);
    }

    [Fact]
    public async Task Scans_inside_archives_only_when_enabled()
    {
        using var dir = new TempDir();
        File.WriteAllBytes(dir.Combine("pkg.zip"), ArchiveTests.Zip(("x.ps1", ArchiveTests.Text("iex $a"))));
        await using var store = await ScanStore.OpenAsync(dir.Combine("scans.db"), Ct);

        var off = await Run(store, dir.Path);
        Assert.Equal(0, off.Files);

        var on = await Run(store, dir.Path, archives: true);
        var file = Assert.Single(await store.GetFilesAsync(on.ScanId, Ct));
        Assert.True(file.InArchive);
        Assert.EndsWith("pkg.zip!/x.ps1", file.Path, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Binary_files_are_ignored()
    {
        using var dir = new TempDir();
        File.WriteAllBytes(dir.Combine("tool"), [0x7F, 0x45, 0x4C, 0x46, 0, 0, 1, 2]);
        await using var store = await ScanStore.OpenAsync(dir.Combine("scans.db"), Ct);

        Assert.Equal(0, (await Run(store, dir.Path)).Files);
    }

    [Fact]
    public async Task Cancellation_marks_scan_cancelled()
    {
        using var dir = new TempDir();
        for (var i = 0; i < 200; i++)
        {
            dir.Write($"s/{i}.py", $"x = {i}\n");
        }

        await using var store = await ScanStore.OpenAsync(dir.Combine("scans.db"), Ct);
        using var cts = new CancellationTokenSource();
        var cancelOnFirstFile = new SyncProgress(_ => cts.Cancel());

        var summary = await Service.RunAsync(new ScanRequest(new DiscoveryOptions { Roots = [dir.Combine("s")] }, MaxParallelism: 1), store, cancelOnFirstFile, cts.Token);

        Assert.Equal(ScanStatus.Cancelled, summary.Status);
        Assert.Equal(ScanStatus.Cancelled, (await store.GetScanAsync(summary.ScanId, Ct))!.Status);
        Assert.True(summary.Files < 200);
    }

    private sealed class SyncProgress(Action<ScanProgress> action) : IProgress<ScanProgress>
    {
        public void Report(ScanProgress value) => action(value);
    }

    [Fact]
    public async Task Delete_removes_files_and_findings()
    {
        using var dir = new TempDir();
        dir.Write("s/a.py", "eval(x)\n");
        await using var store = await ScanStore.OpenAsync(dir.Combine("scans.db"), Ct);
        var summary = await Run(store, dir.Combine("s"));

        Assert.True(await store.DeleteScanAsync(summary.ScanId, Ct));
        Assert.Equal(0, await store.Context.ScriptFiles.CountAsync(Ct));
        Assert.Equal(0, await store.Context.Findings.CountAsync(Ct));
        Assert.False(await store.DeleteScanAsync(summary.ScanId, Ct));
    }

    [Fact]
    public async Task Report_contains_localised_rule_texts()
    {
        using var dir = new TempDir();
        dir.Write("s/a.py", "eval(x)\n");
        await using var store = await ScanStore.OpenAsync(dir.Combine("scans.db"), Ct);
        var summary = await Run(store, dir.Combine("s"));

        var report = await ScanReportBuilder.BuildAsync(store, summary.ScanId, ((StaticAnalyzer)Service.Analyzer).Describe, ct: Ct);
        var finding = Assert.Single(Assert.Single(report!.Files).Findings);
        Assert.Equal("SDV-PY-001", finding.RuleId);
        Assert.Equal(((StaticAnalyzer)Service.Analyzer).Describe("SDV-PY-001")!.Title, finding.Title);
        Assert.NotEqual("SDV-PY-001", finding.Title);
        Assert.Contains("\"ruleId\": \"SDV-PY-001\"", ScanReportBuilder.ToJson(report), StringComparison.Ordinal);
    }
}
