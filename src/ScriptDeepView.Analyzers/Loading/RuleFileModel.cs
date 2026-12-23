namespace ScriptDeepView.Analyzers.Loading;

/// <summary>Contenu d'un fichier de règles YAML (voir docs/regles-yaml.md).</summary>
internal sealed class RuleFileModel
{
    public int Version { get; set; }

    public List<RuleModel>? Rules { get; set; }

    /// <summary>Identifiants de règles à désactiver (fichiers utilisateur).</summary>
    public List<string>? Disable { get; set; }
}

/// <summary>Une règle telle qu'écrite dans le fichier YAML.</summary>
internal sealed class RuleModel
{
    public string? Id { get; set; }

    public string? Category { get; set; }

    public string? Severity { get; set; }

    public List<string>? Languages { get; set; }

    /// <summary><c>regex</c> (défaut), <c>missing</c> ou <c>builtin</c>.</summary>
    public string? Type { get; set; }

    public string? Pattern { get; set; }

    public bool IgnoreCase { get; set; }

    public string? ExcludeLine { get; set; }

    public string? SkipIfFile { get; set; }

    public string? RequireFile { get; set; }

    public bool IncludeComments { get; set; }

    /// <summary>Un seul constat par fichier, même si le motif s'y répète.</summary>
    public bool Once { get; set; }

    public bool Secret { get; set; }

    public int? MinLines { get; set; }

    public string? Implementation { get; set; }

    public bool Enabled { get; set; } = true;

    public Dictionary<string, string>? Title { get; set; }

    public Dictionary<string, string>? Fix { get; set; }
}
