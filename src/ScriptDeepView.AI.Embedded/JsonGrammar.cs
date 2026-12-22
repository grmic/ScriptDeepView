using System.Globalization;
using System.Text;
using System.Text.Json;

namespace ScriptDeepView.AI.Embedded;

/// <summary>
/// Grammaires GBNF pour contraindre la sortie du moteur intégré. Un schéma JSON (sous-ensemble : objet à propriétés,
/// chaîne, énumération de chaînes, entier, nombre, booléen, tableau) est converti en grammaire : toutes les propriétés
/// requises sont produites dans l'ordre du schéma, et une chaîne requise nommée « summary » ne peut pas être vide.
/// Sans schéma, une grammaire générique d'objet JSON est utilisée.
/// </summary>
internal static class JsonGrammar
{
    private const string Primitives = """
        ws     ::= [ \t\n]{0,4}
        char   ::= [^"\\\x7F\x00-\x1F] | "\\" (["\\bfnrt/] | "u" [0-9a-fA-F]{4})
        string ::= "\"" char* "\"" ws
        text   ::= "\"" char+ "\"" ws
        integer ::= "-"? ([0-9] | [1-9] [0-9]{1,8}) ws
        number ::= "-"? ([0-9] | [1-9] [0-9]{1,8}) ("." [0-9]{1,6})? ws
        boolean ::= ("true" | "false") ws
        """;

    public const string Generic = """
        root   ::= object
        value  ::= object | array | string | number | ("true" | "false" | "null") ws
        object ::= "{" ws ( string ":" ws value ("," ws string ":" ws value)* )? "}" ws
        array  ::= "[" ws ( value ("," ws value)* )? "]" ws
        string ::= "\"" ( [^"\\\x7F\x00-\x1F] | "\\" (["\\bfnrt/] | "u" [0-9a-fA-F]{4}) )* "\"" ws
        number ::= ("-"? ([0-9] | [1-9] [0-9]{0,15})) ("." [0-9]+)? ([eE] [-+]? [0-9] [1-9]{0,15})? ws
        ws     ::= | " " | "\n" [ \t]{0,20}
        """;

    /// <summary>Grammaire pour un schéma ; repli sur la grammaire générique si le schéma n'est pas pris en charge.</summary>
    public static string FromSchema(string? schema)
    {
        if (string.IsNullOrWhiteSpace(schema))
        {
            return Generic;
        }

        try
        {
            using var doc = JsonDocument.Parse(schema);
            var rules = new List<string>();
            var counter = 0;
            var root = Build(doc.RootElement, rules, ref counter, nonEmpty: false);
            var sb = new StringBuilder();
            sb.Append("root ::= ").Append(root).Append('\n');
            foreach (var r in rules)
            {
                sb.Append(r).Append('\n');
            }

            sb.Append(Primitives);
            return sb.ToString();
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException or KeyNotFoundException)
        {
            return Generic;
        }
    }

    private static string Build(JsonElement s, List<string> rules, ref int counter, bool nonEmpty)
    {
        if (s.TryGetProperty("enum", out var values))
        {
            var alternatives = values.EnumerateArray().Select(v => Literal(JsonSerializer.Serialize(v.GetString())));
            return "(" + string.Join(" | ", alternatives) + ") ws";
        }

        var type = s.GetProperty("type").GetString();
        switch (type)
        {
            case "string":
                return nonEmpty ? "text" : "string";
            case "integer":
                return "integer";
            case "number":
                return "number";
            case "boolean":
                return "boolean";
            case "array":
            {
                var item = Build(s.GetProperty("items"), rules, ref counter, nonEmpty: false);
                var name = "arr" + (counter++).ToString(CultureInfo.InvariantCulture);
                var more = s.TryGetProperty("maxItems", out var max) ? $"{{0,{max.GetInt32() - 1}}}" : "*";
                rules.Add($"{name} ::= \"[\" ws ( {item} (\",\" ws {item}){more} )? \"]\" ws");
                return name;
            }

            case "object":
            {
                var props = s.GetProperty("properties");
                var required = s.TryGetProperty("required", out var req)
                    ? req.EnumerateArray().Select(r => r.GetString()!).ToList()
                    : props.EnumerateObject().Select(p => p.Name).ToList();
                var parts = new List<string>();
                foreach (var name in required)
                {
                    var value = Build(props.GetProperty(name), rules, ref counter, nonEmpty: name == "summary");
                    parts.Add(Literal(JsonSerializer.Serialize(name)) + " ws \":\" ws " + value);
                }

                var ruleName = "obj" + (counter++).ToString(CultureInfo.InvariantCulture);
                rules.Add($"{ruleName} ::= \"{{\" ws {string.Join(" \",\" ws ", parts)} \"}}\" ws");
                return ruleName;
            }

            default:
                throw new NotSupportedException(type);
        }
    }

    /// <summary>Littéral GBNF : la chaîne JSON (guillemets compris) entre guillemets GBNF, avec échappements.</summary>
    private static string Literal(string jsonText) =>
        "\"" + jsonText.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
}
