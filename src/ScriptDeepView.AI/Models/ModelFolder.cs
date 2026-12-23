namespace ScriptDeepView.AI.Models;

/// <summary>Changement du dossier des modèles : contrôle du dossier et déplacement des modèles déjà téléchargés.</summary>
public static class ModelFolder
{
    /// <summary>Modèles du catalogue présents dans <paramref name="source"/> et absents de <paramref name="target"/>. Les autres fichiers ne sont pas concernés.</summary>
    public static IReadOnlyList<CatalogModel> Movable(string source, string target) =>
        [.. ModelCatalog.Models.Where(m => File.Exists(ModelDownloader.PathFor(m, source)) && !File.Exists(ModelDownloader.PathFor(m, target)))];

    /// <summary>Vérifie que le dossier existe et qu'un fichier peut y être créé.</summary>
    /// <exception cref="IOException">Dossier absent ou écriture impossible.</exception>
    /// <exception cref="UnauthorizedAccessException">Écriture refusée.</exception>
    public static void CheckWritable(string folder)
    {
        var probe = Path.Combine(folder, $".sdv-{Guid.NewGuid():N}.tmp");
        using var file = new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
    }

    /// <summary>
    /// Déplace des modèles. Sur le même disque, ils sont renommés ; sinon copiés, puis les originaux sont supprimés après
    /// <paramref name="activate"/>, qui met le nouveau dossier en service. En cas d'échec ou d'annulation, rien ne change.
    /// </summary>
    /// <returns>Originaux copiés mais impossibles à supprimer (ouverts par un autre programme).</returns>
    public static async Task<IReadOnlyList<string>> MoveAsync(
        IReadOnlyList<CatalogModel> models, string source, string target, Action activate, IProgress<DownloadProgress>? progress = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(models);
        ArgumentNullException.ThrowIfNull(activate);
        var files = models.Select(m => (From: ModelDownloader.PathFor(m, source), To: ModelDownloader.PathFor(m, target))).ToList();
        var rename = SameVolume(source, target);
        var total = files.Sum(f => new FileInfo(f.From).Length);
        if (!rename && FreeSpace(target) is { } free && free < total)
        {
            throw new IOException(Core.Localization.Strings.Format("Ai.MoveNoSpace", Gib(total), Gib(free)));
        }

        var done = new List<(string From, string To)>();
        try
        {
            long copied = 0;
            foreach (var file in files)
            {
                ct.ThrowIfCancellationRequested();
                if (rename)
                {
                    File.Move(file.From, file.To);
                }
                else
                {
                    copied = await CopyAsync(file.From, file.To, copied, total, progress, ct).ConfigureAwait(false);
                }

                done.Add(file);
            }

            activate();
        }
        catch
        {
            foreach (var (from, to) in done)
            {
                if (rename)
                {
                    File.Move(to, from);
                }
                else
                {
                    File.Delete(to);
                }
            }

            throw;
        }

        return rename ? [] : [.. done.Select(f => f.From).Where(f => !TryDelete(f))];
    }

    private static async Task<long> CopyAsync(string from, string to, long copied, long total, IProgress<DownloadProgress>? progress, CancellationToken ct)
    {
        var partial = to + ".part";
        try
        {
            var input = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.Read, 1, FileOptions.Asynchronous | FileOptions.SequentialScan);
            await using (input.ConfigureAwait(false))
            {
                var output = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None, 1, FileOptions.Asynchronous);
                await using (output.ConfigureAwait(false))
                {
                    var buffer = new byte[4 << 20];
                    int read;
                    while ((read = await input.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                    {
                        await output.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                        copied += read;
                        progress?.Report(new DownloadProgress(copied, total));
                    }

                    // L'original sera supprimé : les données doivent être sur le disque.
                    output.Flush(flushToDisk: true);
                    if (output.Length != input.Length)
                    {
                        throw new IOException(Core.Localization.Strings.Format("Ai.MoveIncomplete", to));
                    }
                }
            }

            File.Move(partial, to);
            return copied;
        }
        catch
        {
            File.Delete(partial);
            throw;
        }
    }

    /// <summary>
    /// Vrai si un fichier peut passer d'un dossier à l'autre par simple renommage. Essai avec un dossier vide :
    /// <see cref="Directory.Move"/> refuse un changement de disque, alors que <see cref="File.Move(string, string)"/> copierait sans avancement.
    /// </summary>
    private static bool SameVolume(string source, string target)
    {
        var name = $".sdv-{Guid.NewGuid():N}.tmp";
        var from = Path.Combine(source, name);
        var to = Path.Combine(target, name);
        try
        {
            Directory.CreateDirectory(from);
            Directory.Move(from, to);
            Directory.Delete(to);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (Directory.Exists(from))
            {
                Directory.Delete(from);
            }

            return false;
        }
    }

    /// <summary>Place libre ; <c>null</c> si elle est inconnue (partage réseau Windows).</summary>
    private static long? FreeSpace(string folder)
    {
        try
        {
            return new DriveInfo(Path.GetFullPath(folder)).AvailableFreeSpace;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static bool TryDelete(string path)
    {
        try
        {
            File.Delete(path);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static string Gib(long bytes) => (bytes / (double)ModelCatalog.GiB).ToString("0.0", Core.Localization.Strings.EffectiveCulture);
}
