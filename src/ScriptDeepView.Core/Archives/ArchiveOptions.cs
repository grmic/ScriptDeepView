namespace ScriptDeepView.Core.Archives;

/// <summary>
/// Paramètres et garde-fous de l'exploration des archives. Les entrées ne sont jamais écrites sur le disque :
/// elles sont lues en mémoire, dans les limites ci-dessous.
/// </summary>
public sealed class ArchiveOptions
{
    /// <summary>Extensions reconnues comme archives (les doubles extensions comme .tar.gz sont gérées par imbrication).</summary>
    public static IReadOnlySet<string> Extensions { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".zip", ".7z", ".tar", ".gz", ".tgz", ".bz2", ".tbz", ".tbz2", ".xz", ".txz", ".rar", ".jar", ".nupkg", ".whl", ".vsix",
    };

    /// <summary>Active l'exploration des archives (désactivée par défaut).</summary>
    public bool Enabled { get; init; }

    /// <summary>Profondeur maximale d'imbrication (une archive dans une archive = 2). Un .tar.gz compte pour 2.</summary>
    public int MaxDepth { get; init; } = 4;

    /// <summary>Nombre maximal d'entrées examinées par archive.</summary>
    public int MaxEntries { get; init; } = 10_000;

    /// <summary>Taille maximale d'une archive imbriquée chargée en mémoire, en octets.</summary>
    public long MaxNestedArchiveBytes { get; init; } = 64L * 1024 * 1024;

    /// <summary>Volume décompressé maximal par archive de premier niveau (toutes imbrications comprises), en octets.</summary>
    public long MaxTotalUncompressedBytes { get; init; } = 512L * 1024 * 1024;

    /// <summary>Taux de compression au-delà duquel une entrée est considérée comme une bombe de décompression.</summary>
    public double MaxCompressionRatio { get; init; } = 200;

    public static bool IsArchiveExtension(string extension) => Extensions.Contains(extension);

    public static bool IsArchiveExtension(ReadOnlySpan<char> extension) =>
        Extensions.Contains(extension.ToString());
}
