using System.Globalization;
using System.Text.RegularExpressions;
using ScriptDeepView.Analyzers;
using ScriptDeepView.Cli;
using ScriptDeepView.Core.Localization;
using ScriptDeepView.Core.Model;

namespace ScriptDeepView.Tests;

public partial class LocalizationTests
{
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en");

    [Fact]
    public void Every_neutral_key_is_translated_in_english()
    {
        var neutral = Strings.NeutralKeys().ToHashSet();
        var english = Strings.KeysFor(English).ToHashSet();
        Assert.Empty(neutral.Except(english));
        Assert.Empty(english.Except(neutral));
    }

    [Fact]
    public void Placeholders_match_between_languages()
    {
        var rm = new System.Resources.ResourceManager("ScriptDeepView.Core.Localization.Strings", typeof(Strings).Assembly);
        foreach (var key in Strings.NeutralKeys())
        {
            var fr = Placeholder().Matches(rm.GetString(key, CultureInfo.InvariantCulture)!).Select(m => m.Value).Order().ToList();
            var en = Placeholder().Matches(rm.GetString(key, English)!).Select(m => m.Value).Order().ToList();
            Assert.True(fr.SequenceEqual(en), key);
        }
    }

    [Fact]
    public void Every_rule_has_title_and_fix()
    {
        foreach (var rule in new StaticAnalyzer().Rules)
        {
            foreach (var lang in Strings.SupportedCultures)
            {
                Assert.True(rule.Descriptor.Titles.ContainsKey(lang), $"{rule.Descriptor.Id} : title.{lang}");
                Assert.True(rule.Descriptor.Fixes.ContainsKey(lang), $"{rule.Descriptor.Id} : fix.{lang}");
            }
        }
    }

    [Fact]
    public void Every_severity_category_and_status_has_a_label()
    {
        var keys = Strings.NeutralKeys().ToHashSet();
        Assert.All(Enum.GetValues<Severity>(), v => Assert.Contains($"Enum.Severity.{v}", keys));
        Assert.All(Enum.GetValues<FindingCategory>(), v => Assert.Contains($"Enum.FindingCategory.{v}", keys));
        Assert.All(Enum.GetValues<Storage.Entities.ScanStatus>(), v => Assert.Contains($"Enum.ScanStatus.{v}", keys));
    }

    [Theory]
    [InlineData(new string[0], null, "fr")]
    [InlineData(new[] { "--lang", "en" }, null, "en")]
    [InlineData(new[] { "--lang=en-US" }, null, "en")]
    [InlineData(new string[0], "en_GB.UTF-8", "en")]
    [InlineData(new[] { "--lang", "xx" }, null, "fr")]
    public void Language_selection(string[] args, string? env, string expected) =>
        Assert.Equal(expected, LanguageSelector.Resolve(args, env).Name);

    [GeneratedRegex(@"\{\d+(:[^}]*)?\}")]
    private static partial Regex Placeholder();
}

public class RootParserTests
{
    [Fact]
    public void Depth_for_applies_to_matching_root_and_adds_new_roots()
    {
        var a = Path.GetFullPath("a");
        var b = Path.GetFullPath("b");
        var roots = RootParser.Parse(["a", "b"], [$"{a}=2", "c=0"]);
        Assert.Equal(3, roots.Count);
        Assert.Equal(2, roots.Single(r => r.Path == a).MaxDepth);
        Assert.Null(roots.Single(r => r.Path == b).MaxDepth);
        Assert.Equal(0, roots.Single(r => r.Path == Path.GetFullPath("c")).MaxDepth);
    }

    [Theory]
    [InlineData("a")]
    [InlineData("a=-1")]
    [InlineData("=2")]
    [InlineData("a=x")]
    public void Invalid_depth_for_is_rejected(string spec) =>
        Assert.Throws<FormatException>(() => RootParser.Parse(["a"], [spec]));
}
