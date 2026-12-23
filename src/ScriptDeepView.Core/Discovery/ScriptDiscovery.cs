using System.Collections.Concurrent;
using System.IO.Enumeration;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Microsoft.Extensions.FileSystemGlobbing;
using ScriptDeepView.Core.Detection;

namespace ScriptDeepView.Core.Discovery;

/// <summary>
/// Parcourt les emplacements donnés et produit les fichiers susceptibles d'être des scripts.
/// Chaque racine est parcourue en parallèle ; les doublons (racines imbriquées) sont éliminés.
/// </summary>
public sealed class ScriptDiscovery
{
    private static readonly StringComparer PathComparer =
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private readonly DiscoveryOptions _options;
    private readonly HashSet<string> _excludedDirs;
    private readonly Matcher? _excludeMatcher;

    public ScriptDiscovery(DiscoveryOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
        _excludedDirs = new HashSet<string>(options.ExcludedDirectoryNames, StringComparer.OrdinalIgnoreCase);
        if (options.ExcludePatterns.Count > 0)
        {
            _excludeMatcher = new Matcher(StringComparison.OrdinalIgnoreCase);
            _excludeMatcher.AddIncludePatterns(options.ExcludePatterns);
        }
    }

    /// <summary>Nombre d'entrées ignorées faute de droits d'accès ou à cause d'erreurs d'E/S.</summary>
    public int InaccessibleCount => _inaccessible;

    private int _inaccessible;

    public async IAsyncEnumerable<DiscoveredFile> DiscoverAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var channel = Channel.CreateBounded<DiscoveredFile>(new BoundedChannelOptions(1024)
        {
            SingleReader = true,
            SingleWriter = false,
        });
        var seen = new ConcurrentDictionary<string, byte>(PathComparer);

        var producers = _options.Roots
            .Select(r => (Path: Path.GetFullPath(r.Path), Depth: r.MaxDepth ?? _options.MaxDepth))
            .DistinctBy(r => r.Path, PathComparer)
            .Select(root => Task.Run(() => ProduceAsync(root.Path, root.Depth, channel.Writer, seen, cancellationToken), cancellationToken))
            .ToArray();

        var completion = Task.WhenAll(producers).ContinueWith(
            t => channel.Writer.TryComplete(t.Exception?.GetBaseException()),
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);

        await foreach (var file in channel.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
        {
            yield return file;
        }

        await completion.ConfigureAwait(false);
    }

    private async Task ProduceAsync(string root, int? maxDepth, ChannelWriter<DiscoveredFile> writer, ConcurrentDictionary<string, byte> seen, CancellationToken ct)
    {
        if (File.Exists(root))
        {
            var info = new FileInfo(root);
            var isArchive = _options.Archives.Enabled && Archives.ArchiveOptions.IsArchiveExtension(info.Extension);
            if ((isArchive || info.Length <= _options.MaxFileSizeBytes) && seen.TryAdd(info.FullName, 0))
            {
                await writer.WriteAsync(new DiscoveredFile(info.FullName, Path.GetDirectoryName(info.FullName) ?? root, info.Length, info.LastWriteTimeUtc), ct).ConfigureAwait(false);
            }

            return;
        }

        if (!Directory.Exists(root))
        {
            Interlocked.Increment(ref _inaccessible);
            return;
        }

        var enumerationOptions = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            ReturnSpecialDirectories = false,
            AttributesToSkip = BuildAttributesToSkip(),
            MaxRecursionDepth = maxDepth is { } d ? Math.Max(0, d) : int.MaxValue,
        };

        var enumerable = new FileSystemEnumerable<DiscoveredFile>(
            root,
            (ref FileSystemEntry entry) => new DiscoveredFile(entry.ToFullPath(), root, entry.Length, entry.LastWriteTimeUtc.UtcDateTime),
            enumerationOptions)
        {
            ShouldIncludePredicate = (ref FileSystemEntry entry) => !entry.IsDirectory && IsCandidate(ref entry, root),
            ShouldRecursePredicate = (ref FileSystemEntry entry) => !_excludedDirs.Contains(entry.FileName.ToString()) && !(_options.SkipBuildOutput && IsBuildOutput(ref entry)),
        };

        using var enumerator = enumerable.GetEnumerator();
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            DiscoveredFile current;
            try
            {
                if (!enumerator.MoveNext())
                {
                    break;
                }

                current = enumerator.Current;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Interlocked.Increment(ref _inaccessible);
                break;
            }

            if (seen.TryAdd(current.FullPath, 0))
            {
                await writer.WriteAsync(current, ct).ConfigureAwait(false);
            }
        }
    }

    private FileAttributes BuildAttributesToSkip()
    {
        var attributes = FileAttributes.Device | FileAttributes.Offline;
        if (!_options.FollowSymlinks)
        {
            attributes |= FileAttributes.ReparsePoint;
        }

        if (!_options.IncludeHidden)
        {
            attributes |= FileAttributes.Hidden;
        }

        return attributes;
    }

    /// <summary>Dossier de compilation, reconnu à son nom et au fichier de projet placé à côté.</summary>
    private static bool IsBuildOutput(ref FileSystemEntry entry)
    {
        var name = entry.FileName;
        var dotnet = name.Equals("bin", StringComparison.OrdinalIgnoreCase) || name.Equals("obj", StringComparison.OrdinalIgnoreCase);
        if (!dotnet && !name.Equals("target", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        try
        {
            var parent = entry.Directory.ToString();
            return dotnet
                ? Directory.EnumerateFiles(parent, "*.??proj").Any(f => Path.GetExtension(f).ToLowerInvariant() is ".csproj" or ".fsproj" or ".vbproj")
                : File.Exists(Path.Combine(parent, "Cargo.toml"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private bool IsAdditional(ReadOnlySpan<char> ext)
    {
        foreach (var e in _options.AdditionalExtensions)
        {
            if (ext.Equals(e, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private bool IsCandidate(ref FileSystemEntry entry, string root)
    {
        if (entry.Length == 0)
        {
            return false;
        }

        var name = entry.FileName;
        var ext = Path.GetExtension(name);
        var isArchive = _options.Archives.Enabled && !ext.IsEmpty && Archives.ArchiveOptions.IsArchiveExtension(ext);
        if (entry.Length > (isArchive ? long.MaxValue : _options.MaxFileSizeBytes))
        {
            return false;
        }

        bool candidate = ext.IsEmpty || LanguageCatalog.IsShebangOnlyExtension(ext)
            ? _options.IncludeExtensionlessFiles
            : LanguageCatalog.Extensions.GetAlternateLookup<ReadOnlySpan<char>>().ContainsKey(ext)
              || (_options.Archives.Enabled && Archives.ArchiveOptions.IsArchiveExtension(ext))
              || IsAdditional(ext);

        if (!candidate)
        {
            return false;
        }

        // .txt et autres extensions génériques : retenus seulement s'ils commencent par un shebang.
        if (!ext.IsEmpty && LanguageCatalog.IsShebangOnlyExtension(ext) && !Shebang.FileStartsWithShebang(entry.ToFullPath()))
        {
            return false;
        }

        if (_excludeMatcher is not null)
        {
            var relative = Path.GetRelativePath(root, entry.ToFullPath()).Replace('\\', '/');
            if (_excludeMatcher.Match(relative).HasMatches)
            {
                return false;
            }
        }

        return true;
    }
}
