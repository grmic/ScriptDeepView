using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ScriptDeepView.AI.Providers;

/// <summary>Fournisseur Ollama (API native <c>/api/tags</c>, <c>/api/chat</c>). Adresse par défaut : <c>http://localhost:11434</c>.</summary>
public sealed class OllamaProvider : HttpLlmProvider
{
    public const string DefaultUrl = "http://localhost:11434";

    private volatile bool _thinkUnsupported;

    public OllamaProvider(HttpProviderOptions options, HttpMessageHandler? handler = null)
        : base(options, handler)
    {
    }

    public override string Id => "ollama";

    public override string DisplayName => "Ollama";

    public override async Task<IReadOnlyList<LlmModelInfo>> ListModelsAsync(CancellationToken cancellationToken = default)
    {
        using var doc = await GetJsonAsync("api/tags", cancellationToken).ConfigureAwait(false);
        var list = new List<LlmModelInfo>();
        if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("models", out var models) && models.ValueKind == JsonValueKind.Array)
        {
            foreach (var m in models.EnumerateArray())
            {
                if (m.ValueKind == JsonValueKind.Object && m.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String)
                {
                    long? size = m.TryGetProperty("size", out var s) && s.TryGetInt64(out var v) ? v : null;
                    list.Add(new LlmModelInfo(name.GetString()!, null, size));
                }
            }
        }

        return list;
    }

    protected override async Task<LlmCompletion> CompleteCoreAsync(LlmRequest request, CancellationToken cancellationToken)
    {
        try
        {
            return await ChatAsync(request, think: !_thinkUnsupported, cancellationToken).ConfigureAwait(false);
        }
        catch (LlmException ex) when (!_thinkUnsupported && IsStatus(ex, HttpStatusCode.BadRequest) && ex.Message.Contains("think", StringComparison.OrdinalIgnoreCase))
        {
            // Modèle sans option de raisonnement : on réessaie sans le paramètre « think ».
            _thinkUnsupported = true;
            return await ChatAsync(request, think: false, cancellationToken).ConfigureAwait(false);
        }
    }

    internal static JsonObject BuildBody(LlmRequest request, bool sendThink)
    {
        var options = new JsonObject
        {
            ["temperature"] = request.Temperature,
            ["num_predict"] = request.MaxTokens,
        };
        if (request.ContextLength is { } ctx)
        {
            // Sans num_ctx, Ollama tronque silencieusement les longs scripts (contexte par défaut réduit).
            options["num_ctx"] = ctx;
        }

        var body = new JsonObject
        {
            ["model"] = request.Model,
            ["stream"] = false,
            ["keep_alive"] = "10m",
            ["messages"] = new JsonArray(
                new JsonObject { ["role"] = "system", ["content"] = request.SystemPrompt },
                new JsonObject { ["role"] = "user", ["content"] = request.UserPrompt }),
            ["options"] = options,
        };

        if (sendThink)
        {
            // Analyse structurée : le raisonnement explicite allonge fortement la réponse sans gain notable.
            body["think"] = false;
        }

        if (request.JsonSchema is { } schema)
        {
            body["format"] = JsonNode.Parse(schema);
        }
        else if (request.JsonOutput)
        {
            body["format"] = "json";
        }

        return body;
    }

    private async Task<LlmCompletion> ChatAsync(LlmRequest request, bool think, CancellationToken ct)
    {
        using var doc = await PostJsonAsync("api/chat", BuildBody(request, think), ct).ConfigureAwait(false);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("message", out var message)
            || message.ValueKind != JsonValueKind.Object
            || !message.TryGetProperty("content", out var content)
            || content.ValueKind != JsonValueKind.String)
        {
            throw new LlmException("Ollama : réponse sans contenu.");
        }

        int? promptTokens = root.TryGetProperty("prompt_eval_count", out var p) && p.TryGetInt32(out var pv) ? pv : null;
        int? completionTokens = root.TryGetProperty("eval_count", out var c) && c.TryGetInt32(out var cv) ? cv : null;
        return new LlmCompletion(content.GetString()!, promptTokens, completionTokens, TimeSpan.Zero)
        {
            // Durée en nanosecondes.
            GenerationDuration = root.TryGetProperty("eval_duration", out var d) && d.TryGetInt64(out var ns) && ns > 0 ? TimeSpan.FromMilliseconds(ns / 1e6) : null,
        };
    }
}
