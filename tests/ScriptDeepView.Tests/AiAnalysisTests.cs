using ScriptDeepView.AI.Analysis;
using ScriptDeepView.AI.Hardware;
using ScriptDeepView.AI.Models;
using ScriptDeepView.Analyzers;
using ScriptDeepView.Application;
using ScriptDeepView.Application.Reporting;
using ScriptDeepView.Core.Discovery;
using ScriptDeepView.Core.Model;
using ScriptDeepView.Storage;
using ScriptDeepView.Storage.Entities;

namespace ScriptDeepView.Tests;

public class AiAnalysisTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly StaticAnalyzer Analyzer = new();

    [Fact]
    public void Parser_reads_valid_response()
    {
        var a = AiResponseParser.Parse(AiSamples.Valid, 10, new HashSet<string> { "SDV-PY-003" });
        Assert.Equal("Copie des fichiers de sauvegarde.", a.Summary);
        Assert.Equal(Severity.Medium, a.Risk);
        var f = Assert.Single(a.Findings);
        Assert.Equal(FindingCategory.Bug, f.Category);
        Assert.Equal(2, f.Line);
        var r = Assert.Single(a.Reviews);
        Assert.Equal(AiVerdict.Confirmed, r.Verdict);
    }

    [Fact]
    public void Parser_accepts_markdown_fences_and_reasoning()
    {
        var text = "<think>je réfléchis { pas du json</think>\n```json\n{\"summary\":\"ok\",\"risk\":\"none\",\"findings\":[],\"reviews\":[]}\n```";
        var a = AiResponseParser.Parse(text, 3, new HashSet<string>());
        Assert.Equal("ok", a.Summary);
        Assert.Null(a.Risk);
    }

    [Theory]
    [InlineData("pas de json")]
    [InlineData("{\"risk\":\"low\"}")]
    [InlineData("[1,2]")]
    [InlineData("{\"summary\":")]
    public void Parser_rejects_unusable_responses(string text) =>
        Assert.Throws<ScriptDeepView.AI.LlmException>(() => AiResponseParser.Parse(text, 3, new HashSet<string>()));

    [Fact]
    public async Task Analyzer_retries_once_on_invalid_json()
    {
        var provider = new FakeLlmProvider("n'importe quoi", AiSamples.Valid);
        var analyzer = new AiScriptAnalyzer(provider, "m");
        var outcome = await analyzer.AnalyzeAsync(new ScriptPromptInput(new ScriptSource("a.py", "import os\nos.system(x)\n", ScriptLanguage.Python), "3", []), ct: Ct);
        Assert.Equal(2, provider.Requests.Count);
        Assert.Equal(0, provider.Requests[1].Temperature);
        Assert.Equal("Copie des fichiers de sauvegarde.", outcome.Analysis.Summary);
    }

    [Fact]
    public void Prompt_is_localized_and_contains_numbered_script_and_static_findings()
    {
        var input = new ScriptPromptInput(
            new ScriptSource("/home/alice/secret/deploy.sh", "#!/bin/bash\nrm -rf $DIR/\n", ScriptLanguage.Bash),
            "4.0+",
            [new Finding("SDV-SH-004", FindingCategory.Security, Severity.High, 2, 1, "rm -rf $DIR/")]);
        var (system, user, truncated) = ScriptPromptBuilder.Build(input, new PromptOptions { RuleTitle = _ => "rm -r sur une variable", Culture = System.Globalization.CultureInfo.GetCultureInfo("fr") });
        Assert.False(truncated);
        Assert.Contains("français", system, StringComparison.Ordinal);
        Assert.Contains("1: #!/bin/bash", user, StringComparison.Ordinal);
        Assert.Contains("2: rm -rf $DIR/", user, StringComparison.Ordinal);
        Assert.Contains("SDV-SH-004", user, StringComparison.Ordinal);
        Assert.Contains("rm -r sur une variable", user, StringComparison.Ordinal);
        // Seul le nom du fichier est transmis, pas le chemin (qui peut contenir des informations personnelles).
        Assert.Contains("deploy.sh", user, StringComparison.Ordinal);
        Assert.DoesNotContain("alice", user, StringComparison.Ordinal);
    }

    [Fact]
    public void Long_scripts_are_truncated_and_flagged()
    {
        var content = string.Join('\n', Enumerable.Range(0, 5000).Select(i => $"echo ligne {i}"));
        var (_, user, truncated) = ScriptPromptBuilder.Build(new ScriptPromptInput(new ScriptSource("a.sh", content, ScriptLanguage.Sh), null, []), new PromptOptions { MaxScriptChars = 2000 });
        Assert.True(truncated);
        Assert.True(user.Length < 4000);
    }

    [Theory]
    [InlineData(Accelerator.Metal, 8, null, "qwen3.5-4b")]
    [InlineData(Accelerator.Metal, 16, null, "qwen3.5-9b")]
    [InlineData(Accelerator.Metal, 36, null, "qwen3.5-27b")]
    [InlineData(Accelerator.Cuda, 32, 24, "qwen3.5-27b")]
    [InlineData(Accelerator.Cuda, 16, 8, "qwen3.5-9b")]
    [InlineData(Accelerator.Cpu, 64, null, "qwen3.5-9b")]
    [InlineData(Accelerator.Cpu, 8, null, "qwen3.5-2b")]
    public void Advisor_recommends_model_for_hardware(Accelerator accelerator, int ramGb, int? vramGb, string expected)
    {
        var gb = ModelCatalog.GiB;
        long? gpu = accelerator == Accelerator.Metal ? ramGb * gb : vramGb * gb;
        var rec = new ModelAdvisor().Recommend(new HardwareProfile(ramGb * gb, gpu, accelerator, 8));
        Assert.Equal(expected, rec.Model?.Id);
    }

    [Fact]
    public void Advisor_returns_no_model_on_tiny_machines()
    {
        var rec = new ModelAdvisor().Recommend(new HardwareProfile(2 * ModelCatalog.GiB, null, Accelerator.Cpu, 2));
        Assert.Null(rec.Model);
        Assert.Equal("Ai.Reason.TooSmall", rec.ReasonKey);
    }

    [Fact]
    public void Advisor_caps_cpu_only_machines_with_few_cores()
    {
        var rec = new ModelAdvisor().Recommend(new HardwareProfile(64 * ModelCatalog.GiB, null, Accelerator.Cpu, 4));
        Assert.Equal("qwen3.5-4b", rec.Model?.Id);
    }

    [Fact]
    public void Nvidia_smi_output_is_parsed()
    {
        Assert.True(HardwareProbe.ParseNvidiaSmi("NVIDIA GeForce RTX 4070, 12282\nNVIDIA T400, 2048\n", out var vram, out var name));
        Assert.Equal(12282L * 1024 * 1024, vram);
        Assert.Equal("NVIDIA GeForce RTX 4070", name);
        Assert.False(HardwareProbe.ParseNvidiaSmi("garbage", out _, out _));
    }

    [Fact]
    public async Task Model_resolution_prefers_recommended_installed_model()
    {
        var provider = new ListProvider("llama3:8b", "qwen3.5:4b", "qwen3.5:9b");
        var rec = new ModelAdvisor().Recommend(new HardwareProfile(16 * ModelCatalog.GiB, 16 * ModelCatalog.GiB, Accelerator.Metal, 8));
        Assert.Equal("qwen3.5:9b", await LlmProviderFactory.ResolveModelAsync(provider, null, rec, Ct));
        Assert.Equal("custom", await LlmProviderFactory.ResolveModelAsync(provider, "custom", rec, Ct));
        Assert.Equal("llama3:8b", await LlmProviderFactory.ResolveModelAsync(new ListProvider("llama3:8b"), null, rec, Ct));
    }

    [Fact]
    public async Task Scan_with_ai_stores_analysis_and_reuses_it()
    {
        using var dir = new TempDir();
        dir.Write("s/a.py", "import os\nos.system('ls ' + d)\n");
        dir.Write("s/b.py", "import os\nos.system('ls ' + d)\n");
        dir.Write("s/c.sh", "#!/bin/sh\necho ok\n");
        await using var store = await ScanStore.OpenAsync(dir.Combine("db/scans.db"), Ct);
        var provider = new FakeLlmProvider(AiSamples.Valid);
        var service = new ScanService(Analyzer);

        ScanRequest Request() => new(new DiscoveryOptions { Roots = [dir.Combine("s")] }, Ai: new AiScanOptions(new AiScriptAnalyzer(provider, "m")));
        var first = await service.RunAsync(Request(), store, ct: Ct);

        // Deux contenus distincts (a.py et b.py sont identiques) : deux appels au modèle.
        Assert.Equal(2, provider.Requests.Count);
        Assert.Equal(2, first.AiAnalyzed);
        var scan = await store.GetScanAsync(first.ScanId, Ct);
        Assert.Equal("fake", scan!.AiProvider);
        Assert.Equal("m", scan.AiModel);

        var report = await ScanReportBuilder.BuildAsync(store, first.ScanId, Analyzer.Describe, ct: Ct);
        Assert.All(report!.Files, f => Assert.Equal("Copie des fichiers de sauvegarde.", f.Ai?.Summary));
        var py = report.Files.First(f => f.Path.EndsWith("a.py", StringComparison.Ordinal));
        Assert.Equal("Medium", py.Ai!.Risk);
        Assert.Single(py.Ai.Reviews);
        Assert.Contains("\"ai\"", ScanReportBuilder.ToJson(report), StringComparison.Ordinal);

        // Deuxième scan : rien n'est renvoyé au modèle.
        var second = await service.RunAsync(Request(), store, ct: Ct);
        Assert.Equal(2, provider.Requests.Count);
        Assert.Equal(2, second.AiAnalyzed);
    }

    [Fact]
    public async Task Ai_failures_do_not_break_the_scan_and_disable_ai_after_repeated_errors()
    {
        using var dir = new TempDir();
        for (var i = 0; i < 6; i++)
        {
            dir.Write($"s/{i}.py", $"print({i})\n");
        }

        await using var store = await ScanStore.OpenAsync(dir.Combine("db/scans.db"), Ct);
        var provider = new FakeLlmProvider { Fail = true };
        var summary = await new ScanService(Analyzer).RunAsync(
            new ScanRequest(new DiscoveryOptions { Roots = [dir.Combine("s")] }, Ai: new AiScanOptions(new AiScriptAnalyzer(provider, "m"))),
            store,
            ct: Ct);

        Assert.Equal(ScanStatus.Completed, summary.Status);
        Assert.Equal(6, summary.Files);
        Assert.Equal(3, provider.Requests.Count);
        Assert.Contains(summary.Issues, i => i.Kind == "AiDisabled");
    }

    [Fact]
    public async Task Unreadable_answers_do_not_deprive_the_next_scripts_of_ai()
    {
        using var dir = new TempDir();
        for (var i = 0; i < 6; i++)
        {
            dir.Write($"s/{i}.py", $"print({i})\n");
        }

        await using var store = await ScanStore.OpenAsync(dir.Combine("db/scans.db"), Ct);
        var provider = new FakeLlmProvider { Respond = _ => "{\"summary\": \"coup" };
        var summary = await new ScanService(Analyzer).RunAsync(
            new ScanRequest(new DiscoveryOptions { Roots = [dir.Combine("s")] }, Ai: new AiScanOptions(new AiScriptAnalyzer(provider, "m"))),
            store,
            ct: Ct);

        Assert.Equal(12, provider.Requests.Count); // Un nouvel essai par script.
        Assert.Equal(6, summary.Issues.Count(i => i.Kind == "AiFailed"));
        Assert.DoesNotContain(summary.Issues, i => i.Kind == "AiDisabled");
    }

    [Fact]
    public void Answer_cut_by_the_token_limit_keeps_its_complete_elements()
    {
        const string finding = """{"category":"bug","severity":"low","line":2,"title":"T {[","explanation":"a \"b\" }","fix":"f"}""";
        var full = $$"""{"summary":"Résumé.","risk":"high","findings":[{{finding}},{{finding}}],"reviews":[{"ruleId":"R1","line":1,"verdict":"confirmed","explanation":"oui"},{"ruleId":"R1","line":3,"verdict":"uncertain","explanation":"bof"}]}""";
        var rules = new HashSet<string> { "R1" };
        var first = full.IndexOf(",\"risk\"", StringComparison.Ordinal) + 1;
        for (var cut = first; cut < full.Length; cut++)
        {
            Assert.Equal("Résumé.", AiResponseParser.Parse(full[..cut], 10, rules).Summary);
        }

        var a = AiResponseParser.Parse(full[..^20], 10, rules);
        Assert.Equal(2, a.Findings.Count);
        Assert.Single(a.Reviews);
    }

    [Fact]
    public async Task Max_files_and_only_findings_limit_model_calls()
    {
        using var dir = new TempDir();
        dir.Write("s/a.py", "eval(x)\n");
        dir.Write("s/b.py", "exec(y)\n");
        dir.Write("s/c.py", "print(1)\n");
        await using var store = await ScanStore.OpenAsync(dir.Combine("db/scans.db"), Ct);
        var provider = new FakeLlmProvider(AiSamples.Valid);
        await new ScanService(Analyzer).RunAsync(
            new ScanRequest(new DiscoveryOptions { Roots = [dir.Combine("s")] }, Ai: new AiScanOptions(new AiScriptAnalyzer(provider, "m")) { OnlyWithFindings = true, MaxFiles = 1 }),
            store,
            ct: Ct);
        Assert.Single(provider.Requests);
        Assert.DoesNotContain(provider.Requests, r => r.UserPrompt.Contains("print(1)", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Existing_scan_can_be_enriched_and_changed_files_are_skipped()
    {
        using var dir = new TempDir();
        dir.Write("s/a.py", "eval(x)\n");
        var b = Path.GetFullPath(dir.Write("s/b.py", "print(1)\n"));
        await using var store = await ScanStore.OpenAsync(dir.Combine("db/scans.db"), Ct);
        var scan = await new ScanService(Analyzer).RunAsync(new ScanRequest(new DiscoveryOptions { Roots = [dir.Combine("s")] }), store, ct: Ct);
        await File.WriteAllTextAsync(b, "print(2)\n", Ct);

        var provider = new FakeLlmProvider(AiSamples.Valid);
        var result = await AiEnrichmentService.RunAsync(scan.ScanId, store, new AiScanOptions(new AiScriptAnalyzer(provider, "m")), ct: Ct);

        Assert.NotNull(result);
        Assert.Equal(1, result.NewAnalyses);
        Assert.Contains(result.Issues, i => i.Kind == "AiSourceChanged" && Path.GetFullPath(i.Path) == b);
        var report = await ScanReportBuilder.BuildAsync(store, scan.ScanId, Analyzer.Describe, ct: Ct);
        Assert.NotNull(report!.Files.Single(f => f.Path.EndsWith("a.py", StringComparison.Ordinal)).Ai);
        Assert.Null(report.Files.Single(f => Path.GetFullPath(f.Path) == b).Ai);
    }

    private sealed class ListProvider(params string[] models) : ScriptDeepView.AI.ILlmProvider
    {
        public string Id => "ollama";

        public string DisplayName => "Ollama";

        public bool IsLocal => true;

        public Task<bool> IsAvailableAsync(CancellationToken cancellationToken = default) => Task.FromResult(true);

        public Task<IReadOnlyList<ScriptDeepView.AI.LlmModelInfo>> ListModelsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ScriptDeepView.AI.LlmModelInfo>>(models.Select(m => new ScriptDeepView.AI.LlmModelInfo(m)).ToList());

        public Task<ScriptDeepView.AI.LlmCompletion> CompleteAsync(ScriptDeepView.AI.LlmRequest request, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
