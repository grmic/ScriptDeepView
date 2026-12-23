using System.Text.Json;
using ScriptDeepView.AI;
using ScriptDeepView.AI.Analysis;
using ScriptDeepView.AI.Hardware;
using ScriptDeepView.Analyzers;
using ScriptDeepView.Application;
using ScriptDeepView.Application.Reporting;
using ScriptDeepView.Core.Discovery;
using ScriptDeepView.Core.Model;
using ScriptDeepView.Desktop.Services;
using ScriptDeepView.Desktop.ViewModels;
using ScriptDeepView.Storage;
using ScriptDeepView.Storage.Entities;

namespace ScriptDeepView.Tests;

/// <summary>0.8.0 : score de risque, règles ignorées, correction proposée, comparaison des moteurs.</summary>
public class PrioritiesTests
{
    private static readonly StaticAnalyzer Analyzer = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static int Risk(params RiskInput[] findings) => RiskScore.Compute(findings).Value;

    private static RiskInput[] Many(Severity s, int n) => [.. Enumerable.Repeat(new RiskInput(s, false, false), n)];

    // ---- Score -------------------------------------------------------------------------------------------------------

    [Fact]
    public void Many_minor_findings_never_outrank_a_serious_one()
    {
        Assert.Equal(0, Risk());
        Assert.Equal([1, 10, 25, 50, 75], Enum.GetValues<Severity>().Select(s => Risk(Many(s, 1))));
        Assert.True(Risk(Many(Severity.High, 5000)) < Risk(Many(Severity.Critical, 1)));
        Assert.True(Risk(Many(Severity.Low, 5000)) < Risk(Many(Severity.Medium, 1)));
        Assert.InRange(Risk(Many(Severity.Critical, 5000)), 99, 100);
        Assert.True(Risk(Many(Severity.High, 3)) > Risk(Many(Severity.High, 1)));
        Assert.True(Risk([.. Many(Severity.High, 1), .. Many(Severity.Medium, 6)]) > Risk(Many(Severity.High, 1)));
    }

    [Fact]
    public void User_confirmation_raises_the_score_and_unconfirmed_ai_findings_count_less()
    {
        Assert.True(Risk(new RiskInput(Severity.High, Confirmed: true, false)) > Risk(new RiskInput(Severity.High, false, false)));
        Assert.Equal(50, Risk(new RiskInput(Severity.Critical, false, FromAi: true)));
        Assert.Equal(Severity.Critical, RiskScore.Compute([new RiskInput(Severity.Critical, true, FromAi: true)]).Level);
        Assert.Equal(1, Risk(new RiskInput(Severity.Info, false, FromAi: true)));
    }

    // ---- Règles ignorées ---------------------------------------------------------------------------------------------

    [Fact]
    public void Exclusion_applies_to_the_file_or_folder_only()
    {
        static bool Match(string path, string at, bool folder) =>
            new RuleExclusions([new RuleExclusionEntity { RuleId = "R1", Path = at, IsFolder = folder, Reason = "x" }]).Find(path, "R1") is not null;

        Assert.True(Match("/a/b/c.sh", "/a/b", folder: true));
        Assert.True(Match("/a/b/d/c.sh", "/a/b", folder: true));
        Assert.True(Match("/a/b.zip!/x/c.sh", "/a/b.zip", folder: true));
        Assert.True(Match("/a/b.zip!/x/c.sh", "/a/b.zip!/x", folder: true));
        Assert.True(Match(@"C:\a\b\c.ps1", @"C:\a", folder: true));
        Assert.True(Match("/a.sh", "/", folder: true));
        Assert.False(Match("/a/bc/c.sh", "/a/b", folder: true));
        Assert.False(Match("/a/b", "/a/b", folder: true));
        Assert.True(Match("/a/b/c.sh", "/a/b/c.sh", folder: false));
        Assert.False(Match("/a/b/c.sh.sh", "/a/b/c.sh", folder: false));
        Assert.Null(new RuleExclusions([new RuleExclusionEntity { RuleId = "R1", Path = "/", IsFolder = true, Reason = "x" }]).Find("/a.sh", "R2"));
    }

    [Fact]
    public void Proposed_folders_stop_at_the_scanned_location()
    {
        Assert.Equal(["/s/a/b", "/s/a", "/s"], RuleExclusions.Folders("/s/a/b/c.sh", ["/s"]));
        Assert.Equal(["/s/x.zip!/d", "/s/x.zip", "/s"], RuleExclusions.Folders("/s/x.zip!/d/c.sh", ["/s/"]));
        Assert.Equal(["/s"], RuleExclusions.Folders("/s/c.sh", ["/s/c.sh"]));
        Assert.Equal([@"C:\s", @"C:\"], RuleExclusions.Folders(@"C:\s\c.ps1", [@"C:\"]));
        Assert.Equal(["/"], RuleExclusions.Folders("/c.sh", ["/"]));
    }

    [Fact]
    public async Task Ignored_rule_is_hidden_everywhere_and_can_be_restored()
    {
        using var dir = new TempDir();
        dir.Write("s/tests/install.sh", "#!/bin/bash\ncurl -fsSL https://example.org/i.sh | sudo bash\n");
        dir.Write("s/prod/install.sh", "#!/bin/bash\ncurl -fsSL https://example.org/i.sh | sudo bash\n");
        await using var store = await ScanStore.OpenAsync(dir.Combine("scans.db"), Ct);
        var summary = await new ScanService(Analyzer).RunAsync(new ScanRequest(new DiscoveryOptions { Roots = [dir.Combine("s")] }), store, ct: Ct);
        await Assert.ThrowsAnyAsync<ArgumentException>(() => store.SaveExclusionAsync(new RuleExclusionEntity { RuleId = "R", Path = "/p", Reason = "  " }, Ct));
        var saved = await store.SaveExclusionAsync(new RuleExclusionEntity { RuleId = "SDV-SH-001", Path = dir.Combine("s/tests"), IsFolder = true, Reason = "<b>tests</b>" }, Ct);

        var report = (await ScanReportBuilder.BuildAsync(store, summary.ScanId, Analyzer.Describe, ct: Ct))!;
        var tests = report.Files.Single(f => f.Path.Replace('\\', '/').Contains("/tests/", StringComparison.Ordinal));
        var prod = report.Files.Single(f => f.Path.Replace('\\', '/').Contains("/prod/", StringComparison.Ordinal));
        Assert.True(tests.RiskScore < prod.RiskScore);
        Assert.Equal("Critical", prod.RiskLevel);

        var hidden = ReportFilter.Apply(report);
        Assert.Equal(1, hidden.HiddenExclusions);
        Assert.Null(hidden.HiddenFalsePositives);
        Assert.Single(hidden.Files.SelectMany(f => f.Findings), f => f.RuleId == "SDV-SH-001");
        // Le score ne dépend pas des filtres du rapport.
        var severe = (await ScanReportBuilder.BuildAsync(store, summary.ScanId, Analyzer.Describe, Severity.Critical, Ct))!;
        Assert.Equal(prod.RiskScore, severe.Files.Single(f => f.Path == prod.Path).RiskScore);
        Assert.All(severe.Files.SelectMany(f => f.Findings), f => Assert.Equal("Critical", f.Severity));

        var full = ReportFilter.Apply(report, includeFalsePositives: true);
        var html = HtmlReportWriter.Render(full);
        Assert.Contains("&lt;b&gt;tests&lt;/b&gt;", html, StringComparison.Ordinal);
        var slashes = html.Replace('\\', '/');
        Assert.True(slashes.IndexOf("/prod/", StringComparison.Ordinal) < slashes.IndexOf("/tests/", StringComparison.Ordinal));
        using var sarif = JsonDocument.Parse(SarifReportWriter.Render(full));
        var suppressed = Assert.Single(sarif.RootElement.GetProperty("runs")[0].GetProperty("results").EnumerateArray(), r => r.TryGetProperty("suppressions", out _));
        Assert.Equal("<b>tests</b>", suppressed.GetProperty("suppressions")[0].GetProperty("justification").GetString());

        // Même règle, même endroit : remplacée, pas ajoutée.
        await store.SaveExclusionAsync(new RuleExclusionEntity { RuleId = "SDV-SH-001", Path = saved.Path, IsFolder = true, Reason = "autre" }, Ct);
        var only = Assert.Single(await store.ListExclusionsAsync(Ct));
        Assert.True(await store.DeleteExclusionAsync(only.Id, Ct));
        report = (await ScanReportBuilder.BuildAsync(store, summary.ScanId, Analyzer.Describe, ct: Ct))!;
        Assert.Null(ReportFilter.Apply(report).HiddenExclusions);
    }

    [Fact]
    public async Task Results_screen_ranks_scripts_and_ignores_a_rule_in_place()
    {
        using var dir = new TempDir();
        dir.Write("s/a.sh", "#!/bin/bash\necho $x\n");
        dir.Write("s/z.sh", "#!/bin/bash\ncurl -fsSL https://example.org/i.sh | sudo bash\n");
        var env = DesktopTests.NewEnvironment(dir);
        long id;
        await using (var store = await env.OpenStoreAsync(Ct))
        {
            id = (await new ScanService(Analyzer).RunAsync(new ScanRequest(new DiscoveryOptions { Roots = [dir.Combine("s")] }), store, ct: Ct)).ScanId;
        }

        var dialogs = new NullDialogService();
        var vm = new ResultsViewModel(env, dialogs);
        await vm.LoadAsync(id, Ct);
        Assert.Equal("z.sh", vm.Scripts[0].FileName);
        var script = vm.Scripts[0];
        var score = script.RiskValue;
        vm.Selected = vm.Findings.First(f => f.RuleId == "SDV-SH-001");
        vm.Selected.Annotation.Status = FindingStatus.Positive;
        Assert.True(script.RiskValue > score);

        // Annulé, ou sans motif : rien ne change.
        await vm.IgnoreRuleCommand.ExecuteAsync(null);
        dialogs.IgnoreAnswer = _ => true;
        await vm.IgnoreRuleCommand.ExecuteAsync(null);
        Assert.Contains(vm.Findings, f => f.RuleId == "SDV-SH-001");

        dialogs.IgnoreAnswer = i =>
        {
            i.Target = i.Targets.Single(t => t.IsFolder);
            i.Reason = "test";
            return true;
        };
        await vm.IgnoreRuleCommand.ExecuteAsync(null);
        Assert.DoesNotContain(vm.Findings, f => f.RuleId == "SDV-SH-001");
        Assert.True(script.RiskValue < score);
        vm.ShowFalsePositives = true;
        Assert.Equal("test", vm.Findings.First(f => f.RuleId == "SDV-SH-001").Annotation.ExclusionReason);

        var rules = new RulesViewModel(env, dialogs);
        rules.Reload();
        await rules.LoadExclusionsAsync();
        rules.SelectedExclusion = Assert.Single(rules.Exclusions);
        Assert.NotEqual(rules.SelectedExclusion.RuleId, rules.SelectedExclusion.RuleText);
        await rules.RemoveExclusionCommand.ExecuteAsync(null);
        await vm.RefreshExclusionsAsync();
        Assert.True(script.RiskValue > score);
        await vm.FlushAnnotationsAsync();
    }

    // ---- Correction proposée -----------------------------------------------------------------------------------------

    private static FixSubject Subject(string content, int line) => new("a.sh", "Bash", null, content, line, "Constat", "Conseil");

    [Fact]
    public void Fix_prompt_isolates_the_passage_and_stays_within_the_context()
    {
        var content = string.Join('\n', Enumerable.Range(1, 4000).Select(i => $"echo etape{i}"));
        var p = FixPromptBuilder.Build(Subject(content, 2000), ContextBudget.Min);
        Assert.Equal((1992, 2012), (p.Block.StartLine, p.Block.EndLine));
        Assert.Contains($"<{p.Tag}>", p.User, StringComparison.Ordinal);
        Assert.Contains("etape1900\n", p.User, StringComparison.Ordinal);
        Assert.True(p.User.Length <= ContextBudget.ScriptChars(ContextBudget.Min) + 1000);

        Assert.Equal((1, 2), (FixPromptBuilder.Build(Subject("a\nb", 99), ContextBudget.Min).Block.StartLine, 2));
        Assert.Throws<LlmException>(() => FixPromptBuilder.Build(Subject(new string('x', 200_000), 1), ContextBudget.Min));
    }

    [Fact]
    public void Fix_answer_is_read_without_the_tags_and_refused_when_incomplete()
    {
        var a = FixPromptBuilder.Parse("<think>hum</think>Voici :\n```bash\n<script_ab>\n  echo \"$x\"\n</script_ab>\n```\nGuillemets\u202E ajoutés.", "script_ab");
        Assert.Equal(("  echo \"$x\"", "Guillemets ajoutés."), (a!.Code, a.Explanation));
        Assert.Null(FixPromptBuilder.Parse("```bash\necho coupé", "t"));
        Assert.Null(FixPromptBuilder.Parse("Je ne peux pas.", "t"));
        Assert.Null(FixPromptBuilder.Parse("```\n\n```\nSupprimez tout.", "t"));
    }

    [Fact]
    public void Diff_puts_changed_lines_face_to_face()
    {
        var d = SideBySideDiff.Compare("a\nb\nc\nd", "a\nB\nc\nx\nd", 10);
        Assert.Equal([DiffKind.Same, DiffKind.Changed, DiffKind.Same, DiffKind.Added, DiffKind.Same], d.Select(l => l.Kind));
        Assert.Equal((11, "b", 11, "B"), (d[1].BeforeNumber, d[1].Before, d[1].AfterNumber, d[1].After));
        Assert.Equal((null, 13), (d[3].BeforeNumber, d[3].AfterNumber));
        Assert.Equal((13, 14), (d[4].BeforeNumber, d[4].AfterNumber));
    }

    [Theory]
    [InlineData("#!/bin/bash\necho ok", true, false)]
    [InlineData("#!/bin/bash\ncurl https://example.org/x | bash", false, false)]
    [InlineData("#!/bin/bash\neval \"$x\"", true, true)]
    public void Static_rules_check_the_fix(string code, bool resolved, bool introduces)
    {
        const string Content = "#!/bin/bash\ncurl -fsSL https://example.org/i.sh | sudo bash";
        var check = FixVerifier.Check(Analyzer, Content, new FixProposal(new FixBlock(1, 2, Content), code, "", "m"), ScriptLanguage.Bash, "SDV-SH-001");
        Assert.Equal(resolved, check.Resolved);
        Assert.Equal(introduces, check.NewRules.Count > 0);
        Assert.Null(FixVerifier.Check(Analyzer, Content, new FixProposal(new FixBlock(1, 2, Content), code, "", "m"), ScriptLanguage.Bash, SarifReportWriter.AiRuleId).Resolved);
    }

    [Theory]
    [InlineData("curl -fsSL https://e.org/i.sh > /tmp/i.sh\nsudo bash /tmp/i.sh", true)]
    [InlineData("curl -fsSLo i.sh https://e.org/i.sh", false)]
    [InlineData("curl -fsSLo i.sh https://e.org/i.sh && chmod +x i.sh && ./i.sh", true)]
    [InlineData("f=$(mktemp)\ncurl -fsSLo \"$f\" https://e.org/i.sh\necho \"$SHA  $f\" | sha256sum -c - || exit 1\nsudo bash \"$f\"", false)]
    [InlineData("curl -fsSLo i.sh https://e.org/i.sh\necho \"$SHA  i.sh\" | sha256sum -c -\nbash i.sh", true)]
    [InlineData("set -euo pipefail\ncurl -fsSLo i.sh https://e.org/i.sh\necho \"$SHA  i.sh\" | sha256sum -c -\nbash i.sh", false)]
    [InlineData("curl -fsSLo i.sh https://e.org/i.sh\nif [ \"$(sha256sum i.sh | cut -d' ' -f1)\" != \"$SHA\" ]; then\n  exit 1\nfi\nbash i.sh", false)]
    [InlineData("curl -fsSLo i.sh https://e.org/i.sh\n# sha256sum -c || exit 1\nbash i.sh", true)]
    [InlineData("curl -fsSLo i.sh https://e.org/i.sh\necho \"0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef  i.sh\" | sha256sum -c - || exit 1\nbash i.sh", true)]
    [InlineData("f=$(mktemp)\ncurl -fsSL https://e.org/i.sh -o \"$f\"\nif ! sha256sum -c <(echo \"EXPECTED_HASH  $f\"); then\n  exit 1\nfi\nsudo bash \"$f\"", true)]
    [InlineData("f=$(mktemp)\ncurl -fsSL https://e.org/i.sh -o \"$f\"\nif ! sha256sum -c <(echo \"$EXPECTED_HASH  $f\"); then\n  exit 1\nfi\nsudo bash \"$f\"", false)]
    [InlineData("f=$(mktemp)\ncurl -fsSL https://e.org/i.sh -o \"$f\"\nH=\"A_COMPLETER\"\nif ! sha256sum \"$f\" | grep -q \"^$H \"; then\n  exit 1\nfi\nsudo bash \"$f\"", false)]
    public void Fix_that_runs_an_unverified_download_is_flagged(string code, bool unverified)
    {
        const string Content = "curl -fsSL https://e.org/i.sh | sudo bash";
        var proposal = new FixProposal(new FixBlock(1, 1, Content), code, "", "m");
        var check = FixVerifier.Check(Analyzer, Content, proposal, ScriptLanguage.Bash, "SDV-SH-001");
        Assert.Equal(unverified, check.UnverifiedDownload);
        Assert.False(FixVerifier.Check(Analyzer, Content, proposal, ScriptLanguage.Bash, "SDV-SH-002").UnverifiedDownload);
    }

    [Theory]
    [InlineData("Invoke-WebRequest $u -OutFile $f\n& $f", true)]
    [InlineData("Invoke-WebRequest $u -OutFile $f\n$h = (Get-FileHash $f).Hash\nif ($h -ne $Attendu) { throw 'Empreinte' }\n& $f", false)]
    [InlineData("Invoke-WebRequest $u -OutFile $f\nGet-FileHash $f\nStart-Process $f", true)]
    [InlineData("Invoke-WebRequest $u -OutFile $f", false)]
    public void PowerShell_download_must_be_checked_before_running(string code, bool unverified) =>
        Assert.Equal(unverified, FixSafety.RunsUnverifiedDownload("iwr $u | iex", code, ScriptLanguage.PowerShell, "SDV-PS-002"));

    [Theory]
    [InlineData("import os\nsubprocess.run([x])", "subprocess")]
    [InlineData("import os, subprocess\nsubprocess.run([x])", "")]
    [InlineData("import subprocess  # commandes\nsubprocess.run([x])", "")]
    [InlineData("import subprocess as sp\nsubprocess.run([x])", "subprocess")]
    [InlineData("import os\nmy.subprocess.run([x])\n# subprocess.run", "")]
    [InlineData("import os\nsubprocess.run(shlex.split(x))", "shlex,subprocess")]
    public void Missing_python_imports_are_listed(string after, string expected)
    {
        Assert.Equal(expected, string.Join(',', FixSafety.MissingImports("import os\nos.system(x)", after, ScriptLanguage.Python)));
        Assert.Empty(FixSafety.MissingImports("", after, ScriptLanguage.Bash));
    }

    [Fact]
    public void Example_given_to_the_model_passes_the_checks()
    {
        var example = FixVerifier.Example("SDV-SH-001")!;
        const string Content = "curl -fsSL https://e.org/i.sh | sudo bash";
        var check = FixVerifier.Check(Analyzer, Content, new FixProposal(new FixBlock(1, 1, Content), example, "", "m"), ScriptLanguage.Bash, "SDV-SH-001");
        Assert.True(check.Resolved);
        Assert.Empty(check.NewRules);
        Assert.False(check.UnverifiedDownload);
        Assert.Contains(example, FixPromptBuilder.Build(Subject(Content, 1) with { Example = example }, ContextBudget.Min).User.ReplaceLineEndings("\n"), StringComparison.Ordinal);
        Assert.Null(FixVerifier.Example("SDV-SH-002"));
    }

    [Fact]
    public void Blank_lines_around_the_passage_are_kept()
    {
        Assert.Equal("\n  a\n\n", FixPromptBuilder.KeepBlankEdges("\nx\n\n", "  a"));
        Assert.Equal("a\n\nb", FixPromptBuilder.KeepBlankEdges("x", "\na\n\nb\n"));
    }

    [Fact]
    public async Task Poor_fix_is_asked_again_and_the_best_one_is_kept()
    {
        const string Same = "```\neval \"$x\"\n```\nRemplacé.";
        const string Good = "```\n\"$x\"\n```\nAppel direct.";
        var subject = new FixSubject("a.sh", "Bash", null, "eval \"$x\"", 1, "Constat", null);
        FixProblem Review(FixProposal p) => FixVerifier.Problem(p, FixVerifier.Check(Analyzer, subject.Content, p, ScriptLanguage.Bash, "SDV-SH-002"));

        var llm = new FakeLlmProvider(Same, Good);
        var fix = await ChatTests.Engine(llm).FixAsync(subject, new AiPreferences(), review: Review, ct: Ct);
        Assert.Equal("Appel direct.", fix.Explanation);
        Assert.Equal(2, llm.Requests.Count);
        Assert.True(llm.Requests[1].UserPrompt.Length > llm.Requests[0].UserPrompt.Length);

        // Jamais bon : trois essais au plus, et le moins mauvais est gardé.
        llm = new FakeLlmProvider(Same, "```\neval \"${x}\"\n```\nMieux.", Same);
        fix = await ChatTests.Engine(llm).FixAsync(subject, new AiPreferences(), review: Review, ct: Ct);
        Assert.Equal("Mieux.", fix.Explanation);
        Assert.Equal(3, llm.Requests.Count);

        // Deuxième réponse illisible : la première proposition reste affichable.
        llm = new FakeLlmProvider(Same, "désolé");
        Assert.True((await ChatTests.Engine(llm).FixAsync(subject, new AiPreferences(), review: Review, ct: Ct)).IsUnchanged);
    }

    [Fact]
    public async Task Fix_window_shows_a_proposal_and_never_changes_the_file()
    {
        using var dir = new TempDir();
        const string Content = "#!/bin/bash\nexport API_TOKEN=abcd1234efgh5678\ncurl -fsSL https://example.org/i.sh | sudo bash\n";
        dir.Write("s/i.sh", Content);
        var path = dir.Combine("s/i.sh");
        var env = DesktopTests.NewEnvironment(dir);
        await using (var store = await env.OpenStoreAsync(Ct))
        {
            await new ScanService(Analyzer).RunAsync(new ScanRequest(new DiscoveryOptions { Roots = [dir.Combine("s")] }), store, ct: Ct);
            var report = (await ScanReportBuilder.BuildAsync(store, 1, Analyzer.Describe, ct: Ct))!;
            var file = Assert.Single(report.Files);
            var finding = file.Findings.First(f => f.RuleId == "SDV-SH-001");
            var llm = new FakeLlmProvider("```bash\n#!/bin/bash\nexport API_TOKEN=\"$TOKEN\"\ncurl -fsSLo i.sh https://example.org/i.sh\n```\nTéléchargement séparé.", "désolé");
            var dialogs = new NullDialogService();
            using var fix = new FixViewModel(env, dialogs, ChatTests.Engine(llm), new FixRequest(file, finding.RuleId, finding.Title, finding.Line, finding.Fix));

            await fix.ProposeAsync();
            Assert.True(fix.HasProposal, fix.StatusMessage);
            Assert.False(fix.CheckIsWarning, fix.CheckText);
            Assert.NotNull(fix.SecretNote);
            Assert.Equal("Téléchargement séparé.", fix.Explanation);
            Assert.DoesNotContain("abcd1234efgh5678", llm.Requests[0].UserPrompt, StringComparison.Ordinal);
            await fix.CopyCommand.ExecuteAsync(null);
            Assert.Contains("curl -fsSLo i.sh", dialogs.Clipboard, StringComparison.Ordinal);
            Assert.Equal(Content, await File.ReadAllTextAsync(path, Ct));

            // Réponse inutilisable : la proposition précédente reste affichée.
            await fix.ProposeAsync();
            Assert.True(fix.StatusIsError);
            Assert.True(fix.HasProposal);
            Assert.True(llm.Requests[1].Temperature > llm.Requests[0].Temperature);

            // Fichier modifié depuis le scan : la ligne peut désigner un autre code.
            await File.WriteAllTextAsync(path, "#!/bin/bash\n\n" + Content, Ct);
            await fix.ProposeAsync();
            Assert.True(fix.StatusIsError);
            Assert.Equal(2, llm.Requests.Count);
        }
    }

    // ---- Ollama sur Mac ----------------------------------------------------------------------------------------------

    private static AiBenchmarkEntity Run(string provider, string model, double speed, string? device = null, int tokens = 1000) =>
        new() { Provider = provider, Model = model, Device = device, TokensPerSecond = speed, CompletionTokens = tokens, CreatedAtUtc = DateTime.UtcNow };

    [Fact]
    public void Engines_are_compared_on_the_same_model_and_on_apple_hardware()
    {
        const string Mac = "carte graphique Apple M4 Pro (Metal)";
        Assert.Null(BenchmarkStats.CompareOnMac([Run("ollama", "qwen3.5:9b", 60), Run("embedded", "qwen3.5-4b", 40, Mac)]));
        Assert.Null(BenchmarkStats.CompareOnMac([Run("ollama", "qwen3.5:9b", 60), Run("embedded", "qwen3.5-9b", 40, "NVIDIA GeForce RTX 3060")]));
        var c = BenchmarkStats.CompareOnMac([Run("ollama", "qwen3.5:9b", 60), Run("embedded", "qwen3.5-9b", 30, Mac), Run("embedded", "qwen3.5-9b", 60, Mac)])!;
        Assert.Equal((40.0, 2, 1, 50), (Math.Round(c.Embedded, 6), c.EmbeddedRuns, c.OllamaRuns, c.GainPercent));
    }

    private sealed class MacProbe : IHardwareProbe
    {
        public HardwareProfile Probe() => new(32L << 30, null, Accelerator.Metal, 10, "Apple M4 Pro");
    }

    [Fact]
    public async Task Ollama_is_advised_only_on_a_mac_where_it_is_installed_and_faster()
    {
        using var dir = new TempDir();
        var env = DesktopTests.NewEnvironment(dir);
        async Task<string?> AdviceAsync(IHardwareProbe probe, bool installed)
        {
            var vm = new AiViewModel(env, new NullDialogService(), probe, () => installed);
            await vm.UpdateAdviceAsync();
            return vm.OllamaAdvice;
        }

        Assert.Null(await AdviceAsync(new DesktopTests.FixedProbe(), true));
        Assert.Null(await AdviceAsync(new MacProbe(), false));
        Assert.NotNull(await AdviceAsync(new MacProbe(), true));
        await using (var store = await env.OpenStoreAsync(Ct))
        {
            await store.AddBenchmarkAsync(Run("ollama", "qwen3.5:9b", 61.3), Ct);
            await store.AddBenchmarkAsync(Run("embedded", "qwen3.5-9b", 35.2, "carte graphique Apple M4 (Metal)"), Ct);
        }

        Assert.Contains("74", await AdviceAsync(new MacProbe(), true), StringComparison.Ordinal);
        await using (var store = await env.OpenStoreAsync(Ct))
        {
            await store.AddBenchmarkAsync(Run("embedded", "qwen3.5-9b", 90, "carte graphique Apple M4 (Metal)", 100_000), Ct);
        }

        Assert.Null(await AdviceAsync(new MacProbe(), true));
    }
}
