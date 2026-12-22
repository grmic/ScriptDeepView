using System.Net;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ScriptDeepView.AI.Models;

namespace ScriptDeepView.Application.Updates;

/// <summary>Version publiée plus récente que l'application.</summary>
/// <param name="Version">Numéro, sans « v ».</param>
/// <param name="Notes">Nouveautés, en texte brut.</param>
/// <param name="Page">Page de la release sur GitHub.</param>
/// <param name="Asset">Fichier pour ce système ; <c>null</c> s'il n'est pas (encore) publié.</param>
public sealed record AvailableUpdate(Version Version, string Notes, Uri Page, UpdateAsset? Asset);

/// <summary>Fichier d'une release et liste des empreintes publiée avec lui.</summary>
public sealed record UpdateAsset(string Name, long Size, Uri Download, Uri Checksums);

/// <summary>
/// Recherche de mise à jour, uniquement à la demande de l'utilisateur : lit la dernière release publique du dépôt sur GitHub.
/// Aucune donnée n'est envoyée, hormis le nom et la version de l'application. Le fichier téléchargé est comparé au SHA-256 publié ; il n'est jamais lancé.
/// </summary>
public sealed partial class UpdateService : IDisposable
{
    private const string Repository = "grmic/ScriptDeepView";
    private const string ChecksumsName = "SHA256SUMS.txt";
    private const int MaxRedirects = 5;
    private const int MaxJsonBytes = 2 * 1024 * 1024;
    private const int MaxChecksumsBytes = 64 * 1024;
    private const int MaxNotesLength = 20_000;
    private const long MaxAssetBytes = 1024L * 1024 * 1024;

    private readonly HttpClient _http;
    private readonly Version _current;
    private readonly string? _runtime;

    public UpdateService(HttpMessageHandler? handler = null, string? currentVersion = null, string? runtime = null)
    {
        _http = handler is null
            ? new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, ConnectTimeout = TimeSpan.FromSeconds(20) })
            : new HttpClient(handler, disposeHandler: false);
        _http.Timeout = Timeout.InfiniteTimeSpan;
        _current = ParseVersion((currentVersion ?? ScanService.ToolVersion).Split('-')[0]) ?? new Version(0, 0, 0);
        _runtime = runtime ?? CurrentRuntime;
        _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("ScriptDeepView", _current.ToString()));
    }

    /// <summary>Système des fichiers publiés ; <c>null</c> si aucun ne convient à cette machine.</summary>
    internal static string? CurrentRuntime => RuntimeInformation.OSArchitecture switch
    {
        // Windows sur ARM exécute les programmes x64.
        Architecture.X64 or Architecture.Arm64 when OperatingSystem.IsWindows() => "win-x64",
        Architecture.Arm64 when OperatingSystem.IsMacOS() => "osx-arm64",
        Architecture.X64 when OperatingSystem.IsLinux() => "linux-x64",
        _ => null,
    };

    /// <summary>Hôtes de GitHub, en HTTPS, seuls autorisés (redirections comprises).</summary>
    public static bool IsAllowedHost(Uri uri) =>
        uri.Scheme == Uri.UriSchemeHttps
        && uri.IsDefaultPort
        && string.IsNullOrEmpty(uri.UserInfo)
        && (uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase)
            || uri.Host.Equals("api.github.com", StringComparison.OrdinalIgnoreCase)
            || uri.Host.EndsWith(".githubusercontent.com", StringComparison.OrdinalIgnoreCase));

    /// <summary>Renvoie la dernière version publiée si elle est plus récente, sinon <c>null</c>.</summary>
    public async Task<AvailableUpdate?> CheckAsync(CancellationToken ct = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        byte[] json;
        try
        {
            using var response = await OpenAsync(new Uri($"https://api.github.com/repos/{Repository}/releases/latest"), notFoundAllowed: true, timeout.Token).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return null; // Aucune release publiée.
            }

            json = await ReadLimitedAsync(response, MaxJsonBytes, timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new HttpRequestException("GitHub : délai dépassé.");
        }

        using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 16 });
        var root = document.RootElement;
        var tag = Text(root, "tag_name");
        if (tag is null || ParseVersion(tag) is not { } version)
        {
            throw new InvalidDataException("GitHub : version publiée illisible.");
        }

        return version <= _current
            ? null
            : new AvailableUpdate(version, CleanNotes(Text(root, "body")), new Uri($"https://github.com/{Repository}/releases/tag/v{version}"), FindAsset(root, version));
    }

    /// <summary>Télécharge le fichier et vérifie son empreinte.</summary>
    /// <exception cref="InvalidDataException">Empreinte absente ou différente.</exception>
    public async Task DownloadAsync(UpdateAsset asset, string target, IProgress<DownloadProgress>? progress = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(asset);
        string sums;
        using (var response = await OpenAsync(asset.Checksums, notFoundAllowed: false, ct).ConfigureAwait(false))
        {
            sums = Encoding.UTF8.GetString(await ReadLimitedAsync(response, MaxChecksumsBytes, ct).ConfigureAwait(false));
        }

        var expected = FindChecksum(sums, asset.Name)
            ?? throw new InvalidDataException($"{ChecksumsName} : {asset.Name} ?");
        using var download = await OpenAsync(asset.Download, notFoundAllowed: false, ct).ConfigureAwait(false);
        var full = Path.GetFullPath(target);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        await VerifiedDownload.SaveAsync(download, full, expected, asset.Size, asset.Size, progress, ct).ConfigureAwait(false);
    }

    /// <summary>Empreinte d'un fichier dans une liste au format de <c>sha256sum</c>.</summary>
    internal static string? FindChecksum(string sums, string name)
    {
        foreach (var line in sums.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = line.Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts.Length == 2 && parts[1].TrimStart('*') == name && parts[0].Length == 64 && parts[0].All(char.IsAsciiHexDigit))
            {
                return parts[0];
            }
        }

        return null;
    }

    /// <summary>Lit « v1.2.3 » ; les préversions (« -beta.1 ») ne sont pas proposées.</summary>
    internal static Version? ParseVersion(string text)
    {
        var match = VersionPattern().Match(text);
        return match.Success && Version.TryParse(match.Groups[1].Value, out var v) ? v : null;
    }

    private UpdateAsset? FindAsset(JsonElement root, Version version)
    {
        if (_runtime is null || !root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var name = $"ScriptDeepView-{version}-{_runtime}" + (_runtime.StartsWith("linux", StringComparison.Ordinal) ? ".tar.gz" : ".zip");
        (Uri Url, long Size)? file = null;
        Uri? checksums = null;
        foreach (var asset in assets.EnumerateArray())
        {
            if (!Uri.TryCreate(Text(asset, "browser_download_url"), UriKind.Absolute, out var url) || !IsAllowedHost(url))
            {
                continue;
            }

            var assetName = Text(asset, "name");
            if (assetName == ChecksumsName)
            {
                checksums = url;
            }
            else if (assetName == name && asset.TryGetProperty("size", out var s) && s.TryGetInt64(out var size) && size is > 0 and <= MaxAssetBytes)
            {
                file = (url, size);
            }
        }

        return file is { } f && checksums is not null ? new UpdateAsset(name, f.Size, f.Url, checksums) : null;
    }

    private static string? Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    /// <summary>Retire la mise en forme Markdown et les caractères de contrôle : les notes sont affichées en texte brut.</summary>
    internal static string CleanNotes(string? notes)
    {
        var text = (notes ?? string.Empty).ReplaceLineEndings("\n");
        text = Markdown().Replace(text, string.Empty);
        text = new string([.. text.Where(c => c == '\n' || (!char.IsControl(c) && char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.Format))]).Trim();
        return text.Length > MaxNotesLength ? text[..MaxNotesLength] + "…" : text;
    }

    /// <summary>Suit les redirections en vérifiant chaque hôte.</summary>
    private async Task<HttpResponseMessage> OpenAsync(Uri uri, bool notFoundAllowed, CancellationToken ct)
    {
        for (var i = 0; i <= MaxRedirects; i++)
        {
            if (!IsAllowedHost(uri))
            {
                throw new InvalidDataException($"Hôte refusé : {uri.Host}");
            }

            var response = await _http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if ((int)response.StatusCode is >= 300 and < 400 && response.Headers.Location is { } location)
            {
                response.Dispose();
                uri = location.IsAbsoluteUri ? location : new Uri(uri, location);
                continue;
            }

            if (response.IsSuccessStatusCode || (notFoundAllowed && response.StatusCode == HttpStatusCode.NotFound))
            {
                return response;
            }

            var code = (int)response.StatusCode;
            response.Dispose();
            throw new HttpRequestException($"GitHub : HTTP {code}.");
        }

        throw new InvalidDataException("GitHub : trop de redirections.");
    }

    private static async Task<byte[]> ReadLimitedAsync(HttpResponseMessage response, int limit, CancellationToken ct)
    {
        var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using (stream.ConfigureAwait(false))
        {
            var buffer = new byte[limit + 1];
            var read = await stream.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, ct).ConfigureAwait(false);
            return read > limit ? throw new InvalidDataException("GitHub : réponse trop volumineuse.") : buffer[..read];
        }
    }

    public void Dispose() => _http.Dispose();

    [GeneratedRegex(@"^v?(\d{1,6}\.\d{1,6}\.\d{1,6})$")]
    private static partial Regex VersionPattern();

    [GeneratedRegex(@"^#{1,6}\s+|\*\*|`", RegexOptions.Multiline)]
    private static partial Regex Markdown();
}
