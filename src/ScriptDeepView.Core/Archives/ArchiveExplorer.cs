using ScriptDeepView.Core.Detection;
using SharpCompress.Archives;
using SharpCompress.Common;
using SharpCompress.Readers;

namespace ScriptDeepView.Core.Archives;

/// <summary>Script extrait d'une archive.</summary>
/// <param name="VirtualPath">Chemin affiché : <c>archive.zip!/dossier/script.ps1</c> (imbrication : <c>a.zip!/b.tgz!/…</c>).</param>
/// <param name="Content">Contenu brut.</param>
/// <param name="LastWriteTimeUtc">Date de modification enregistrée dans l'archive, si présente.</param>
public sealed record ArchiveEntryFile(string VirtualPath, byte[] Content, DateTime? LastWriteTimeUtc);

/// <summary>Problème rencontré pendant l'exploration (archive corrompue, chiffrée, limite atteinte…).</summary>
public sealed record ArchiveWarning(string Path, ArchiveWarningKind Kind, string? Detail = null);

public enum ArchiveWarningKind
{
    Unreadable,
    Encrypted,
    DepthLimit,
    EntryLimit,
    SizeLimit,
    TotalSizeLimit,
    CompressionRatio,
}

/// <summary>
/// Explore une archive (zip, 7z, tar, gzip, bzip2, xz, rar…) et renvoie les scripts qu'elle contient,
/// y compris dans les archives imbriquées. Protégé contre les bombes de décompression (taille, ratio, nombre
/// d'entrées, profondeur) ; aucune écriture sur disque, donc pas de risque de traversée de chemin.
/// </summary>
public sealed class ArchiveExplorer
{
    /// <summary>Séparateur entre le chemin d'une archive et le chemin interne.</summary>
    public const string Separator = "!/";

    private readonly ArchiveOptions _options;
    private readonly long _maxScriptBytes;
    private readonly bool _includeExtensionless;

    public ArchiveExplorer(ArchiveOptions options, long maxScriptBytes, bool includeExtensionless)
    {
        _options = options;
        _maxScriptBytes = maxScriptBytes;
        _includeExtensionless = includeExtensionless;
    }

    /// <summary>Explore une archive présente sur disque.</summary>
    public IEnumerable<ArchiveEntryFile> Explore(string archivePath, ICollection<ArchiveWarning> warnings, CancellationToken ct = default)
    {
        var budget = new Budget(_options.MaxTotalUncompressedBytes);
        var results = new List<ArchiveEntryFile>();
        try
        {
            using var stream = File.OpenRead(archivePath);
            ExploreStream(stream, archivePath, Path.GetFileName(archivePath), 1, budget, results, warnings, ct);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            warnings.Add(new ArchiveWarning(archivePath, ArchiveWarningKind.Unreadable, ex.Message));
        }

        return results;
    }

    private void ExploreStream(
        Stream stream,
        string displayPath,
        string fileName,
        int depth,
        Budget budget,
        List<ArchiveEntryFile> results,
        ICollection<ArchiveWarning> warnings,
        CancellationToken ct)
    {
        if (depth > _options.MaxDepth)
        {
            warnings.Add(new ArchiveWarning(displayPath, ArchiveWarningKind.DepthLimit));
            return;
        }

        try
        {
            if (!TryExploreWithReader(stream, displayPath, fileName, depth, budget, results, warnings, ct))
            {
                stream.Position = 0;
                using var archive = ArchiveFactory.OpenArchive(stream, new ReaderOptions { LeaveStreamOpen = true });
                var entries = archive.Entries.Select(e => new EntryHandle(e, e.OpenEntryStream));
                ProcessEntries(entries, displayPath, fileName, depth, budget, results, warnings, ct);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            warnings.Add(new ArchiveWarning(displayPath, ArchiveWarningKind.Unreadable, ex.Message));
        }
    }

    /// <summary>
    /// Lecture séquentielle (zip, tar, tar.gz/bz2/xz, rar). Renvoie <c>false</c> si le format exige un accès
    /// aléatoire (7z) : l'appelant bascule alors sur <see cref="ArchiveFactory"/>.
    /// </summary>
    private bool TryExploreWithReader(Stream stream, string displayPath, string fileName, int depth, Budget budget, List<ArchiveEntryFile> results, ICollection<ArchiveWarning> warnings, CancellationToken ct)
    {
        IReader reader;
        try
        {
            reader = ReaderFactory.OpenReader(stream, new ReaderOptions { LeaveStreamOpen = true });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return false;
        }

        using (reader)
        {
            ProcessEntries(ReaderEntries(reader), displayPath, fileName, depth, budget, results, warnings, ct);
        }

        return true;
    }

    private static IEnumerable<EntryHandle> ReaderEntries(IReader reader)
    {
        while (reader.MoveToNextEntry())
        {
            yield return new EntryHandle(reader.Entry, reader.OpenEntryStream);
        }
    }

    private void ProcessEntries(
        IEnumerable<EntryHandle> entries,
        string displayPath,
        string fileName,
        int depth,
        Budget budget,
        List<ArchiveEntryFile> results,
        ICollection<ArchiveWarning> warnings,
        CancellationToken ct)
    {
        var count = 0;
        foreach (var handle in entries)
        {
            ct.ThrowIfCancellationRequested();
            var entry = handle.Entry;
            if (entry.IsDirectory || !string.IsNullOrEmpty(entry.LinkTarget))
            {
                continue;
            }

            if (++count > _options.MaxEntries)
            {
                warnings.Add(new ArchiveWarning(displayPath, ArchiveWarningKind.EntryLimit));
                return;
            }

            var name = NormalizeEntryName(entry.Key, fileName);
            var entryPath = displayPath + Separator + name;
            if (entry.IsEncrypted)
            {
                warnings.Add(new ArchiveWarning(entryPath, ArchiveWarningKind.Encrypted));
                continue;
            }

            var ext = Path.GetExtension(name);
            var isArchive = ext.Length > 0 && ArchiveOptions.IsArchiveExtension(ext);
            var isScript = ext.Length == 0 || LanguageCatalog.IsShebangOnlyExtension(ext) ? _includeExtensionless : LanguageCatalog.IsKnownExtension(ext);
            if (!isArchive && !isScript)
            {
                continue;
            }

            var limit = isArchive ? _options.MaxNestedArchiveBytes : _maxScriptBytes;
            if (entry.Size > limit)
            {
                if (isArchive)
                {
                    warnings.Add(new ArchiveWarning(entryPath, ArchiveWarningKind.SizeLimit));
                }

                continue;
            }

            var data = ReadBounded(handle, limit, entryPath, budget, warnings);
            if (data is null)
            {
                if (budget.Exhausted)
                {
                    return;
                }

                continue;
            }

            if (!isArchive && ext.Length > 0 && LanguageCatalog.IsShebangOnlyExtension(ext) && !Shebang.StartsWithShebang(data))
            {
                continue;
            }

            if (isArchive)
            {
                using var nested = new MemoryStream(data, writable: false);
                ExploreStream(nested, entryPath, Path.GetFileName(name), depth + 1, budget, results, warnings, ct);
                if (budget.Exhausted)
                {
                    return;
                }
            }
            else if (data.Length > 0)
            {
                results.Add(new ArchiveEntryFile(entryPath, data, entry.LastModifiedTime?.ToUniversalTime()));
            }
        }
    }

    private byte[]? ReadBounded(EntryHandle handle, long limit, string entryPath, Budget budget, ICollection<ArchiveWarning> warnings)
    {
        var entry = handle.Entry;
        using var source = handle.Open();
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        long total = 0;
        int read;
        while ((read = source.Read(chunk, 0, chunk.Length)) > 0)
        {
            total += read;
            if (total > limit)
            {
                // La taille annoncée dans l'en-tête était fausse : on ne lui fait pas confiance.
                warnings.Add(new ArchiveWarning(entryPath, ArchiveWarningKind.SizeLimit));
                return null;
            }

            if (!budget.TryConsume(read))
            {
                warnings.Add(new ArchiveWarning(entryPath, ArchiveWarningKind.TotalSizeLimit));
                return null;
            }

            if (entry.CompressedSize > 0 && total > 1024 * 1024 && total / (double)entry.CompressedSize > _options.MaxCompressionRatio)
            {
                warnings.Add(new ArchiveWarning(entryPath, ArchiveWarningKind.CompressionRatio));
                return null;
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }

    /// <summary>
    /// Normalise le nom d'une entrée : séparateurs « / », suppression des segments « . » et « .. » et des racines.
    /// Une entrée gzip sans nom prend le nom de l'archive sans son extension.
    /// </summary>
    internal static string NormalizeEntryName(string? key, string archiveFileName)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            var stem = Path.GetFileNameWithoutExtension(archiveFileName);
            var ext = Path.GetExtension(archiveFileName).ToLowerInvariant();
            return ext is ".tgz" or ".tbz" or ".tbz2" or ".txz" ? stem + ".tar" : stem;
        }

        var segments = key.Replace('\\', '/')
            .Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Where(s => s is not "." and not ".." && !s.EndsWith(':'));
        var normalized = string.Join('/', segments);
        return normalized.Length == 0 ? "_" : normalized;
    }

    private sealed record EntryHandle(IEntry Entry, Func<Stream> Open);

    private sealed class Budget(long max)
    {
        private long _remaining = max;

        public bool Exhausted => _remaining < 0;

        public bool TryConsume(long bytes)
        {
            _remaining -= bytes;
            return _remaining >= 0;
        }
    }
}
