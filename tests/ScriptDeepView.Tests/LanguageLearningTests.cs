using ScriptDeepView.AI.Analysis;
using ScriptDeepView.Analyzers;
using ScriptDeepView.Application;
using ScriptDeepView.Core.Detection;
using ScriptDeepView.Core.Discovery;
using ScriptDeepView.Core.Model;
using ScriptDeepView.Storage;

namespace ScriptDeepView.Tests;

public class LanguageLearningTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const string Tcl = "#!/usr/bin/tclsh\nproc greet {name} {\n  puts \"Hello $name\"\n}\nforeach f [glob *.txt] {\n  set fh [open $f r]\n  close $fh\n}\n";

    [Fact]
    public async Task Unrecognised_shebang_scripts_are_reported_then_learned()
    {
        using var dir = new TempDir();
        var file = dir.Write("s/tool", "#!/usr/bin/env frob\nfrobnicate --all\nzap 3\n");
        dir.Write("s/README", "Juste du texte, sans shebang.\n");
        await using var store = await ScanStore.OpenAsync(dir.Combine("db/scans.db"), Ct);
        var service = new ScanService(new StaticAnalyzer());
        var request = new ScanRequest(new DiscoveryOptions { Roots = [dir.Combine("s")] });

        var first = await service.RunAsync(request, store, ct: Ct);
        Assert.Equal(1, first.Unknown);
        var unknown = Assert.Single(await store.GetUnknownFilesAsync(first.ScanId, Ct));
        Assert.Equal(Path.GetFullPath(file), Path.GetFullPath(unknown.Path));

        await LanguageLearning.TeachAsync(store, file, ScriptLanguage.Ruby, ct: Ct);
        var second = await service.RunAsync(request, store, ct: Ct);
        Assert.Equal(0, second.Unknown);
        var learned = Assert.Single(await store.GetFilesAsync(second.ScanId, Ct));
        Assert.Equal(ScriptLanguage.Ruby, learned.Language);
        Assert.Equal(DetectionMethod.Learned, learned.DetectionMethod);
    }

    [Fact]
    public async Task Learned_extension_is_discovered_and_applied_to_other_files()
    {
        using var dir = new TempDir();
        var taught = dir.Write("teach/a.psx", "Write-Host 'a'\n");
        dir.Write("s/b.psx", "Invoke-Expression $x\n");
        await using var store = await ScanStore.OpenAsync(dir.Combine("db/scans.db"), Ct);
        await LanguageLearning.TeachAsync(store, taught, ScriptLanguage.PowerShell, ct: Ct);

        var summary = await new ScanService(new StaticAnalyzer()).RunAsync(new ScanRequest(new DiscoveryOptions { Roots = [dir.Combine("s")] }), store, ct: Ct);
        var f = Assert.Single(await store.GetFilesAsync(summary.ScanId, Ct));
        Assert.Equal(ScriptLanguage.PowerShell, f.Language);
        Assert.NotEmpty(f.Findings);
    }

    [Fact]
    public void Exact_hash_correction_overrides_builtin_detection_but_extension_does_not()
    {
        var learned = new LearnedLanguages([
            new LanguageExample("h1", ".py", null, new HashSet<string>(), ScriptLanguage.Ruby),
        ]);
        var builtIn = new LanguageDetection(ScriptLanguage.Python, 0.9, DetectionMethod.Extension);

        Assert.Equal(ScriptLanguage.Ruby, learned.Refine(builtIn, "h1", "x.py", "").Language);
        // Un autre fichier .py reste du Python : une correction ponctuelle ne détourne pas une extension connue.
        Assert.Equal(ScriptLanguage.Python, learned.Refine(builtIn, "h2", "y.py", "").Language);
    }

    [Fact]
    public void Conflicting_corrections_for_an_extension_are_not_generalised()
    {
        var learned = new LearnedLanguages([
            new LanguageExample("h1", ".x", null, new HashSet<string>(), ScriptLanguage.Ruby),
            new LanguageExample("h2", ".x", null, new HashSet<string>(), ScriptLanguage.Perl),
        ]);
        Assert.Empty(learned.Extensions);
        Assert.Equal(ScriptLanguage.Unknown, learned.Refine(LanguageDetection.Unknown, "h3", "z.x", "").Language);
    }

    [Fact]
    public void Similar_content_is_recognised()
    {
        var example = new LanguageExample("h1", null, null, LearnedLanguages.ExtractFeatures(Tcl), ScriptLanguage.Perl);
        var learned = new LearnedLanguages([example]);
        var variant = Tcl.Replace("greet", "salue", StringComparison.Ordinal).Replace("#!/usr/bin/tclsh\n", string.Empty, StringComparison.Ordinal);
        var result = learned.Refine(LanguageDetection.Unknown, "other", "noext", variant);
        Assert.Equal(ScriptLanguage.Perl, result.Language);
        Assert.Equal(DetectionMethod.Learned, result.Method);
        Assert.Equal(ScriptLanguage.Unknown, learned.Refine(LanguageDetection.Unknown, "o2", "noext", "SELECT * FROM t WHERE a = 1;").Language);
    }

    [Fact]
    public async Task Ai_identifies_unknown_language_with_nearest_examples_and_is_not_learned()
    {
        using var dir = new TempDir();
        var taught = dir.Write("teach/t1", "#!/usr/bin/tclsh\nfrobnicate --fast\nzap 1\n");
        dir.Write("s/tool", "#!/opt/weird/interp\nfrobnicate --all\nzap 3\n");
        await using var store = await ScanStore.OpenAsync(dir.Combine("db/scans.db"), Ct);
        await LanguageLearning.TeachAsync(store, taught, ScriptLanguage.Ruby, ct: Ct);
        var provider = new FakeLlmProvider
        {
            Respond = r => r.JsonSchema!.Contains("\"confidence\"", StringComparison.Ordinal)
                ? """{"language":"Ruby","confidence":0.9}"""
                : AiSamples.Valid,
        };
        var summary = await new ScanService(new StaticAnalyzer()).RunAsync(
            new ScanRequest(new DiscoveryOptions { Roots = [dir.Combine("s")] }, Ai: new AiScanOptions(new AiScriptAnalyzer(provider, "m"))),
            store,
            ct: Ct);

        var f = Assert.Single(await store.GetFilesAsync(summary.ScanId, Ct));
        Assert.Equal(ScriptLanguage.Ruby, f.Language);
        Assert.Equal(DetectionMethod.Ai, f.DetectionMethod);
        Assert.Contains("Ruby", provider.Requests[0].UserPrompt, StringComparison.Ordinal);
        // Seul l'utilisateur enseigne : la réponse de l'IA n'est pas enregistrée comme correction,
        // et le fichier reste proposé à la confirmation.
        Assert.Single(await store.ListCorrectionsAsync(Ct));
        Assert.Equal(1, summary.Unknown);
        Assert.Single(await store.GetUnknownFilesAsync(summary.ScanId, Ct));
    }

    [Theory]
    [InlineData("""{"language":"Ruby","confidence":0.3}""")]
    [InlineData("""{"language":"Bash","confidence":0.7}""")]
    [InlineData("""{"language":"Cobol","confidence":0.99}""")]
    [InlineData("""{"language":"Unknown","confidence":0.99}""")]
    [InlineData("""{"language":"3","confidence":0.99}""")]
    [InlineData("rien")]
    public void Weak_or_invalid_ai_language_answers_are_ignored(string answer) =>
        Assert.Null(AiLanguageIdentifier.Parse(answer));

    [Fact]
    public async Task Corrections_store_masked_sample_only()
    {
        using var dir = new TempDir();
        var file = dir.Write("a.tool", "password = \"Sup3rS3cret!\"\nputs 1\n");
        await using var store = await ScanStore.OpenAsync(dir.Combine("db/scans.db"), Ct);
        var c = await LanguageLearning.TeachAsync(store, file, ScriptLanguage.Ruby, ct: Ct);
        Assert.DoesNotContain("Sup3rS3cret!", c.Sample, StringComparison.Ordinal);
        Assert.Contains(SecretRedactor.Mask, c.Sample, StringComparison.Ordinal);
        Assert.DoesNotContain("sup3rs3cret", c.Features, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Binary_files_cannot_be_taught()
    {
        using var dir = new TempDir();
        var bin = dir.Combine("x.bin");
        await File.WriteAllBytesAsync(bin, [0, 1, 2, 0, 0, 255, 0], Ct);
        await using var store = await ScanStore.OpenAsync(dir.Combine("db/scans.db"), Ct);
        await Assert.ThrowsAsync<InvalidDataException>(() => LanguageLearning.TeachAsync(store, bin, ScriptLanguage.Ruby, ct: Ct));
    }
}
