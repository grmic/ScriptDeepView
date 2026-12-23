namespace ScriptDeepView.Core.Model;

/// <summary>Contenu d'un script prêt à être analysé.</summary>
public sealed class ScriptSource
{
    private string[]? _lines;

    public ScriptSource(string path, string content, ScriptLanguage language)
    {
        Path = path;
        Content = content;
        Language = language;
    }

    public string Path { get; }

    public string Content { get; }

    public ScriptLanguage Language { get; }

    /// <summary>Dialecte établi par le format du fichier, pour un programme BASIC enregistré sous forme binaire.</summary>
    public Vintage.BasicDialect Dialect { get; init; }

    /// <summary>Signature du fichier ; <c>null</c> si elle n'a pas été contrôlée (autre langage, texte sans fichier).</summary>
    public Signatures.ScriptSignature? Signature { get; init; }

    /// <summary>Lignes du script (séparateurs \n, \r\n et \r).</summary>
    public IReadOnlyList<string> Lines => _lines ??= SplitLines(Content);

    private static string[] SplitLines(string content)
    {
        var lines = content.ReplaceLineEndings("\n").Split('\n');
        return lines.Length > 1 && lines[^1].Length == 0 ? lines[..^1] : lines;
    }
}
