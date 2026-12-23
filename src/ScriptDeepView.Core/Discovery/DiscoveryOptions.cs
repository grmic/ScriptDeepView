namespace ScriptDeepView.Core.Discovery;

/// <summary>Paramètres de la découverte des scripts.</summary>
public sealed record DiscoveryOptions
{
    /// <summary>Dossiers par défaut ignorés (gestion de version, dépendances, caches).</summary>
    public static IReadOnlyList<string> DefaultExcludedDirectories { get; } =
        [".git", ".svn", ".hg", "node_modules", "__pycache__", ".venv", "venv", ".tox", ".idea", ".vs", "CMakeFiles"];

    /// <summary>Emplacements à parcourir (dossiers ou fichiers), chacun avec sa profondeur éventuelle.</summary>
    public IList<ScanRoot> Roots { get; init; } = [];

    /// <summary>
    /// Profondeur maximale par défaut, appliquée aux racines qui n'en précisent pas :
    /// 0 = uniquement le dossier lui-même, 1 = plus ses sous-dossiers directs, <c>null</c> = illimitée.
    /// </summary>
    public int? MaxDepth { get; init; }

    /// <summary>Options d'exploration des archives (désactivée par défaut).</summary>
    public Archives.ArchiveOptions Archives { get; init; } = new();

    /// <summary>Noms de dossiers ignorés (comparaison sans tenir compte de la casse).</summary>
    public IList<string> ExcludedDirectoryNames { get; init; } = [.. DefaultExcludedDirectories];

    /// <summary>
    /// Ignore les dossiers produits par une compilation : <c>bin</c> et <c>obj</c> à côté d'un projet .NET, <c>target</c> à côté d'un
    /// <c>Cargo.toml</c>. Ailleurs, un dossier <c>bin</c> est parcouru normalement : il contient souvent des scripts.
    /// </summary>
    public bool SkipBuildOutput { get; init; } = true;

    /// <summary>Motifs glob d'exclusion relatifs à la racine (ex. <c>**/tests/**</c>, <c>*.min.js</c>).</summary>
    public IList<string> ExcludePatterns { get; init; } = [];

    /// <summary>Taille maximale d'un fichier analysé, en octets.</summary>
    public long MaxFileSizeBytes { get; init; } = 5 * 1024 * 1024;

    /// <summary>Extensions supplémentaires à examiner (apprises à partir des corrections de l'utilisateur), avec le point.</summary>
    public IReadOnlyCollection<string> AdditionalExtensions { get; init; } = [];

    /// <summary>Examine aussi les fichiers sans extension (détection par shebang).</summary>
    public bool IncludeExtensionlessFiles { get; init; } = true;

    /// <summary>Parcourt les dossiers cachés.</summary>
    public bool IncludeHidden { get; init; } = true;

    /// <summary>Suit les liens symboliques et points d'analyse (désactivé par défaut pour éviter les boucles).</summary>
    public bool FollowSymlinks { get; init; }
}

/// <summary>Emplacement à scanner.</summary>
/// <param name="Path">Dossier ou fichier.</param>
/// <param name="MaxDepth">Profondeur maximale propre à cet emplacement ; <c>null</c> = valeur par défaut des options.</param>
public sealed record ScanRoot(string Path, int? MaxDepth = null)
{
    public static implicit operator ScanRoot(string path) => new(path);
}
