using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ScriptDeepView.AI.Providers;

/// <summary>
/// Fournisseur compatible avec l'API OpenAI (<c>/v1/models</c>, <c>/v1/chat/completions</c>) : LM Studio par défaut
/// (<c>http://localhost:1234/v1</c>), utilisable aussi avec llama.cpp server, vLLM, LocalAI…
/// </summary>
public sealed class OpenAiCompatibleProvider : HttpLlmProvider
{
    public const string LmStudioUrl = "http://localhost:1234/v1";

    private volatile bool _schemaUnsupported;

    public OpenAiCompatibleProvider(HttpProviderOptions options, string id = "lmstudio", string displayName = "LM Studio", HttpMessageHandler? handler = null)
        : base(options, handler)
    {
        Id = id;
        DisplayName = displayName;
    }

    public override string Id { get; }

    public override string DisplayName { get; }

    public override async Task<IReadOnlyList<LlmModelInfo>> ListModelsAsync(CancellationToken cancellationToken = default)
    {
        using var doc = await GetJsonAsync("models", cancellationToken).ConfigureAwait(false);
        var list = new List<LlmModelInfo>();
        if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array)
        {
            foreach (var m in data.EnumerateArray())
            {
                if (m.ValueKind == JsonValueKind.Object && m.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String)
                {
                    var name = id.GetString()!;
                    // LM Studio liste aussi les modèles d'embeddings, inutilisables ici.
                    if (!name.Contains("embed", StringComparison.OrdinalIgnoreCase))
                    {
                        list.Add(new LlmModelInfo(name));
                    }
                }
            }
        }

        return list;
    }

    protected override async Task<LlmCompletion> CompleteCoreAsync(LlmRequest request, CancellationToken cancellationToken)
    {
        try
        {
            return await ChatAsync(request, useSchema: !_schemaUnsupported, cancellationToken).ConfigureAwait(false);
        }
        catch (LlmException ex) when (!_schemaUnsupported && request.JsonSchema is not null && IsStatus(ex, HttpStatusCode.BadRequest))
        {
            // Serveur sans sortie structurée : le prompt demande déjà du JSON, la réponse sera validée.
            _schemaUnsupported = true;
            return await ChatAsync(request, useSchema: false, cancellationToken).ConfigureAwait(false);
        }
    }

    internal static JsonObject BuildBody(LlmRequest request, bool useSchema)
    {
        var body = new JsonObject
        {
            ["model"] = request.Model,
            ["stream"] = false,
            ["temperature"] = request.Temperature,
            ["max_tokens"] = request.MaxTokens,
            ["messages"] = new JsonArray(
                new JsonObject { ["role"] = "system", ["content"] = request.SystemPrompt },
                new JsonObject { ["role"] = "user", ["content"] = request.UserPrompt }),
        };

        if (useSchema && request.JsonSchema is { } schema)
        {
            body["response_format"] = new JsonObject
            {
                ["type"] = "json_schema",
                ["json_schema"] = new JsonObject
                {
                    ["name"] = "script_analysis",
                    ["strict"] = true,
                    ["schema"] = JsonNode.Parse(schema),
                },
            };
        }

        return body;
    }

    private async Task<LlmCompletion> ChatAsync(LlmRequest request, bool useSchema, CancellationToken ct)
    {
        using var doc = await PostJsonAsync("chat/completions", BuildBody(request, useSchema), ct).ConfigureAwait(false);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("choices", out var choices)
            || choices.ValueKind != JsonValueKind.Array
            || choices.GetArrayLength() == 0)
        {
            throw new LlmException($"{DisplayName} : réponse sans contenu.");
        }

        var first = choices[0];
        if (first.ValueKind != JsonValueKind.Object
            || !first.TryGetProperty("message", out var message)
            || message.ValueKind != JsonValueKind.Object
            || !message.TryGetProperty("content", out var content)
            || content.ValueKind != JsonValueKind.String)
        {
            throw new LlmException($"{DisplayName} : réponse sans contenu.");
        }

        int? promptTokens = null;
        int? completionTokens = null;
        if (root.TryGetProperty("usage", out var usage) && usage.ValueKind == JsonValueKind.Object)
        {
            promptTokens = usage.TryGetProperty("prompt_tokens", out var p) && p.TryGetInt32(out var pv) ? pv : null;
            completionTokens = usage.TryGetProperty("completion_tokens", out var c) && c.TryGetInt32(out var cv) ? cv : null;
        }

        return new LlmCompletion(content.GetString()!, promptTokens, completionTokens, TimeSpan.Zero);
    }
}
