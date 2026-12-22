using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;

namespace ScriptDeepView.AI.Models;

/// <summary>Avancement d'un téléchargement.</summary>
public sealed record DownloadProgress(long Received, long? Total);

/// <summary>
/// Téléchargement d'un modèle GGUF du catalogue depuis Hugging Face, uniquement en HTTPS et vers les hôtes de Hugging Face
/// (redirections vérifiées une à une). Le fichier est écrit dans un fichier temporaire, son SHA-256 est comparé à celui
/// qu'annonce Hugging Face (en-tête <c>X-Linked-Etag</c>), puis il est renommé. En cas d'écart, il est supprimé.
/// </summary>
public sealed class ModelDownloader : IDisposable
{
    private const int MaxRedirects = 5;

    private readonly HttpClient _http;

    public ModelDownloader(HttpMessageHandler? handler = null)
    {
        _http = handler is null
            ? new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, ConnectTimeout = TimeSpan.FromSeconds(20) })
            : new HttpClient(handler, disposeHandler: false);
        _http.Timeout = Timeout.InfiniteTimeSpan;
        _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("ScriptDeepView", "0.2"));
    }

    /// <summary>Dossier des modèles du moteur embarqué.</summary>
    public static string DefaultModelsDirectory
    {
        get
        {
            var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create);
            return Path.Combine(root, "ScriptDeepView", "models");
        }
    }

    /// <summary>Chemin local d'un modèle du catalogue.</summary>
    public static string PathFor(CatalogModel model, string modelsDirectory) =>
        Path.Combine(modelsDirectory, SafeFileName(model.FileName));

    /// <summary>Vrai pour les hôtes de Hugging Face (et son CDN), seuls autorisés.</summary>
    public static bool IsAllowedHost(Uri uri) =>
        uri.Scheme == Uri.UriSchemeHttps
        && string.IsNullOrEmpty(uri.UserInfo)
        && (uri.Host.Equals("huggingface.co", StringComparison.OrdinalIgnoreCase)
            || uri.Host.EndsWith(".huggingface.co", StringComparison.OrdinalIgnoreCase)
            || uri.Host.Equals("hf.co", StringComparison.OrdinalIgnoreCase)
            || uri.Host.EndsWith(".hf.co", StringComparison.OrdinalIgnoreCase));

    public static Uri SourceUri(CatalogModel model) =>
        new($"https://huggingface.co/{model.HuggingFaceRepo}/resolve/main/{Uri.EscapeDataString(model.FileName)}");

    public async Task<string> DownloadAsync(CatalogModel model, string modelsDirectory, IProgress<DownloadProgress>? progress = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(model);
        Directory.CreateDirectory(modelsDirectory);
        var target = PathFor(model, modelsDirectory);
        var partial = target + ".part";

        var (response, expectedSha, expectedSize) = await OpenAsync(SourceUri(model), ct).ConfigureAwait(false);
        using (response)
        {
            if (expectedSha is null)
            {
                throw new InvalidDataException("Hugging Face n'a pas fourni l'empreinte SHA-256 du fichier : téléchargement refusé.");
            }

            // Limite de taille : celle annoncée, sinon celle du catalogue (+5 %) ; protège le disque d'un flux sans fin.
            var limit = expectedSize ?? (long)(model.SizeBytes * 1.05);
            var total = response.Content.Headers.ContentLength ?? expectedSize;
            if (total is { } t && t > limit)
            {
                throw new InvalidDataException($"Taille inattendue : {t} octets (attendu au plus {limit}).");
            }

            string actual;
            try
            {
            var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            await using (stream.ConfigureAwait(false))
            {
                var file = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20, FileOptions.Asynchronous);
                await using (file.ConfigureAwait(false))
                {
                    using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                    var buffer = new byte[1 << 20];
                    long received = 0;
                    long lastReport = 0;
                    int read;
                    while ((read = await stream.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                    {
                        received += read;
                        if (received > limit)
                        {
                            throw new InvalidDataException($"Le fichier dépasse la taille attendue ({limit} octets).");
                        }

                        sha.AppendData(buffer, 0, read);
                        await file.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                        if (received - lastReport >= 8 << 20)
                        {
                            lastReport = received;
                            progress?.Report(new DownloadProgress(received, total));
                        }
                    }

                    progress?.Report(new DownloadProgress(received, total));
                    actual = Convert.ToHexStringLower(sha.GetHashAndReset());
                }
            }
            }
            catch
            {
                // Téléchargement interrompu ou refusé : pas de fichier partiel laissé sur le disque.
                File.Delete(partial);
                throw;
            }

            if (!string.Equals(actual, expectedSha, StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(partial);
                throw new InvalidDataException($"Empreinte SHA-256 incorrecte : {actual} au lieu de {expectedSha}. Fichier supprimé.");
            }

            File.Move(partial, target, overwrite: true);
            return target;
        }
    }

    /// <summary>Supprime un téléchargement interrompu.</summary>
    public static void CleanupPartial(CatalogModel model, string modelsDirectory)
    {
        var partial = PathFor(model, modelsDirectory) + ".part";
        if (File.Exists(partial))
        {
            File.Delete(partial);
        }
    }

    /// <summary>Suit les redirections en vérifiant chaque hôte, et relève l'empreinte et la taille annoncées.</summary>
    private async Task<(HttpResponseMessage Response, string? Sha, long? Size)> OpenAsync(Uri uri, CancellationToken ct)
    {
        string? sha = null;
        long? size = null;
        for (var hop = 0; hop <= MaxRedirects; hop++)
        {
            if (!IsAllowedHost(uri))
            {
                throw new InvalidDataException($"Hôte de téléchargement refusé : {uri.Scheme}://{uri.Host}");
            }

            var response = await _http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            sha ??= ReadSha(response);
            size ??= ReadLong(response, "X-Linked-Size");

            if (response.StatusCode is HttpStatusCode.Redirect or HttpStatusCode.MovedPermanently or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect or HttpStatusCode.SeeOther)
            {
                var location = response.Headers.Location;
                response.Dispose();
                if (location is null)
                {
                    throw new InvalidDataException("Redirection sans destination.");
                }

                uri = location.IsAbsoluteUri ? location : new Uri(uri, location);
                continue;
            }

            if (!response.IsSuccessStatusCode)
            {
                var code = (int)response.StatusCode;
                response.Dispose();
                throw new HttpRequestException($"Téléchargement impossible : HTTP {code}.");
            }

            return (response, sha, size);
        }

        throw new InvalidDataException("Trop de redirections.");
    }

    /// <summary>Lit l'empreinte (64 caractères hexadécimaux) de <c>X-Linked-Etag</c>, à défaut de <c>ETag</c>.</summary>
    internal static string? ReadSha(HttpResponseMessage response)
    {
        foreach (var name in new[] { "X-Linked-Etag", "ETag" })
        {
            if (response.Headers.TryGetValues(name, out var values))
            {
                var v = values.FirstOrDefault()?.Trim();
                if (v is null)
                {
                    continue;
                }

                if (v.StartsWith("W/", StringComparison.Ordinal))
                {
                    v = v[2..];
                }

                v = v.Trim('"');
                if (v.Length == 64 && v.All(Uri.IsHexDigit))
                {
                    return v.ToLowerInvariant();
                }
            }
        }

        return null;
    }

    private static long? ReadLong(HttpResponseMessage response, string header) =>
        response.Headers.TryGetValues(header, out var values) && long.TryParse(values.FirstOrDefault(), out var v) && v > 0 ? v : null;

    private static string SafeFileName(string name)
    {
        var file = Path.GetFileName(name);
        if (file.Length == 0 || file != name || file.Contains("..", StringComparison.Ordinal) || !file.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException($"Nom de fichier de modèle invalide : {name}", nameof(name));
        }

        return file;
    }

    public void Dispose() => _http.Dispose();
}
