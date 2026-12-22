using System.Security.Cryptography;

namespace ScriptDeepView.Core.Hashing;

/// <summary>Calcul d'empreintes SHA-256 utilisées pour ne pas réanalyser un fichier inchangé.</summary>
public static class FileHasher
{
    public static string Sha256(ReadOnlySpan<byte> data) => Convert.ToHexStringLower(SHA256.HashData(data));

    public static async Task<string> Sha256Async(Stream stream, CancellationToken cancellationToken = default)
    {
        var hash = await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
        return Convert.ToHexStringLower(hash);
    }
}
