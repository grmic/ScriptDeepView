using System.Globalization;
using ScriptDeepView.AI.Analysis;
using ScriptDeepView.Core.Model;
using ScriptDeepView.Core.Vintage;

namespace ScriptDeepView.Tests;

public class VintageAiTests
{
    private const string Listing = "100 CLS\n120 GOTO 500\n130 END\n";

    private static readonly PromptOptions French = new()
    {
        Culture = CultureInfo.GetCultureInfo("fr"),
        RuleAdvice = _ => "Ajouter la ligne 500.",
    };

    private static ScriptPromptInput Input(ScriptLanguage language, string content, params int[] lines) =>
        new(new ScriptSource("a.txt", content, language), null, [.. lines.Select(l => new Finding("SDV-BAS-001", FindingCategory.Bug, Severity.High, l, 1, ""))]);

    [Fact]
    public void Basic_numbers_are_mapped_to_file_lines()
    {
        var numbers = BasicLineNumbers.Read(ScriptLanguage.Basic, ["10 CLS", "", "30 END"])!;
        Assert.Equal(30, numbers.NumberAt(3));
        Assert.Null(numbers.NumberAt(2));
        Assert.Null(numbers.NumberAt(4));
        Assert.Equal(3, numbers.LineOf(30));
        Assert.Equal(0, numbers.LineOf(20));
        Assert.Null(BasicLineNumbers.Read(ScriptLanguage.Basic, ["10 CLS", "PRINT"]));
        Assert.Null(BasicLineNumbers.Read(ScriptLanguage.Basic, [""]));
        Assert.Null(BasicLineNumbers.Read(ScriptLanguage.Python, ["10 "]));
    }

    [Fact]
    public void Prompt_uses_only_basic_numbers_and_explains_each_rule_once()
    {
        var (_, user, _) = ScriptPromptBuilder.Build(Input(ScriptLanguage.Basic, Listing, 2, 3), French);
        Assert.Contains("\n120 GOTO 500", user.ReplaceLineEndings("\n"), StringComparison.Ordinal);
        Assert.DoesNotContain("2: 120", user, StringComparison.Ordinal);
        Assert.Contains("ligne 120,", user, StringComparison.Ordinal);
        Assert.Contains("ligne 130,", user, StringComparison.Ordinal);
        Assert.Equal(2, user.Split("Ajouter la ligne 500.").Length);
    }

    [Fact]
    public void Rule_explanations_are_not_sent_for_well_known_languages()
    {
        Assert.DoesNotContain("Ajouter la ligne 500.", ScriptPromptBuilder.Build(Input(ScriptLanguage.Python, "x = 1\n", 1), French).User, StringComparison.Ordinal);
        Assert.Contains("Ajouter la ligne 500.", ScriptPromptBuilder.Build(Input(ScriptLanguage.Logo, "FD 1\n", 1), French).User, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Answer_with_basic_numbers_is_saved_with_file_lines()
    {
        var provider = new FakeLlmProvider("""
            {"summary":"Efface l'écran.","risk":"low",
             "findings":[{"category":"bug","severity":"low","line":130,"title":"t","explanation":"e","fix":"f"},{"category":"bug","severity":"low","line":2,"title":"u","explanation":"e","fix":"f"}],
             "reviews":[{"ruleId":"SDV-BAS-001","line":120,"verdict":"confirmed","explanation":"e"}]}
            """);
        var outcome = await new AiScriptAnalyzer(provider, "m").AnalyzeAsync(Input(ScriptLanguage.Basic, Listing, 2), ct: TestContext.Current.CancellationToken);
        Assert.Equal([0, 3], outcome.Analysis.Findings.Select(f => f.Line).Order());
        Assert.Equal(2, Assert.Single(outcome.Analysis.Reviews).Line);
    }

    [Fact]
    public void Chat_finds_the_line_cited_by_its_basic_number()
    {
        var content = string.Join('\n', Enumerable.Range(1, 3000).Select(i => $"{i * 10} PRINT {i * 7}"));
        var script = new ChatScript("a.bas", "Basic", null, content, false, null, [new ChatFinding("SDV-BAS-001", "t", Severity.Low, 5)]);
        var chat = ChatPromptBuilder.Build(script, [], "Que fait la ligne 20000 ?", ChatTolerance.Balanced, ContextBudget.Default, culture: CultureInfo.GetCultureInfo("fr"));
        Assert.True(chat.Partial);
        Assert.Contains("\n20000 PRINT 14000", chat.Conversation[0].Content.ReplaceLineEndings("\n"), StringComparison.Ordinal);
        Assert.Contains("ligne 50,", chat.Conversation[0].Content, StringComparison.Ordinal);
    }
}
