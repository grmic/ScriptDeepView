using System.Security.Cryptography;

namespace ScriptDeepView.AI.Models;

/// <summary>
/// Écrit une réponse HTTP dans un fichier temporaire <c>.part</c>, compare son SHA-256 à celui attendu, puis le renomme.
/// En cas d'écart, d'erreur ou d'annulation, rien ne reste sur le disque.
/// </summary>
public static class VerifiedDownload
{
    public static async Task SaveAsync(HttpResponseMessage response, string target, string expectedSha, long limit, long? total, IProgress<DownloadProgress>? progress, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(response);
        var partial = target + ".part";
        try
        {
            string actual;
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

            if (!string.Equals(actual, expectedSha, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"Empreinte SHA-256 incorrecte : {actual} au lieu de {expectedSha}. Fichier supprimé.");
            }

            File.Move(partial, target, overwrite: true);
        }
        catch
        {
            File.Delete(partial);
            throw;
        }
    }
}
