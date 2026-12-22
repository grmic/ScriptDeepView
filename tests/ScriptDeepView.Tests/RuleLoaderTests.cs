using ScriptDeepView.Analyzers;
using ScriptDeepView.Analyzers.Loading;
using ScriptDeepView.Core.Model;

namespace ScriptDeepView.Tests;

/// <summary>Chargement des règles YAML, livrées et personnelles, et validation de leur contenu.</summary>
public class RuleLoaderTests
{
    private const string ValidRule = """
        version: 1
        rules:
          - id: ACME-PS-001
            category: security
            severity: high
            languages: [PowerShell]
            pattern: '\bInvoke-AcmeBackdoor\b'
            title:
              fr: 'Appel de la porte dérobée Acme'
              en: 'Acme backdoor call'
            fix:
              fr: 'Supprimer cet appel.'
        """;

    private static RuleSet LoadUser(string yaml, params string[] disabled)
    {
        using var dir = new TempDir();
        dir.Write("custom.yaml", yaml);
        return RuleLoader.Load(new RuleSources { IncludeUserDirectory = false, Paths = [dir.Path], Disabled = disabled });
    }

    private static RuleSet ValidateOnly(string yaml)
    {
        using var dir = new TempDir();
        return RuleLoader.Validate(dir.Write("custom.yml", yaml));
    }

    [Fact]
    public void Builtin_rules_are_valid_and_loaded_from_yaml()
    {
        var set = RuleLoader.LoadBuiltIn();
        Assert.Empty(set.Errors);
        Assert.True(set.Rules.Count >= 75);
        Assert.Contains("builtin:secrets.yaml", set.Files);
        Assert.All(set.Rules, r => Assert.StartsWith("builtin:", r.Descriptor.Source, StringComparison.Ordinal));
    }

    [Fact]
    public void User_rule_is_loaded_and_applied()
    {
        var set = LoadUser(ValidRule);
        Assert.Empty(set.Errors);
        var analyzer = new StaticAnalyzer(set.Rules);
        var findings = analyzer.Analyze(new ScriptSource("x.ps1", "Invoke-AcmeBackdoor -Now", ScriptLanguage.PowerShell));
        var f = Assert.Single(findings, x => x.RuleId == "ACME-PS-001");
        Assert.Equal(Severity.High, f.Severity);
        Assert.Equal("Appel de la porte dérobée Acme", analyzer.Describe("ACME-PS-001")!.TitleIn("fr"));
    }

    [Fact]
    public void User_rule_changes_ruleset_version()
    {
        Assert.NotEqual(new StaticAnalyzer().RulesetVersion, new StaticAnalyzer(LoadUser(ValidRule).Rules).RulesetVersion);
    }

    [Fact]
    public void Rules_can_be_disabled_by_option_or_file()
    {
        Assert.DoesNotContain(LoadUser(ValidRule, "SDV-JS-006").Rules, r => r.Descriptor.Id == "SDV-JS-006");
        var set = LoadUser("version: 1\ndisable: [SDV-JS-005, SDV-JS-006]\n");
        Assert.Empty(set.Errors);
        Assert.DoesNotContain(set.Rules, r => r.Descriptor.Id is "SDV-JS-005" or "SDV-JS-006");
        Assert.Contains(set.Rules, r => r.Descriptor.Id == "SDV-JS-001");
    }

    [Fact]
    public void Redefining_a_builtin_id_is_an_error()
    {
        var set = LoadUser(ValidRule.Replace("ACME-PS-001", "SDV-PS-001", StringComparison.Ordinal));
        Assert.Contains(set.Errors, e => e.RuleId == "SDV-PS-001" && e.Message.Contains("plusieurs fois", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("version: 2\nrules: []", "version")]
    [InlineData("version: 1\nrules:\n  - id: bad id\n    category: security\n    severity: high\n    pattern: x\n    title: { fr: t }", "id")]
    [InlineData("version: 1\nrules:\n  - id: A-B-1\n    category: style\n    severity: high\n    pattern: x\n    title: { fr: t }", "category")]
    [InlineData("version: 1\nrules:\n  - id: A-B-1\n    category: bug\n    severity: 9\n    pattern: x\n    title: { fr: t }", "severity")]
    [InlineData("version: 1\nrules:\n  - id: A-B-1\n    category: bug\n    severity: low\n    languages: [Cobol]\n    pattern: x\n    title: { fr: t }", "Cobol")]
    [InlineData("version: 1\nrules:\n  - id: A-B-1\n    category: bug\n    severity: low\n    pattern: '(unclosed'\n    title: { fr: t }", "expression régulière")]
    [InlineData("version: 1\nrules:\n  - id: A-B-1\n    category: bug\n    severity: low\n    title: { fr: t }", "pattern")]
    [InlineData("version: 1\nrules:\n  - id: A-B-1\n    category: bug\n    severity: low\n    pattern: x", "title")]
    [InlineData("version: 1\nrules:\n  - id: A-B-1\n    category: bug\n    severity: low\n    pattern: x\n    title: { french: t }", "code de langue")]
    [InlineData("version: 1\nrules:\n  - id: A-B-1\n    category: bug\n    severity: low\n    type: builtin\n    implementation: rm-rf\n    title: { fr: t }", "implementation")]
    [InlineData("version: 1\nrules:\n  - id: A-B-1\n    category: bug\n    severity: low\n    type: script\n    pattern: x\n    title: { fr: t }", "type")]
    [InlineData("version: 1\nrules:\n  - id: A-B-1\n    category: bug\n    severity: low\n    pattern: x\n    shell: 'rm -rf /'\n    title: { fr: t }", "YAML invalide")]
    [InlineData("version: 1\nversion: 1\nrules: []", "YAML invalide")]
    [InlineData("version: 1\nrules: [ {", "YAML invalide")]
    public void Invalid_files_are_reported_with_reason(string yaml, string expected)
    {
        var set = ValidateOnly(yaml);
        Assert.False(set.IsValid);
        Assert.Contains(set.Errors, e => e.ToString().Contains(expected, StringComparison.Ordinal));
        Assert.Empty(set.Rules);
    }

    [Fact]
    public void Security_yaml_aliases_are_rejected()
    {
        // « Billion laughs » : expansion exponentielle par alias.
        const string bomb = """
            version: 1
            a: &a ["x","x","x","x","x","x","x","x","x"]
            b: &b [*a,*a,*a,*a,*a,*a,*a,*a,*a]
            c: &c [*b,*b,*b,*b,*b,*b,*b,*b,*b]
            rules: []
            """;
        var set = ValidateOnly(bomb);
        Assert.Contains(set.Errors, e => e.Message.Contains("alias", StringComparison.Ordinal));
    }

    [Fact]
    public void Security_yaml_type_tags_cannot_instantiate_arbitrary_types()
    {
        const string yaml = """
            version: 1
            rules:
              - !System.Diagnostics.Process
                id: A-B-1
            """;
        Assert.False(ValidateOnly(yaml).IsValid);
    }

    [Fact]
    public void Security_oversized_rule_file_is_rejected()
    {
        var set = ValidateOnly("version: 1\n# " + new string('x', (int)RuleLoader.MaxFileBytes) + "\nrules: []");
        Assert.Contains(set.Errors, e => e.Message.Contains("volumineux", StringComparison.Ordinal));
    }

    [Fact]
    public void Security_catastrophic_user_pattern_is_bounded_by_timeout()
    {
        var set = LoadUser("""
            version: 1
            rules:
              - id: EVIL-RE-001
                category: bug
                severity: low
                pattern: '^(a+)+$'
                title: { fr: 'ReDoS' }
            """);
        Assert.Empty(set.Errors);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        new StaticAnalyzer(set.Rules).Analyze(new ScriptSource("x.py", string.Join('\n', Enumerable.Repeat(new string('a', 3000) + "!", 20)), ScriptLanguage.Python));
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(30), sw.Elapsed.ToString());
    }

    [Fact]
    public void Missing_path_is_reported()
    {
        var set = RuleLoader.Load(new RuleSources { IncludeUserDirectory = false, Paths = ["/aucun/dossier/de/regles"] });
        Assert.Contains(set.Errors, e => e.Message.Contains("introuvable", StringComparison.Ordinal));
    }

    [Fact]
    public void Disabled_rule_in_file_with_enabled_false_is_skipped()
    {
        var set = LoadUser(ValidRule.Replace("    severity: high", "    severity: high\n    enabled: false", StringComparison.Ordinal));
        Assert.Empty(set.Errors);
        Assert.DoesNotContain(set.Rules, r => r.Descriptor.Id == "ACME-PS-001");
    }

    [Fact]
    public void Title_falls_back_to_french_when_language_missing()
    {
        var set = LoadUser(ValidRule);
        var d = new StaticAnalyzer(set.Rules).Describe("ACME-PS-001")!;
        Assert.Equal("Acme backdoor call", d.TitleIn("en"));
        Assert.Equal("Supprimer cet appel.", d.FixIn("en")); // pas de « fix.en » : repli sur le français
        Assert.Equal("Appel de la porte dérobée Acme", d.TitleIn("de"));
    }
}
