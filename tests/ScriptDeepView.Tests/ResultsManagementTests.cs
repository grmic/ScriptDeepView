using System.IO.Compression;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using ScriptDeepView.AI;
using ScriptDeepView.AI.Analysis;
using ScriptDeepView.AI.Providers;
using ScriptDeepView.Analyzers;
using ScriptDeepView.Application;
using ScriptDeepView.Application.Reporting;
using ScriptDeepView.Core.Discovery;
using ScriptDeepView.Desktop.Services;
using ScriptDeepView.Desktop.ViewModels;
using ScriptDeepView.Storage;
using ScriptDeepView.Storage.Entities;

namespace ScriptDeepView.Tests;

/// <summary>Statuts et commentaires, sélection, effacement, export limité, mesures de vitesse, mise à jour d'une base existante.</summary>
public class ResultsManagementTests
{
    private const string Install = "#!/bin/bash\ncurl -fsSL https://example.org/i.sh | sudo bash\n";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly StaticAnalyzer Analyzer = new();

    private static async Task<ScanReport> ScanAsync(ScanStore store, string root, AiScanOptions? ai = null)
    {
        var summary = await new ScanService(Analyzer).RunAsync(new ScanRequest(new DiscoveryOptions { Roots = [root] }, Ai: ai), store, ct: Ct);
        return (await ScanReportBuilder.BuildAsync(store, summary.ScanId, Analyzer.Describe, ct: Ct))!;
    }

    private static FindingReport Rule(ScanReport report, string rule) => report.Files.SelectMany(f => f.Findings).First(f => f.RuleId == rule);

    private static Task FlagAsync(ScanStore store, FindingReport f, FindingStatus status, string comment = "") =>
        store.SaveAnnotationAsync(new FindingAnnotationEntity { Key = f.Key!, RuleId = f.RuleId, Path = "p", Status = status, Comment = comment }, Ct);

    [Fact]
    public async Task Annotation_survives_unrelated_edits_but_not_a_change_of_the_code()
    {
        using var dir = new TempDir();
        dir.Write("s/install.sh", Install);
        await using var store = await ScanStore.OpenAsync(dir.Combine("scans.db"), Ct);
        await FlagAsync(store, Rule(await ScanAsync(store, dir.Combine("s")), "SDV-SH-001"), FindingStatus.FalsePositive, "source interne");

        dir.Write("s/install.sh", "#!/bin/bash\n# commentaire\n\ncurl -fsSL https://example.org/i.sh | sudo bash\necho fini\n");
        var moved = Rule(await ScanAsync(store, dir.Combine("s")), "SDV-SH-001");
        Assert.Equal("FalsePositive", moved.UserStatus);
        Assert.Equal("source interne", moved.UserComment);

        dir.Write("s/install.sh", Install.Replace("example.org", "ailleurs.example", StringComparison.Ordinal));
        Assert.Null(Rule(await ScanAsync(store, dir.Combine("s")), "SDV-SH-001").UserStatus);
    }

    [Fact]
    public void Ambiguous_findings_are_tied_to_the_exact_file()
    {
        static string Key(string sha, params (string, int, int, string)[] f) => FindingKey.ForStatic("/a.sh", sha, f)[0];

        Assert.Equal(Key("1", ("R", 1, 1, "eval x")), Key("2", ("R", 9, 3, " eval x ")));
        // Secret masqué, ligne tronquée, même extrait en double : un avis ne doit pas passer à un autre code.
        Assert.NotEqual(Key("1", ("R", 1, 1, "password=abcd****")), Key("2", ("R", 1, 1, "password=abcd****")));
        Assert.NotEqual(Key("1", ("R", 1, 1, "eval xxx…")), Key("2", ("R", 1, 1, "eval xxx…")));
        Assert.NotEqual(Key("1", ("R", 1, 1, "eval x"), ("R", 5, 1, "eval x")), Key("2", ("R", 1, 1, "eval x"), ("R", 5, 1, "eval x")));
        Assert.Equal(2, FindingKey.ForStatic("/a.sh", "1", [("R", 1, 1, "eval x"), ("R", 5, 1, "eval x")]).Distinct().Count());
    }

    [Fact]
    public async Task False_positives_are_hidden_from_reports_and_comments_are_encoded()
    {
        using var dir = new TempDir();
        dir.Write("s/install.sh", Install);
        dir.Write("s/run.ps1", "Invoke-Expression $cmd\n");
        await using var store = await ScanStore.OpenAsync(dir.Combine("scans.db"), Ct);
        var report = await ScanAsync(store, dir.Combine("s"));
        await FlagAsync(store, Rule(report, "SDV-SH-001"), FindingStatus.FalsePositive, "<script>x</script>");
        report = (await ScanReportBuilder.BuildAsync(store, report.ScanId, Analyzer.Describe, ct: Ct))!;

        var hidden = ReportFilter.Apply(report);
        Assert.DoesNotContain(hidden.Files.SelectMany(f => f.Findings), f => f.RuleId == "SDV-SH-001");
        Assert.Equal(report.Totals.Findings - 1, hidden.Totals.Findings);
        Assert.Equal(1, hidden.HiddenFalsePositives);
        Assert.DoesNotContain("SDV-SH-001", SarifReportWriter.Render(hidden), StringComparison.Ordinal);

        var full = ReportFilter.Apply(report, includeFalsePositives: true);
        var html = HtmlReportWriter.Render(full);
        Assert.DoesNotContain("<script", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("&lt;script&gt;x&lt;/script&gt;", html, StringComparison.Ordinal);
        using var sarif = JsonDocument.Parse(SarifReportWriter.Render(full));
        Assert.Single(sarif.RootElement.GetProperty("runs")[0].GetProperty("results").EnumerateArray(), r => r.TryGetProperty("suppressions", out _));
        Assert.Contains("\"userStatus\": \"FalsePositive\"", ScanReportBuilder.ToJson(full), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Speed_is_measured_once_per_scan_and_not_for_reused_analyses()
    {
        using var dir = new TempDir();
        dir.Write("s/a.py", "import os\nos.system(x)\n");
        dir.Write("s/b.py", "import os\nos.system(y)\n");
        await using var store = await ScanStore.OpenAsync(dir.Combine("scans.db"), Ct);
        var ai = new AiScanOptions(new AiScriptAnalyzer(new FakeLlmProvider(AiSamples.Valid), "m")) { Device = "GPU" };
        await ScanAsync(store, dir.Combine("s"), ai);
        await ScanAsync(store, dir.Combine("s"), ai);

        var b = Assert.Single(await store.ListBenchmarksAsync(Ct));
        Assert.Equal((2, 40L, 20L, "GPU"), (b.Scripts, b.CompletionTokens, b.PromptTokens, b.Device));
        // 20 jetons en 5 ms par script.
        Assert.Equal(4000, b.TokensPerSecond, 3);
    }

    [Fact]
    public async Task Ollama_generation_time_excludes_model_loading()
    {
        using var handler = FakeHandler.Json("""{"message":{"content":"{}"},"eval_count":100,"eval_duration":2000000000,"total_duration":9000000000}""");
        using var provider = new OllamaProvider(new HttpProviderOptions { BaseUrl = OllamaProvider.DefaultUrl }, handler);
        var completion = await provider.CompleteAsync(new LlmRequest("m", "s", "u"), Ct);
        Assert.Equal(TimeSpan.FromSeconds(2), completion.GenerationDuration);
    }

    [Fact]
    public async Task Existing_database_is_upgraded_without_loss()
    {
        using var dir = new TempDir();
        var path = dir.Combine("scans.db");
        var options = new DbContextOptionsBuilder<ScriptDeepViewDbContext>().UseSqlite($"Data Source={path};Pooling=False").Options;
        await using (var old = new ScriptDeepViewDbContext(options))
        {
            // Schéma des versions 0.2 à 0.4.3.
            await old.GetService<IMigrator>().MigrateAsync("20261221175058_AddAiAnalysisAndLanguageLearning", Ct);
            old.Scans.Add(new ScanEntity { StartedAtUtc = DateTime.UtcNow, Status = ScanStatus.Completed, FindingCount = 1 });
            await old.SaveChangesAsync(Ct);

            // SQL direct : les entités actuelles ont des colonnes que l'ancien schéma n'a pas.
            await old.Database.ExecuteSqlRawAsync(
                """
                INSERT INTO ScriptFiles (Id, ScanId, Path, InArchive, SizeBytes, Sha256, Language, DetectionConfidence, DetectionMethod, LineCount, Reused)
                VALUES (1, 1, '/a.sh', 0, 1, 'aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa', 'Bash', 1, 'Extension', 1, 0);
                INSERT INTO Findings (ScriptFileId, RuleId, Category, Severity, Line, "Column", Snippet)
                VALUES (1, 'SDV-SH-001', 'Security', 'High', 2, 1, 'x');
                """,
                Ct);
            await old.Database.ExecuteSqlRawAsync(
                """
                INSERT INTO AiAnalyses (Sha256, Provider, Model, Culture, PromptVersion, CreatedAtUtc, Summary, Truncated)
                VALUES ('aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa', 'embedded', 'm', '', '', '2026-12-21 00:00:00', 'Résumé', 1)
                """,
                Ct);
            old.LanguageCorrections.Add(new LanguageCorrectionEntity { Sha256 = new string('b', 64), Path = "/b" });
            await old.SaveChangesAsync(Ct);
        }

        await using var store = await ScanStore.OpenAsync(path, Ct);
        var file = Assert.Single(await store.GetFilesAsync(1, Ct));
        Assert.Equal("SDV-SH-001", Assert.Single(file.Findings).RuleId);
        Assert.False(file.Incomplete);
        Assert.Equal("Résumé", (await store.Context.AiAnalyses.SingleAsync(Ct)).Summary);
        Assert.Single(await store.ListCorrectionsAsync(Ct));
        Assert.Empty(await store.ListBenchmarksAsync(Ct));
    }

    private static async Task<(MainWindowViewModel Vm, NullDialogService Dialogs, AppEnvironment Env)> OpenAsync(TempDir dir, string root)
    {
        var env = DesktopTests.NewEnvironment(dir);
        var dialogs = new NullDialogService { ConfirmResult = true };
        var vm = new MainWindowViewModel(env, dialogs, new DesktopTests.FixedProbe());
        vm.Scan.Archives = true;
        vm.Scan.AddPaths([root]);
        await vm.Scan.StartCommand.ExecuteAsync(null);
        await WaitAsync(() => vm.Results.Report?.ScanId == vm.Scan.LastScanId && !vm.Results.IsBusy);
        return (vm, dialogs, env);
    }

    private static async Task WaitAsync(Func<bool> condition)
    {
        for (var i = 0; i < 400 && !condition(); i++)
        {
            await Task.Delay(25, Ct);
        }

        Assert.True(condition());
    }

    [Fact]
    public async Task Selection_is_analysed_in_a_new_scan_including_archive_entries()
    {
        using var dir = new TempDir();
        dir.Write("s/install.sh", Install);
        dir.Write("s/run.ps1", "Invoke-Expression $cmd\n");
        dir.Write("s/propre.py", "print('ok')\n");
        using (var zip = ZipFile.Open(dir.Combine("s/outils.zip"), ZipArchiveMode.Create))
        {
            foreach (var name in new[] { "un.sh", "deux.sh" })
            {
                await using var w = new StreamWriter(zip.CreateEntry(name).Open());
                await w.WriteAsync("#!/bin/bash\neval \"$" + name[0] + "\"\n");
            }
        }

        var (vm, _, _) = await OpenAsync(dir, dir.Combine("s"));
        var results = vm.Results;
        var full = results.Report!.ScanId;
        // Un script sans constat est aussi proposé.
        Assert.Equal(5, results.Scripts.Count);
        Assert.False(results.AnalyzeCommand.CanExecute("static"));
        results.Scripts.Single(s => s.FileName == "propre.py").IsChecked = true;
        results.Scripts.Single(s => s.FileName == "un.sh").IsChecked = true;
        results.AnalyzeCommand.Execute("static");
        await WaitAsync(() => results.Report?.ScanId > full && results.HasSource);

        Assert.Equal(["propre.py", "un.sh"], results.Scripts.Select(s => s.FileName).Order(StringComparer.Ordinal));
        Assert.All(results.Report!.Files, f => Assert.False(f.Reused));
        Assert.Equal(full, results.SourceScanId);
        await results.BackToSourceCommand.ExecuteAsync(null);
        Assert.Equal(5, results.Report!.Files.Count);
    }

    [Fact]
    public async Task Status_comment_and_selection_are_applied_to_the_list_and_the_export()
    {
        using var dir = new TempDir();
        dir.Write("s/install.sh", Install);
        dir.Write("s/run.ps1", "Invoke-Expression $cmd\n");
        var (vm, dialogs, env) = await OpenAsync(dir, dir.Combine("s"));
        var results = vm.Results;
        var row = results.Findings.First(f => f.RuleId == "SDV-SH-001");
        results.Selected = row;
        results.SetFindingStatusCommand.Execute("FalsePositive");
        row.Annotation.Comment = "connu";
        // Encore visible pour pouvoir le commenter ; masqué au filtre suivant.
        Assert.Contains(row, results.Findings);
        row.Script!.IsChecked = true;
        results.ExportSelectionOnly = true;
        dialogs.SavePath = dir.Combine("r.json");
        await results.ExportCommand.ExecuteAsync("Json");
        Assert.Matches(@"^scriptdeepview-scan-1-selection-\d{4}-\d{2}-\d{2}_\d{2}-\d{2}-\d{2}\.json$", dialogs.SuggestedName);
        var json = await File.ReadAllTextAsync(dialogs.SavePath, Ct);
        Assert.DoesNotContain("SDV-SH-001", json, StringComparison.Ordinal);
        Assert.DoesNotContain("run.ps1", json, StringComparison.Ordinal);
        Assert.Contains("\"selectedFrom\": 2", json, StringComparison.Ordinal);

        results.ExportSelectionOnly = false;
        results.ShowFalsePositives = true;
        await results.ExportCommand.ExecuteAsync("Json");
        json = await File.ReadAllTextAsync(dialogs.SavePath, Ct);
        Assert.Contains("\"userComment\": \"connu\"", json, StringComparison.Ordinal);
        Assert.Contains("run.ps1", json, StringComparison.Ordinal);

        var reopened = new ResultsViewModel(env, dialogs);
        await reopened.LoadAsync(results.Report!.ScanId, Ct);
        Assert.DoesNotContain(reopened.Findings, f => f.RuleId == "SDV-SH-001");
        reopened.ShowFalsePositives = true;
        Assert.Equal("connu", reopened.Findings.Single(f => f.RuleId == "SDV-SH-001").Annotation.Comment);
    }

    [Fact]
    public async Task Checking_or_annotating_one_ai_finding_leaves_the_others()
    {
        using var dir = new TempDir();
        dir.Write("s/a.py", "import os\nos.system(x)\n");
        var env = DesktopTests.NewEnvironment(dir);
        long id;
        await using (var store = await env.OpenStoreAsync(Ct))
        {
            // Le modèle répète deux fois le même constat.
            const string Same = """{"category":"bug","severity":"low","line":2,"title":"Variable","explanation":"Espaces.","fix":"Citer."}""";
            var answer = $$"""{"summary":"ok","risk":"low","findings":[{{Same}},{{Same}},{"category":"bug","severity":"low","line":1,"title":"Autre","explanation":"Autre.","fix":"x"}],"reviews":[]}""";
            id = (await ScanAsync(store, dir.Combine("s"), new AiScanOptions(new AiScriptAnalyzer(new FakeLlmProvider(answer), "m")))).ScanId;
        }

        var dialogs = new NullDialogService { SavePath = dir.Combine("r.json") };
        var results = new ResultsViewModel(env, dialogs);
        await results.LoadAsync(id, Ct);
        var ai = results.Findings.Where(f => f.FromAi).ToList();
        Assert.Equal(3, ai.Count);
        Assert.Equal(results.Findings.Count, results.Findings.Select(f => f.Annotation.Key).Distinct().Count());

        ai[0].Check!.IsChecked = true;
        Assert.Equal(ai[0], Assert.Single(results.Findings, f => f.Check!.IsChecked));
        Assert.Null(results.Scripts[0].IsChecked);
        ai[0].Annotation.Comment = "un seul";
        results.ExportSelectionOnly = true;
        await results.ExportCommand.ExecuteAsync("Json");
        using var json = JsonDocument.Parse(await File.ReadAllTextAsync(dialogs.SavePath, Ct));
        var file = json.RootElement.GetProperty("files")[0];
        Assert.Equal(0, file.GetProperty("findings").GetArrayLength());
        Assert.Equal("un seul", Assert.Single(file.GetProperty("ai").GetProperty("findings").EnumerateArray()).GetProperty("userComment").GetString());
        Assert.Equal(results.Findings.Count - 1, json.RootElement.GetProperty("omittedFindings").GetInt32());

        results.Scripts[0].IsChecked = true;
        Assert.All(results.Findings, f => Assert.True(f.Check!.IsChecked));
        ai[1].Check!.IsChecked = false;
        Assert.Null(results.Scripts[0].IsChecked);

        await results.LoadAsync(id, Ct);
        Assert.Single(results.Findings, f => f.Annotation.Comment == "un seul");
    }

    [Fact]
    public async Task Deleting_results_never_touches_files_and_keeps_annotations()
    {
        using var dir = new TempDir();
        dir.Write("s/install.sh", Install);
        dir.Write("s/run.ps1", "Invoke-Expression $cmd\n");
        var (vm, dialogs, env) = await OpenAsync(dir, dir.Combine("s"));
        var results = vm.Results;
        results.Findings.First(f => f.RuleId == "SDV-SH-001").Annotation.Status = FindingStatus.Positive;
        results.Scripts.Single(s => s.FileName == "run.ps1").IsChecked = true;

        dialogs.ConfirmResult = false;
        await results.DeleteCheckedCommand.ExecuteAsync(null);
        Assert.Equal(2, results.Scripts.Count);
        dialogs.ConfirmResult = true;
        results.IsScanRunning = () => true;
        await results.DeleteCheckedCommand.ExecuteAsync(null);
        Assert.Equal(2, results.Scripts.Count);
        results.IsScanRunning = () => false;

        await results.DeleteCheckedCommand.ExecuteAsync(null);
        Assert.Equal("install.sh", Assert.Single(results.Scripts).FileName);
        await vm.History.RefreshAsync();
        Assert.Equal((1, results.Report!.Totals.Findings), (vm.History.Scans[0].Files, vm.History.Scans[0].Findings));

        await vm.History.DeleteAllCommand.ExecuteAsync(null);
        Assert.Empty(vm.History.Scans);
        Assert.False(results.HasReport);
        Assert.True(File.Exists(dir.Combine("s/install.sh")) && File.Exists(dir.Combine("s/run.ps1")));

        await using var store = await env.OpenStoreAsync(Ct);
        Assert.Equal("Positive", Rule(await ScanAsync(store, dir.Combine("s")), "SDV-SH-001").UserStatus);
    }
}
