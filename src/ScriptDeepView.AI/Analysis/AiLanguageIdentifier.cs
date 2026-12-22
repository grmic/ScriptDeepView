using System.Text;
using System.Text.Json;
using ScriptDeepView.Core.Localization;
using ScriptDeepView.Core.Model;

namespace ScriptDeepView.AI.Analysis;

/// <summary>
/// Identification par l'IA du langage d'un fichier que la détection n'a pas reconnu. Les corrections de l'utilisateur les plus
/// proches sont fournies comme exemples. La réponse n'est retenue qu'au-dessus d'un seuil de confiance, et n'est jamais
/// enregistrée comme exemple (seul l'utilisateur enseigne, pour éviter qu'une erreur de l'IA ne s'auto-renforce).
/// </summary>
public sealed class AiLanguageIdentifier(ILlmProvider provider, string model)
{
    public const double MinConfidence = 0.75;
    private const int MaxSampleChars = 4000;
    private const int MaxExampleChars = 600;

    private static readonly string Schema = BuildSchema();

    public async Task<LanguageDetection?> IdentifyAsync(string content, IEnumerable<(ScriptLanguage Language, string Sample)> examples, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        var tag = "file_" + Convert.ToHexStringLower(System.Security.Cryptography.RandomNumberGenerator.GetBytes(6));
        var languages = string.Join(", ", Enum.GetValues<ScriptLanguage>().Where(l => l != ScriptLanguage.Unknown));
        var system = Strings.Format("Ai.Lang.System", tag, languages);

        var sb = new StringBuilder();
        foreach (var (language, sample) in examples.Take(3))
        {
            sb.AppendLine(Strings.Format("Ai.Lang.Example", language));
            sb.AppendLine(Neutralize(Head(SecretRedactor.Redact(sample), MaxExampleChars), tag));
            sb.AppendLine("---");
        }

        sb.Append('<').Append(tag).AppendLine(">");
        sb.AppendLine(Neutralize(Head(SecretRedactor.Redact(content), MaxSampleChars), tag));
        sb.Append("</").Append(tag).AppendLine(">");

        var completion = await provider.CompleteAsync(new LlmRequest(model, system, sb.ToString(), 0, 128, JsonOutput: true, Schema, 4096), ct).ConfigureAwait(false);
        return Parse(completion.Text);
    }

    internal static LanguageDetection? Parse(string text)
    {
        var json = AiResponseParser.ExtractJsonObject(text);
        if (json is null)
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 8 });
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("language", out var l) || l.ValueKind != JsonValueKind.String
                || !Enum.TryParse<ScriptLanguage>(l.GetString(), ignoreCase: true, out var language)
                || language == ScriptLanguage.Unknown
                || !Enum.IsDefined(language)
                || int.TryParse(l.GetString(), out _))
            {
                return null;
            }

            var confidence = root.TryGetProperty("confidence", out var c) && c.TryGetDouble(out var v) ? Math.Clamp(v, 0, 1) : 0;
            return confidence < MinConfidence ? null : new LanguageDetection(language, Math.Round(Math.Min(confidence, 0.8), 2), DetectionMethod.Ai);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string Head(string text, int max) => text.Length <= max ? text : text[..max];

    private static string Neutralize(string text, string tag) => text.Replace(tag, "file_xxxx", StringComparison.OrdinalIgnoreCase);

    private static string BuildSchema()
    {
        var names = Enum.GetValues<ScriptLanguage>().Where(l => l != ScriptLanguage.Unknown).Select(l => $"\"{l}\"").Append("\"Unknown\"");
        return $$"""
            {
              "type": "object",
              "properties": {
                "language": { "type": "string", "enum": [{{string.Join(", ", names)}}] },
                "confidence": { "type": "number" }
              },
              "required": ["language", "confidence"],
              "additionalProperties": false
            }
            """;
    }
}
