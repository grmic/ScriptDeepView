using System.Globalization;
using System.Text.RegularExpressions;
using ScriptDeepView.AI.Hardware;
using ScriptDeepView.Application.Reporting;
using ScriptDeepView.Core.Model;
using ScriptDeepView.Desktop.Localization;
using ScriptDeepView.Desktop.Services;
using ScriptDeepView.Desktop.ViewModels;

namespace ScriptDeepView.Tests;

/// <summary>Vues-modèles de l'application de bureau (sans fenêtre) et textes de l'interface.</summary>
public partial class DesktopTests
{
    internal sealed class FixedProbe : IHardwareProbe
    {
        public HardwareProfile Probe() => new(16L * 1024 * 1024 * 1024, null, Accelerator.Cpu, 8);
    }

    internal static AppEnvironment NewEnvironment(TempDir dir) =>
        new(dir.Combine("data/scans.db"), dir.Combine("data/settings.json"), dir.Combine("models"), dir.Combine("rules-user"));

    private static string WriteSamples(TempDir dir)
    {
        dir.Write("src/install.sh", "#!/bin/bash\ncurl -fsSL https://example.org/i.sh | sudo bash\nrm -rf \"$TARGET/\"\n");
        dir.Write("src/deep/a/b/tool.py", "import os\nos.system(input())\n");
        dir.Write("src/run.ps1", "Invoke-Expression $cmd\n");
        dir.Write("src/mystery", "#!/usr/bin/env frobnicate\nfrob all the things\n");
        return dir.Combine("src");
    }

    private static async Task<long> RunScanAsync(ScanViewModel scan)
    {
        var done = new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
        scan.ScanCompleted += (_, id) => done.TrySetResult(id);
        await scan.StartCommand.ExecuteAsync(null);
        Assert.Null(scan.StatusIsError ? scan.StatusMessage : null);
        return await done.Task.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Scan_respects_per_folder_depth_and_persists_settings()
    {
        using var dir = new TempDir();
        var root = WriteSamples(dir);
        var env = NewEnvironment(dir);
        var scan = new ScanViewModel(env, new NullDialogService());
        Assert.False(scan.StartCommand.CanExecute(null));

        scan.AddPaths([root, root + Path.DirectorySeparatorChar]);
        Assert.Single(scan.Folders);
        scan.Folders[0].Unlimited = false;
        scan.Folders[0].Depth = 1;
        scan.Archives = true;

        var reloaded = new AppEnvironment(env.DatabasePath, env.SettingsPath, env.ModelsDirectory, env.UserRulesDirectory);
        Assert.Equal(1, Assert.Single(reloaded.Settings.Folders).MaxDepth);
        Assert.True(reloaded.Settings.Archives);

        var id = await RunScanAsync(scan);
        Assert.Contains(id.ToString(CultureInfo.InvariantCulture), scan.SummaryText, StringComparison.Ordinal);

        // Terminal : commande équivalente, fichiers analysés, constats et bilan, comme la CLI.
        var lines = scan.Terminal.Lines;
        Assert.StartsWith("$ sdv scan ", lines[0].Text, StringComparison.Ordinal);
        Assert.Contains("--depth-for", lines[0].Text, StringComparison.Ordinal);
        Assert.Contains(lines, l => l.Kind == TerminalKind.Critical && l.Text.Contains("SDV-SH-001", StringComparison.Ordinal));
        Assert.Equal(TerminalKind.Success, lines[^1].Kind);
        await scan.CopyTerminalCommand.ExecuteAsync(null);

        var results = new ResultsViewModel(env, new NullDialogService());
        await results.LoadAsync(id, TestContext.Current.CancellationToken);
        Assert.NotNull(results.Report);
        // tool.py est à la profondeur 3 : exclu avec une profondeur de 1.
        Assert.DoesNotContain(results.Report.Files, f => f.Path.EndsWith("tool.py", StringComparison.Ordinal));
        Assert.Contains(results.Report.Files, f => f.Path.EndsWith("install.sh", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Results_filters_selection_preview_and_export()
    {
        using var dir = new TempDir();
        var root = WriteSamples(dir);
        var env = NewEnvironment(dir);
        var dialogs = new NullDialogService { SavePath = dir.Combine("out/rapport.html") };
        var scan = new ScanViewModel(env, dialogs);
        scan.AddPaths([root]);
        var id = await RunScanAsync(scan);

        var results = new ResultsViewModel(env, dialogs);
        await results.LoadAsync(id, TestContext.Current.CancellationToken);
        var total = results.Findings.Count;
        Assert.True(total >= 3);
        Assert.Equal(Severity.Critical, results.Findings[0].Severity);

        results.MinSeverity = results.SeverityChoices.Single(c => c.Value == Severity.Critical);
        Assert.All(results.Findings, f => Assert.Equal(Severity.Critical, f.Severity));
        results.MinSeverity = results.SeverityChoices[0];

        results.Language = results.LanguageChoices.Single(c => c.Value == "PowerShell");
        Assert.All(results.Findings, f => Assert.Equal("PowerShell", f.File.Language));
        results.Language = results.LanguageChoices[0];

        results.SearchText = "install.sh";
        Assert.All(results.Findings, f => Assert.EndsWith("install.sh", f.Path, StringComparison.Ordinal));
        Assert.Null(results.EmptyText);
        results.SearchText = "introuvable-xyz";
        Assert.NotNull(results.EmptyText);
        Assert.False(results.CanShowScripts);

        // Des scripts correspondent, mais aucun de leurs constats : le message y renvoie.
        results.SearchText = string.Empty;
        results.Category = results.CategoryChoices.Single(c => c.Value == FindingCategory.Performance);
        results.Language = results.LanguageChoices.Single(c => c.Value == "PowerShell");
        results.MinSeverity = results.SeverityChoices.Single(c => c.Value == Severity.Critical);
        Assert.Empty(results.Findings);
        Assert.Contains(results.Scripts.Count.ToString(CultureInfo.InvariantCulture), results.EmptyText, StringComparison.Ordinal);
        Assert.True(results.CanShowScripts);
        results.ShowScriptsCommand.Execute(null);
        Assert.Equal(1, results.SelectedTab);
        results.SelectedTab = 0;
        results.Category = results.CategoryChoices[0];
        results.Language = results.LanguageChoices[0];
        results.MinSeverity = results.SeverityChoices[0];
        Assert.Equal(total, results.Findings.Count);

        results.Selected = results.Findings.First(f => f.Path.EndsWith("install.sh", StringComparison.Ordinal) && f.Line == 2);
        for (var i = 0; i < 100 && results.Preview is null; i++)
        {
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }

        Assert.Contains("► 2", results.Preview, StringComparison.Ordinal);

        await results.CopyPathCommand.ExecuteAsync(null);
        Assert.EndsWith("install.sh", dialogs.Clipboard, StringComparison.Ordinal);

        await results.ExportCommand.ExecuteAsync("Html");
        Assert.True(File.Exists(dir.Combine("out/rapport.html")));
        Assert.DoesNotContain("<script", await File.ReadAllTextAsync(dir.Combine("out/rapport.html"), TestContext.Current.CancellationToken), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task History_lists_compares_and_deletes_scans()
    {
        using var dir = new TempDir();
        var root = WriteSamples(dir);
        var env = NewEnvironment(dir);
        var dialogs = new NullDialogService();
        var scan = new ScanViewModel(env, dialogs);
        scan.AddPaths([root]);
        var first = await RunScanAsync(scan);
        File.WriteAllText(Path.Combine(root, "run.ps1"), "Write-Output 'ok'\n");
        File.WriteAllText(Path.Combine(root, "new.sh"), "#!/bin/sh\neval \"$1\"\n");
        var second = await RunScanAsync(new ScanViewModel(env, dialogs));

        var history = new HistoryViewModel(env, dialogs);
        await history.RefreshAsync();
        Assert.Equal(2, history.Scans.Count);
        Assert.Equal(second, history.Current?.Id);
        Assert.Equal(first, history.Baseline?.Id);

        await history.CompareCommand.ExecuteAsync(null);
        Assert.NotNull(history.Diff);
        Assert.Contains(history.DiffRows, r => !r.IsNew && r.Path.EndsWith("run.ps1", StringComparison.Ordinal));
        Assert.Contains(history.DiffRows, r => r.IsNew && r.Path.EndsWith("new.sh", StringComparison.Ordinal));
        Assert.Contains(history.Diff.AddedFiles, p => p.EndsWith("new.sh", StringComparison.Ordinal));

        // Suppression refusée puis confirmée.
        history.Selected = history.Scans.Single(s => s.Id == first);
        await history.DeleteCommand.ExecuteAsync(null);
        Assert.Equal(2, history.Scans.Count);
        dialogs.ConfirmResult = true;
        history.Selected = history.Scans.Single(s => s.Id == first);
        await history.DeleteCommand.ExecuteAsync(null);
        Assert.Single(history.Scans);
    }

    [Fact]
    public async Task Disabled_rule_is_saved_and_skipped_by_the_next_scan()
    {
        using var dir = new TempDir();
        var root = WriteSamples(dir);
        var env = NewEnvironment(dir);
        var rules = new RulesViewModel(env, new NullDialogService());
        rules.Reload();
        Assert.True(rules.Rules.Count > 50);
        rules.SearchText = "SDV-SH-001";
        var rule = Assert.Single(rules.Rules);
        rule.Enabled = false;
        Assert.Contains("SDV-SH-001", env.Settings.DisabledRules);

        var scan = new ScanViewModel(env, new NullDialogService());
        scan.AddPaths([root]);
        var id = await RunScanAsync(scan);
        var results = new ResultsViewModel(env, new NullDialogService());
        await results.LoadAsync(id, TestContext.Current.CancellationToken);
        Assert.DoesNotContain(results.Findings, f => f.RuleId == "SDV-SH-001");

        rules.Reload();
        rules.SearchText = "SDV-SH-001";
        Assert.False(Assert.Single(rules.Rules).Enabled);
        Assert.Single(rules.Rules).Enabled = true;
        Assert.DoesNotContain("SDV-SH-001", env.Settings.DisabledRules);
    }

    [Fact]
    public async Task Invalid_user_rule_file_is_reported_and_builtin_rules_still_apply()
    {
        using var dir = new TempDir();
        var env = NewEnvironment(dir);
        dir.Write("rules-user/broken.yaml", "version: 1\nrules:\n  - id: X\n    pattern: '('\n");
        var rules = new RulesViewModel(env, new NullDialogService());
        rules.Reload();
        Assert.NotEmpty(rules.Errors);
        var analyzer = env.CreateAnalyzer(out var errors);
        Assert.NotEmpty(errors);
        Assert.True(analyzer.Rules.Count > 50);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task Unknown_language_can_be_taught_and_is_recognised_next_time()
    {
        using var dir = new TempDir();
        var root = WriteSamples(dir);
        var env = NewEnvironment(dir);
        var scan = new ScanViewModel(env, new NullDialogService());
        scan.AddPaths([root]);
        var id = await RunScanAsync(scan);

        var languages = new LanguagesViewModel(env, new NullDialogService());
        await languages.LoadAsync(id);
        var mystery = Assert.Single(languages.UnknownFiles);
        Assert.EndsWith("mystery", mystery.Path, StringComparison.Ordinal);

        await languages.TeachCommand.ExecuteAsync(mystery);
        Assert.StartsWith(Loc.Get("Languages.ChooseLanguage")[..10], languages.StatusMessage, StringComparison.Ordinal);
        mystery.Language = languages.LanguageChoices.Single(c => c.Value == ScriptLanguage.Ruby);
        await languages.TeachCommand.ExecuteAsync(mystery);
        Assert.Empty(languages.UnknownFiles);
        Assert.Equal(ScriptLanguage.Ruby, Assert.Single(languages.Corrections).Language);

        var next = await RunScanAsync(new ScanViewModel(env, new NullDialogService()));
        await languages.LoadAsync(next);
        Assert.Empty(languages.UnknownFiles);

        var dialogs = new NullDialogService { ConfirmResult = true };
        var forget = new LanguagesViewModel(env, dialogs);
        await forget.LoadAsync(next);
        await forget.DeleteCorrectionCommand.ExecuteAsync(forget.Corrections[0]);
        Assert.Empty(forget.Corrections);
    }

    [Fact]
    public async Task Ai_screen_shows_recommendation_and_requires_confirmation_for_remote()
    {
        using var dir = new TempDir();
        var env = NewEnvironment(dir);
        var dialogs = new NullDialogService { ConfirmResult = false };
        var ai = new AiViewModel(env, dialogs, new FixedProbe());
        Assert.Contains("Qwen3.5 9B", ai.RecommendationText, StringComparison.Ordinal);
        Assert.Single(ai.Catalog, c => c.Recommended);
        Assert.All(ai.Catalog, c => Assert.False(c.Installed));

        ai.AllowRemote = true;
        await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.False(ai.AllowRemote);
        Assert.False(env.Settings.Ai.AllowRemote);

        ai.Provider = ai.ProviderChoices.Single(p => p.Value == "ollama");
        Assert.True(ai.UrlApplies);
        ai.Url = "http://localhost:11500";
        ai.EnabledForScans = true;
        Assert.Equal("ollama", env.Settings.Ai.Provider);
        Assert.Equal("http://localhost:11500", env.Settings.Ai.Url);
        Assert.True(env.Settings.Ai.Enabled);

        // Téléchargement refusé : rien n'est écrit.
        await ai.DownloadCommand.ExecuteAsync(ai.Catalog[0]);
        Assert.False(Directory.Exists(env.ModelsDirectory) && Directory.EnumerateFiles(env.ModelsDirectory).Any());
    }

    [Fact]
    public async Task Ai_scan_fails_cleanly_when_no_provider_is_available()
    {
        using var dir = new TempDir();
        var root = WriteSamples(dir);
        var env = NewEnvironment(dir);
        env.UpdateSettings(s => s with { Ai = s.Ai with { Enabled = true, Provider = "embedded" } });
        var scan = new ScanViewModel(env, new NullDialogService());
        Assert.True(scan.UseAi);
        scan.AddPaths([root]);
        await scan.StartCommand.ExecuteAsync(null);
        Assert.True(scan.StatusIsError);
        Assert.False(scan.IsRunning);
        Assert.Null(scan.LastScanId);
    }

    [Fact]
    public void Main_window_view_model_wires_navigation()
    {
        using var dir = new TempDir();
        var vm = new MainWindowViewModel(NewEnvironment(dir), new NullDialogService(), new FixedProbe());
        Assert.Equal(9, vm.Pages.Count);
        Assert.Same(vm.Scan, vm.SelectedPage.Page);
        vm.Results.TeachLanguageCommand.Execute(null);
        vm.Navigate(vm.Settings);
        Assert.Same(vm.Settings, vm.SelectedPage.Page);
    }

    [Fact]
    public void Terminal_neutralises_control_characters_and_is_bounded()
    {
        var log = new TerminalLog();
        log.Write("a\u001b[31mred\rb");
        Assert.DoesNotContain(log.Lines[0].Text, c => char.IsControl(c));
        for (var i = 0; i < TerminalLog.MaxLines + 10; i++)
        {
            log.Write("x");
        }

        Assert.Equal(TerminalLog.MaxLines, log.Lines.Count);
    }

    [Fact]
    public async Task Help_about_shows_version_and_author()
    {
        using var dir = new TempDir();
        var dialogs = new NullDialogService();
        var vm = new MainWindowViewModel(NewEnvironment(dir), dialogs, new FixedProbe());
        await vm.ShowAboutCommand.ExecuteAsync(null);
        Assert.Equal(1, dialogs.AboutShown);
        Assert.Contains(ScriptDeepView.Application.ScanService.ToolVersion, ScriptDeepView.Desktop.Views.AboutWindow.VersionText, StringComparison.Ordinal);
        Assert.Contains("MicG", Loc.Get("About.Author"), StringComparison.Ordinal);
    }

    [Fact]
    public void Excerpt_marks_the_target_line()
    {
        var text = string.Join('\n', Enumerable.Range(1, 30).Select(i => "line" + i.ToString(CultureInfo.InvariantCulture)));
        var excerpt = ResultsViewModel.Excerpt(text, 15, 2);
        Assert.Equal(5, excerpt.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
        Assert.Contains("► 15  line15", excerpt, StringComparison.Ordinal);
        Assert.Contains("line1\n", ResultsViewModel.Excerpt(text, 0, 0), StringComparison.Ordinal);
    }

    [Fact]
    public void Ai_findings_appear_as_rows()
    {
        var rows = ResultsViewModel.BuildRows(ReportTests.Sample()).ToList();
        Assert.Equal(2, rows.Count);
        Assert.Contains(rows, r => r.FromAi && r.RuleId == SarifReportWriter.AiRuleId);
    }

    [Fact]
    public void Every_interface_text_is_translated_with_matching_placeholders()
    {
        var neutral = Loc.KeysFor(CultureInfo.InvariantCulture).ToHashSet();
        var english = Loc.KeysFor(CultureInfo.GetCultureInfo("en")).ToHashSet();
        Assert.NotEmpty(neutral);
        Assert.Empty(neutral.Except(english));
        Assert.Empty(english.Except(neutral));
        foreach (var key in neutral)
        {
            var fr = Placeholder().Matches(Loc.GetIn(CultureInfo.InvariantCulture, key)!).Select(m => m.Value).Order();
            var en = Placeholder().Matches(Loc.GetIn(CultureInfo.GetCultureInfo("en"), key)!).Select(m => m.Value).Order();
            Assert.True(fr.SequenceEqual(en), key);
        }
    }

    [Fact]
    public void Every_key_used_in_xaml_and_code_exists()
    {
        var root = FindRepositoryRoot();
        var desktop = Path.Combine(root, "src", "ScriptDeepView.Desktop");
        var neutral = Loc.KeysFor(CultureInfo.InvariantCulture).ToHashSet();
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(desktop, "*.axaml", SearchOption.AllDirectories))
        {
            foreach (Match m in XamlKey().Matches(File.ReadAllText(file)))
            {
                used.Add(m.Groups[1].Value);
            }
        }

        foreach (var file in Directory.EnumerateFiles(desktop, "*.cs", SearchOption.AllDirectories))
        {
            foreach (Match m in CodeKey().Matches(File.ReadAllText(file)))
            {
                used.Add(m.Groups[1].Value);
            }
        }

        Assert.NotEmpty(used);
        Assert.DoesNotContain(used, k => !neutral.Contains(k) && !k.EndsWith('.'));
    }

    internal static string FindRepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "ScriptDeepView.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new DirectoryNotFoundException("ScriptDeepView.slnx");
    }

    [GeneratedRegex(@"\{\d+(:[^}]*)?\}")]
    private static partial Regex Placeholder();

    [GeneratedRegex(@"\{loc:Tr ([A-Za-z0-9_.]+)\}")]
    private static partial Regex XamlKey();

    [GeneratedRegex(@"Loc\.(?:Get|Format)\(""([A-Za-z0-9_.]+)""")]
    private static partial Regex CodeKey();
}
