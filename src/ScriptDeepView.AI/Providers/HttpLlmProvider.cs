using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ScriptDeepView.AI.Providers;

/// <summary>Options communes aux fournisseurs HTTP.</summary>
public sealed record HttpProviderOptions
{
    /// <summary>Adresse de base du service.</summary>
    public required string BaseUrl { get; init; }

    /// <summary>Autorise une adresse non locale.</summary>
    public bool AllowRemote { get; init; }

    /// <summary>Délai maximal d'une génération (les gros modèles sur CPU sont lents).</summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>Taille maximale d'une réponse lue (protection mémoire).</summary>
    public int MaxResponseBytes { get; init; } = 4 * 1024 * 1024;

    /// <summary>Jeton d'accès éventuel (en-tête <c>Authorization: Bearer</c>), jamais écrit dans les journaux ni la base.</summary>
    public string? ApiKey { get; init; }
}

/// <summary>Base des fournisseurs HTTP : adresse validée, pas de redirection, réponses bornées, erreurs explicites.</summary>
public abstract class HttpLlmProvider : ILlmProvider, IDisposable
{
    private static readonly JsonDocumentOptions DocumentOptions = new() { MaxDepth = 64 };

    private readonly HttpClient _http;
    private readonly bool _ownsClient;
    private readonly int _maxResponseBytes;

    protected HttpLlmProvider(HttpProviderOptions options, HttpMessageHandler? handler)
    {
        ArgumentNullException.ThrowIfNull(options);
        BaseUri = EndpointPolicy.Validate(options.BaseUrl, options.AllowRemote);
        IsLocal = EndpointPolicy.IsLoopback(BaseUri);
        _maxResponseBytes = options.MaxResponseBytes;

        // Pas de redirection : une redirection vers un autre hôte enverrait le contenu des scripts ailleurs.
        _ownsClient = true;
        _http = handler is null
            ? new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, UseProxy = !IsLocal, ConnectTimeout = TimeSpan.FromSeconds(10) })
            : new HttpClient(handler, disposeHandler: false);
        _http.BaseAddress = BaseUri;
        _http.Timeout = options.Timeout;
        _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("ScriptDeepView", "0.2"));
        if (!string.IsNullOrEmpty(options.ApiKey))
        {
            _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", options.ApiKey);
        }
    }

    public abstract string Id { get; }

    public abstract string DisplayName { get; }

    public Uri BaseUri { get; }

    public bool IsLocal { get; }

    public async Task<bool> IsAvailableAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(TimeSpan.FromSeconds(3));
            await ListModelsAsync(cts.Token).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex) when (ex is LlmException or HttpRequestException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }

    public abstract Task<IReadOnlyList<LlmModelInfo>> ListModelsAsync(CancellationToken cancellationToken = default);

    public async Task<LlmCompletion> CompleteAsync(LlmRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var sw = Stopwatch.StartNew();
        var result = await CompleteCoreAsync(request, cancellationToken).ConfigureAwait(false);
        return result with { Duration = sw.Elapsed };
    }

    protected abstract Task<LlmCompletion> CompleteCoreAsync(LlmRequest request, CancellationToken cancellationToken);

    protected Task<JsonDocument> GetJsonAsync(string relativePath, CancellationToken ct) =>
        SendAsync(new HttpRequestMessage(HttpMethod.Get, relativePath), ct);

    protected Task<JsonDocument> PostJsonAsync(string relativePath, JsonNode body, CancellationToken ct)
    {
        var message = new HttpRequestMessage(HttpMethod.Post, relativePath)
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        return SendAsync(message, ct);
    }

    private async Task<JsonDocument> SendAsync(HttpRequestMessage message, CancellationToken ct)
    {
        using (message)
        {
            HttpResponseMessage response;
            try
            {
                response = await _http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            }
            catch (HttpRequestException ex)
            {
                throw new LlmException($"{DisplayName} injoignable ({BaseUri}) : {ex.Message}", ex);
            }
            catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
            {
                throw new LlmException($"{DisplayName} : délai dépassé.", ex);
            }

            using (response)
            {
                var bytes = await ReadBoundedAsync(response.Content, ct).ConfigureAwait(false);
                if ((int)response.StatusCode is >= 300 and < 400)
                {
                    throw new LlmException($"{DisplayName} : redirection refusée ({(int)response.StatusCode}).");
                }

                if (!response.IsSuccessStatusCode)
                {
                    throw new LlmException($"{DisplayName} : HTTP {(int)response.StatusCode} {ExtractError(bytes)}".TrimEnd(), new HttpRequestException(null, null, response.StatusCode));
                }

                try
                {
                    return JsonDocument.Parse(bytes, DocumentOptions);
                }
                catch (JsonException ex)
                {
                    throw new LlmException($"{DisplayName} : réponse JSON invalide.", ex);
                }
            }
        }
    }

    /// <summary>Lit le corps sans dépasser <see cref="HttpProviderOptions.MaxResponseBytes"/>.</summary>
    private async Task<byte[]> ReadBoundedAsync(HttpContent content, CancellationToken ct)
    {
        if (content.Headers.ContentLength is { } declared && declared > _maxResponseBytes)
        {
            throw new LlmException($"{DisplayName} : réponse trop volumineuse ({declared} octets).");
        }

        var stream = await content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using (stream.ConfigureAwait(false))
        {
            using var buffer = new MemoryStream();
            var chunk = new byte[81920];
            int read;
            while ((read = await stream.ReadAsync(chunk, ct).ConfigureAwait(false)) > 0)
            {
                if (buffer.Length + read > _maxResponseBytes)
                {
                    throw new LlmException($"{DisplayName} : réponse trop volumineuse (> {_maxResponseBytes} octets).");
                }

                buffer.Write(chunk, 0, read);
            }

            return buffer.ToArray();
        }
    }

    /// <summary>Message d'erreur renvoyé par le service (champ <c>error</c> ou <c>error.message</c>), tronqué.</summary>
    private static string ExtractError(byte[] body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body, DocumentOptions);
            if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("error", out var e))
            {
                var text = e.ValueKind switch
                {
                    JsonValueKind.String => e.GetString(),
                    JsonValueKind.Object when e.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String => m.GetString(),
                    _ => null,
                };
                return Truncate(text ?? string.Empty, 300);
            }
        }
        catch (JsonException)
        {
        }

        return string.Empty;
    }

    internal static string Truncate(string text, int max) => text.Length <= max ? text : text[..max] + "…";

    internal static bool IsStatus(LlmException ex, HttpStatusCode code) =>
        ex.InnerException is HttpRequestException { StatusCode: { } s } && s == code;

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
        if (disposing && _ownsClient)
        {
            _http.Dispose();
        }
    }
}
