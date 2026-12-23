using ScriptDeepView.Core.Model;

namespace ScriptDeepView.Analyzers;

/// <summary>Reconnaît les lignes de commentaire, ignorées par les règles ligne à ligne.</summary>
internal static class CommentSyntax
{
    public static bool IsCommentLine(ScriptLanguage language, ReadOnlySpan<char> line)
    {
        var t = line.TrimStart();
        if (t.IsEmpty)
        {
            return false;
        }

        return language switch
        {
            ScriptLanguage.PowerShell or ScriptLanguage.Bash or ScriptLanguage.Sh or ScriptLanguage.Zsh
                or ScriptLanguage.Python or ScriptLanguage.Perl or ScriptLanguage.Ruby
                or ScriptLanguage.Fish or ScriptLanguage.Csh or ScriptLanguage.Tcl
                or ScriptLanguage.Awk or ScriptLanguage.Sed or ScriptLanguage.R => t[0] == '#',
            ScriptLanguage.AutoIt => t[0] == ';',
            ScriptLanguage.AutoHotkey => t[0] == ';' || t.StartsWith("/*") || t.StartsWith("*/"),
            ScriptLanguage.JavaScript or ScriptLanguage.TypeScript or ScriptLanguage.Groovy => t.StartsWith("//") || t.StartsWith("/*") || t.StartsWith("*"),
            ScriptLanguage.Php => t.StartsWith("//") || t[0] == '#' || t.StartsWith("/*") || t.StartsWith("*"),
            ScriptLanguage.Batch => t.StartsWith("::") || t.StartsWith("rem ", StringComparison.OrdinalIgnoreCase) || t.Equals("rem", StringComparison.OrdinalIgnoreCase) || t.StartsWith("@rem ", StringComparison.OrdinalIgnoreCase),
            ScriptLanguage.VBScript => t[0] == '\'' || t.StartsWith("rem ", StringComparison.OrdinalIgnoreCase),
            ScriptLanguage.Lua or ScriptLanguage.AppleScript => t.StartsWith("--"),
            ScriptLanguage.CSharp or ScriptLanguage.C or ScriptLanguage.Cpp or ScriptLanguage.Rust => t.StartsWith("//") || IsBlockCommentLine(t),
            _ => false,
        };
    }

    /// <summary>
    /// Ligne entièrement dans un commentaire <c>/* … */</c>. Du code placé après la fin du commentaire est analysé, tout comme
    /// <c>*pointeur = valeur;</c> qui commence aussi par une étoile.
    /// </summary>
    private static bool IsBlockCommentLine(ReadOnlySpan<char> line)
    {
        if (!line.StartsWith("/*") && !line.StartsWith("*/") && !line.StartsWith("* ") && !line.StartsWith("**") && !line.SequenceEqual("*"))
        {
            return false;
        }

        // « **p = 0; » est du code, « ***** » est un cadre de commentaire.
        if (line.StartsWith("**") && line.TrimStart('*') is { IsEmpty: false } rest && rest[0] is not (' ' or '/'))
        {
            return false;
        }

        var end = line.IndexOf("*/");
        return end < 0 || line[(end + 2)..].IsWhiteSpace() || line[(end + 2)..].TrimStart().StartsWith("//");
    }
}
