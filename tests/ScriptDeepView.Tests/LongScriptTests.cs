using System.Globalization;
using System.Text.RegularExpressions;
using ScriptDeepView.AI;
using ScriptDeepView.AI.Analysis;
using ScriptDeepView.AI.Embedded;
using ScriptDeepView.AI.Models;
using ScriptDeepView.Analyzers;
using ScriptDeepView.Application;
using ScriptDeepView.Application.Settings;
using ScriptDeepView.Core.Discovery;
using ScriptDeepView.Core.Model;
using ScriptDeepView.Desktop.ViewModels;
using ScriptDeepView.Storage;

namespace ScriptDeepView.Tests;

/// <summary>Contexte du modèle et analyse des longs scripts par parties.</summary>
public class LongScriptTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Lines(int count) => string.Concat(Enumerable.Range(1, count).Select(i => $"echo ligne-{i}\n"));

    private static ScriptPromptInput Input(string content, params Finding[] findings) =>
        new(new ScriptSource("a.sh", content, ScriptLanguage.Sh), null, findings);

    private static Finding At(int line, string rule = "SDV-SH-001") =>
        new(rule, FindingCategory.Security, Severity.High, line, 1, "x");

    [Fact]
    public void Default_context_keeps_the_previous_limits()
    {
        Assert.Equal(24_000, ContextBudget.ScriptChars(ContextBudget.Default));
        Assert.Equal(4096, ContextBudget.ResponseTokens(ContextBudget.Default));
        Assert.True(ContextBudget.ScriptChars(32_768) > 2 * 24_000);
        Assert.InRange(ContextBudget.ScriptChars(ContextBudget.Min), 5_000, 15_000);
    }

    [Fact]
    public void Parts_cover_every_line_with_an_overlap_and_give_each_finding_once()
    {
        var input = Input(Lines(1000), At(0), At(5), At(500), At(1000));
        var (parts, truncated) = ScriptPromptBuilder.BuildParts(input, new PromptOptions { MaxScriptChars = 4000, SplitLongScripts = true });

        Assert.False(truncated);
        Assert.True(parts.Count > 3);
        Assert.Equal(1, parts[0].FirstLine);
        Assert.Equal(1000, parts[^1].LastLine);
        for (var i = 1; i < parts.Count; i++)
        {
            Assert.InRange(parts[i].FirstLine, parts[i - 1].FirstLine + 1, parts[i - 1].LastLine);
            Assert.True(parts[i].LastLine > parts[i - 1].LastLine);
        }

        var all = string.Concat(parts.Select(p => p.User));
        Assert.All(Enumerable.Range(1, 1000), i => Assert.Contains($"\n{i}: echo ligne-{i}\n", all.ReplaceLineEndings("\n"), StringComparison.Ordinal));
        Assert.Equal(4, Regex.Count(all, "SDV-SH-001 \\("));
    }

    [Fact]
    public void Very_long_line_is_fully_sent_when_split_and_flagged_otherwise()
    {
        var line = string.Concat(Enumerable.Range(0, 3000).Select(i => i.ToString("D5", CultureInfo.InvariantCulture)));
        var (parts, truncated) = ScriptPromptBuilder.BuildParts(Input(line), new PromptOptions { MaxScriptChars = 5000, SplitLongScripts = true });
        Assert.False(truncated);
        Assert.Contains(parts, p => p.User.Contains("02999", StringComparison.Ordinal));
        Assert.True(ScriptPromptBuilder.Build(Input(line)).Truncated);
    }

    [Fact]
    public void Number_of_parts_is_limited_and_the_rest_flagged()
    {
        var (parts, truncated) = ScriptPromptBuilder.BuildParts(Input(Lines(2000)), new PromptOptions { MaxScriptChars = 2000, SplitLongScripts = true, MaxParts = 3 });
        Assert.Equal(3, parts.Count);
        Assert.True(truncated);
    }

    [Theory]
    [InlineData("")]
    [InlineData("\n")]
    public void Empty_script_gives_one_prompt(string content) =>
        Assert.Single(ScriptPromptBuilder.BuildParts(Input(content), new PromptOptions { SplitLongScripts = true }).Parts);

    private static AiScriptAnalyzer Splitter(ILlmProvider provider) =>
        new(provider, "m", new AiAnalyzerOptions { Prompt = new PromptOptions { MaxScriptChars = 4000, SplitLongScripts = true, Culture = CultureInfo.GetCultureInfo("fr") } });

    private static int LastLine(LlmRequest r) => int.Parse(Regex.Matches(r.UserPrompt, @"^(\d+): ", RegexOptions.Multiline)[^1].Groups[1].Value, CultureInfo.InvariantCulture);

    private static string Reply(LlmRequest r) => r.JsonSchema == ScriptPromptBuilder.SummarySchema
        ? """{"summary":"Synthèse."}"""
        : $$"""{"summary":"Partie.","risk":"{{(LastLine(r) == 400 ? "critical" : "low")}}","findings":[{"category":"bug","severity":"low","line":{{LastLine(r)}},"title":"T","explanation":"E","fix":"F"}],"reviews":[]}""";

    [Fact]
    public async Task Parts_are_merged_into_one_opinion()
    {
        var provider = new FakeLlmProvider { Respond = Reply };
        var outcome = await Splitter(provider).AnalyzeAsync(Input(Lines(400)), ct: Ct);

        Assert.True(outcome.Parts > 1);
        Assert.Equal(outcome.Parts + 1, provider.Requests.Count);
        Assert.Equal("Synthèse.", outcome.Analysis.Summary);
        Assert.Equal(Severity.Critical, outcome.Analysis.Risk);
        Assert.Equal(outcome.Parts, outcome.Analysis.Findings.Count);
        Assert.Equal(400, outcome.Analysis.Findings[^1].Line);
        Assert.False(outcome.Truncated);
        Assert.Equal(20 * provider.Requests.Count, outcome.Completion.CompletionTokens);
    }

    [Fact]
    public async Task Same_finding_in_the_overlap_is_kept_once()
    {
        // Chaque partie signale sa première ligne et la dernière ligne de la partie précédente (commune aux deux).
        var previous = 0;
        var provider = new FakeLlmProvider
        {
            Respond = r =>
            {
                if (r.JsonSchema == ScriptPromptBuilder.SummarySchema)
                {
                    return """{"summary":"S"}""";
                }

                var last = LastLine(r);
                var json = $$"""{"summary":"P","risk":"low","findings":[{"category":"bug","severity":"low","line":{{Math.Max(1, previous)}},"title":"A","explanation":"","fix":""},{"category":"bug","severity":"low","line":{{last}},"title":"B","explanation":"","fix":""}],"reviews":[]}""";
                previous = last;
                return json;
            },
        };
        var outcome = await Splitter(provider).AnalyzeAsync(Input(Lines(400)), ct: Ct);
        Assert.Equal(outcome.Analysis.Findings.Count, outcome.Analysis.Findings.Select(f => f.Line).Distinct().Count());
    }

    [Fact]
    public async Task Unreadable_part_and_synthesis_do_not_lose_the_rest()
    {
        var provider = new FakeLlmProvider { Respond = r => r.JsonSchema == ScriptPromptBuilder.SummarySchema || LastLine(r) == 400 ? "rien" : Reply(r) };
        var outcome = await Splitter(provider).AnalyzeAsync(Input(Lines(400)), ct: Ct);
        Assert.True(outcome.Truncated);
        Assert.StartsWith("Lignes 1 à ", outcome.Analysis.Summary, StringComparison.Ordinal);

        await Assert.ThrowsAsync<LlmException>(() => Splitter(new FakeLlmProvider("rien")).AnalyzeAsync(Input(Lines(400)), ct: Ct));
        await Assert.ThrowsAsync<LlmException>(() => Splitter(new FakeLlmProvider { Fail = true }).AnalyzeAsync(Input(Lines(400)), ct: Ct));
    }

    [Fact]
    public async Task Partly_read_script_is_analysed_again_only_when_more_can_be_read()
    {
        using var dir = new TempDir();
        dir.Write("s/long.sh", "#!/bin/sh\n" + Lines(5000));
        await using var store = await ScanStore.OpenAsync(dir.Combine("db/scans.db"), Ct);
        var provider = new FakeLlmProvider(AiSamples.Valid);
        var service = new ScanService(new StaticAnalyzer());

        async Task<int> CallsAsync(int context, bool split)
        {
            var before = provider.Requests.Count;
            var options = AiAnalyzerOptions.ForContext(context, new PromptOptions { SplitLongScripts = split });
            await service.RunAsync(new ScanRequest(new DiscoveryOptions { Roots = [dir.Combine("s")] }, Ai: new AiScanOptions(new AiScriptAnalyzer(provider, "m", options))), store, ct: Ct);
            return provider.Requests.Count - before;
        }

        Assert.Equal(1, await CallsAsync(16_384, split: false));
        Assert.Equal(0, await CallsAsync(16_384, split: false));
        Assert.Equal(1, await CallsAsync(32_768, split: false));
        Assert.Equal(32_768, provider.Requests[^1].ContextLength);
        Assert.Equal(0, await CallsAsync(16_384, split: false));
        Assert.True(await CallsAsync(16_384, split: true) > 2);
        Assert.Equal(0, await CallsAsync(65_536, split: true));
        Assert.Equal(0, await CallsAsync(16_384, split: false));
    }

    [Theory]
    [InlineData(16_384, true)]
    [InlineData(32_768, true)]
    [InlineData(65_536, false)]
    public void Larger_context_counts_in_graphics_memory(int context, bool fits)
    {
        var model = ModelCatalog.Find("qwen3.5-4b")!;
        var gpu = new EngineDevice("Vulkan0", "RTX 3060 Laptop", 6 * ModelCatalog.GiB);
        Assert.Equal(fits, gpu.Fits(model.SizeBytes, context, model.ContextBytesPerToken));
    }

    [Fact]
    public void Settings_screen_saves_context_and_splitting()
    {
        using var dir = new TempDir();
        var env = DesktopTests.NewEnvironment(dir);
        var vm = new SettingsViewModel(env, new DesktopTests.FixedProbe());
        Assert.Equal(16_384, vm.Context.Value);
        Assert.True(vm.SplitLongScripts);
        Assert.Null(vm.ContextWarning);
        var text = vm.ContextText;

        vm.Context = vm.ContextChoices.Single(c => c.Value == 131_072);
        vm.SplitLongScripts = false;
        Assert.NotEqual(text, vm.ContextText);
        Assert.NotNull(vm.ContextWarning);

        var ai = AppSettingsStore.Load(env.SettingsPath).ToAiPreferences();
        Assert.Equal(131_072, ai.ContextLength);
        Assert.False(ai.SplitLongScripts);
        Assert.Contains("--ai --ai-context 131072 --ai-no-split", TerminalLog.CommandLine(env.Settings, force: false, ai: true), StringComparison.Ordinal);

        Assert.Equal(ContextBudget.Min, new AppSettings { Ai = new AiSettings { ContextLength = 1 } }.Normalize().Ai.ContextLength);
    }
}
