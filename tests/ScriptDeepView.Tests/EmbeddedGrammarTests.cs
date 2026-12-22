using ScriptDeepView.AI.Analysis;
using ScriptDeepView.AI.Embedded;

namespace ScriptDeepView.Tests;

public class EmbeddedGrammarTests
{
    [Fact]
    public void Analysis_schema_becomes_a_strict_grammar_with_required_keys_in_order()
    {
        var g = JsonGrammar.FromSchema(ScriptPromptBuilder.JsonSchema);
        Assert.StartsWith("root ::= obj", g, StringComparison.Ordinal);
        // Toutes les clés requises, dans l'ordre du schéma, et une description non vide.
        var summary = g.IndexOf("\"\\\"summary\\\"\" ws \":\" ws text", StringComparison.Ordinal);
        var risk = g.IndexOf("\"\\\"risk\\\"\"", StringComparison.Ordinal);
        var findings = g.IndexOf("\"\\\"findings\\\"\"", StringComparison.Ordinal);
        var reviews = g.IndexOf("\"\\\"reviews\\\"\"", StringComparison.Ordinal);
        Assert.True(summary >= 0, g);
        Assert.True(summary < risk && risk < findings && findings < reviews, g);
        Assert.Contains("\"\\\"critical\\\"\"", g, StringComparison.Ordinal);
        Assert.Contains("\"\\\"false_positive\\\"\"", g, StringComparison.Ordinal);
        Assert.Contains("text   ::= \"\\\"\" char+", g, StringComparison.Ordinal);
    }

    [Fact]
    public void Unsupported_or_missing_schema_falls_back_to_generic_json()
    {
        Assert.Equal(JsonGrammar.Generic, JsonGrammar.FromSchema(null));
        Assert.Equal(JsonGrammar.Generic, JsonGrammar.FromSchema("""{"type":"object","properties":{"a":{"oneOf":[]}}}"""));
        Assert.Equal(JsonGrammar.Generic, JsonGrammar.FromSchema("pas du json"));
    }
}
