using ScriptDeepView.AI.Analysis;
using ScriptDeepView.Analyzers;
using ScriptDeepView.Core.Archives;
using ScriptDeepView.Core.Hashing;
using ScriptDeepView.Core.Model;
using ScriptDeepView.Core.Signatures;

namespace ScriptDeepView.Application;

/// <summary>Raison pour laquelle un aperçu n'est pas disponible.</summary>
public enum PreviewUnavailable
{
    None,
    InArchive,
    NotFound,
    TooLarge,
    Binary,
    Unreadable,
}

/// <summary>Contenu d'un script à afficher, secrets masqués.</summary>
/// <param name="Text">Texte affichable ; <c>null</c> si indisponible.</param>
/// <param name="Reason">Raison de l'indisponibilité.</param>
/// <param name="Changed">Le fichier a été modifié depuis le scan (SHA-256 différent).</param>
public sealed record ScriptPreviewResult(string? Text, PreviewUnavailable Reason, bool Changed)
{
    /// <summary>Empreinte du contenu lu.</summary>
    public string? Sha256 { get; init; }
}

/// <summary>
/// Lecture d'un script pour l'afficher (jamais pour l'exécuter). Les secrets sont masqués comme dans les rapports.
/// Les entrées d'archives ne sont pas extraites (leur contenu n'est pas conservé en base).
/// </summary>
public static class ScriptPreview
{
    public const long DefaultMaxBytes = 2 * 1024 * 1024;

    public static async Task<ScriptPreviewResult> LoadAsync(string path, string? expectedSha256, StaticAnalyzer analyzer, long maxBytes = DefaultMaxBytes, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(analyzer);
        if (path.Contains(ArchiveExplorer.Separator, StringComparison.Ordinal))
        {
            return new(null, PreviewUnavailable.InArchive, false);
        }

        try
        {
            var info = new FileInfo(path);
            if (!info.Exists)
            {
                return new(null, PreviewUnavailable.NotFound, false);
            }

            if (info.Length > maxBytes)
            {
                return new(null, PreviewUnavailable.TooLarge, false);
            }

            var data = await File.ReadAllBytesAsync(info.FullName, ct).ConfigureAwait(false);
            var text = TextDecoder.Decode(data, path)?.Text;
            if (text is null)
            {
                return new(null, PreviewUnavailable.Binary, false);
            }

            var sha256 = FileHasher.Sha256(data);
            var changed = expectedSha256 is not null && !string.Equals(sha256, expectedSha256, StringComparison.Ordinal);
            return new(SecretRedactor.Redact(analyzer.Masker.Mask(SignatureBlock.Strip(text))), PreviewUnavailable.None, changed) { Sha256 = sha256 };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new(null, PreviewUnavailable.Unreadable, false);
        }
    }
}
