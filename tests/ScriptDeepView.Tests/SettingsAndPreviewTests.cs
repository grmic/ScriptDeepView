using ScriptDeepView.Analyzers;
using ScriptDeepView.Application;
using ScriptDeepView.Application.Settings;

namespace ScriptDeepView.Tests;

/// <summary>Réglages de l'interface, aperçu des scripts et préparation de l'IA.</summary>
public class SettingsAndPreviewTests
{
    [Fact]
    public void Settings_round_trip()
    {
        using var dir = new TempDir();
        var path = dir.Combine("settings.json");
        var settings = new AppSettings
        {
            Culture = "en",
            Folders = [new FolderSetting(dir.Path, 2), new FolderSetting(dir.Combine("b"))],
            Archives = true,
            DisabledRules = ["SDV-SH-001"],
            Ai = new AiSettings { Enabled = true, Provider = "ollama", Model = "qwen3.5:9b" },
        };
        AppSettingsStore.Save(path, settings);
        var loaded = AppSettingsStore.Load(path);
        Assert.Equal("en", loaded.Culture);
        Assert.Equal(2, loaded.Folders[0].MaxDepth);
        Assert.Null(loaded.Folders[1].MaxDepth);
        Assert.True(loaded.Archives);
        Assert.Equal(["SDV-SH-001"], loaded.DisabledRules);
        Assert.Equal("ollama", loaded.Ai.Provider);

        var discovery = loaded.ToDiscoveryOptions();
        Assert.Equal(2, discovery.Roots[0].MaxDepth);
        Assert.True(discovery.Archives.Enabled);
        Assert.Contains("SDV-SH-001", loaded.ToRuleSources().Disabled);
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("{\"folders\": 12}")]
    public void Corrupt_settings_fall_back_to_defaults(string content)
    {
        using var dir = new TempDir();
        var path = dir.Write("settings.json", content);
        var loaded = AppSettingsStore.Load(path);
        Assert.Empty(loaded.Folders);
        Assert.Equal("auto", loaded.Ai.Provider);
    }

    [Fact]
    public void Oversized_settings_file_is_ignored()
    {
        using var dir = new TempDir();
        var path = dir.Write("settings.json", "{\"culture\":\"en\",\"x\":\"" + new string('a', (int)AppSettingsStore.MaxBytes) + "\"}");
        Assert.Null(AppSettingsStore.Load(path).Culture);
    }

    [Fact]
    public void Out_of_range_values_are_normalized()
    {
        var s = new AppSettings
        {
            Culture = "xx",
            Folders = [new FolderSetting("/a", -5), new FolderSetting("/a", 3), new FolderSetting(" ")],
            ArchiveDepth = 99,
            MaxFileSizeMb = double.NaN,
            Ai = new AiSettings { Provider = "evil", TimeoutSeconds = 0, MaxFiles = -1, Model = "  " },
        }.Normalize();
        Assert.Null(s.Culture);
        Assert.Equal(0, Assert.Single(s.Folders).MaxDepth);
        Assert.Equal(10, s.ArchiveDepth);
        Assert.Equal(5, s.MaxFileSizeMb);
        Assert.Equal("auto", s.Ai.Provider);
        Assert.Equal(5, s.Ai.TimeoutSeconds);
        Assert.Equal(1, s.Ai.MaxFiles);
        Assert.Null(s.Ai.Model);
    }

    [Fact]
    public async Task Preview_masks_secrets_and_detects_changes()
    {
        using var dir = new TempDir();
        var path = dir.Write("a.sh", "#!/bin/bash\nexport DB_PASSWORD=Sup3rS3cretValue\necho ok\n");
        var result = await ScriptPreview.LoadAsync(path, new string('0', 64), new StaticAnalyzer(), ct: TestContext.Current.CancellationToken);
        Assert.Equal(PreviewUnavailable.None, result.Reason);
        Assert.DoesNotContain("Sup3rS3cretValue", result.Text, StringComparison.Ordinal);
        Assert.Contains("echo ok", result.Text, StringComparison.Ordinal);
        Assert.True(result.Changed);
    }

    [Fact]
    public async Task Preview_refuses_archives_large_and_binary_files()
    {
        using var dir = new TempDir();
        var analyzer = new StaticAnalyzer();
        var ct = TestContext.Current.CancellationToken;
        Assert.Equal(PreviewUnavailable.InArchive, (await ScriptPreview.LoadAsync(dir.Combine("x.zip") + "!/a.sh", null, analyzer, ct: ct)).Reason);
        Assert.Equal(PreviewUnavailable.NotFound, (await ScriptPreview.LoadAsync(dir.Combine("missing.sh"), null, analyzer, ct: ct)).Reason);
        var big = dir.Write("big.sh", new string('a', 2000));
        Assert.Equal(PreviewUnavailable.TooLarge, (await ScriptPreview.LoadAsync(big, null, analyzer, maxBytes: 1000, ct: ct)).Reason);
        var bin = dir.Combine("bin.sh");
        await File.WriteAllBytesAsync(bin, [0, 1, 2, 0, 0, 255, 0], ct);
        Assert.Equal(PreviewUnavailable.Binary, (await ScriptPreview.LoadAsync(bin, null, analyzer, ct: ct)).Reason);
    }

    [Fact]
    public async Task Ai_setup_rejects_unknown_provider_and_remote_address()
    {
        var analyzer = new StaticAnalyzer();
        var ct = TestContext.Current.CancellationToken;
        var unknown = await AiSetup.PrepareAsync(new AiPreferences("chatgpt"), analyzer, ct: ct);
        Assert.False(unknown.Succeeded);
        Assert.Contains("chatgpt", unknown.Error, StringComparison.Ordinal);

        var remote = await AiSetup.PrepareAsync(new AiPreferences("ollama", Url: "http://203.0.113.10:11434"), analyzer, ct: ct);
        Assert.False(remote.Succeeded);
        Assert.NotNull(remote.Error);
    }

    [Fact]
    public async Task Ai_setup_reports_missing_embedded_model()
    {
        using var dir = new TempDir();
        var prepared = await AiSetup.PrepareAsync(new AiPreferences("embedded") { ModelsDirectory = dir.Path }, new StaticAnalyzer(), ct: TestContext.Current.CancellationToken);
        Assert.False(prepared.Succeeded);
        Assert.Contains(dir.Path, prepared.Error, StringComparison.Ordinal);
        Assert.NotNull(prepared.Hint);
    }
}
