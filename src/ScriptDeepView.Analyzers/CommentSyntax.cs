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
            ScriptLanguage.Basic => IsBasicRemark(t),
            ScriptLanguage.Pascal => IsPascalComment(t),
            ScriptLanguage.AsmX86 or ScriptLanguage.AsmZ80 => t[0] is ';' or '#' || t.StartsWith("//") || IsBlockCommentLine(t),
            ScriptLanguage.Asm68000 => t[0] is ';' or '|' || line[0] == '*' || t.StartsWith("//") || IsBlockCommentLine(t),
            ScriptLanguage.Logo => t[0] == ';',
            _ => false,
        };
    }

    /// <summary>Ligne entièrement en commentaire : <c>{ … }</c> suivi de code est analysé, <c>{$I-}</c> est une directive.</summary>
    private static bool IsPascalComment(ReadOnlySpan<char> line)
    {
        if (line.StartsWith("//"))
        {
            return true;
        }

        var brace = line[0] == '{' && !line.StartsWith("{$");
        if (!brace && !line.StartsWith("(*"))
        {
            return false;
        }

        var end = brace ? line.IndexOf('}') : line.IndexOf("*)");
        return end < 0 || line[(end + (brace ? 1 : 2))..].IsWhiteSpace();
    }

    /// <summary><c>10 REM texte</c>, <c>10 ' texte</c> ou, sans numéro, <c>REM texte</c> (mais pas une variable nommée <c>REMISE</c>).</summary>
    private static bool IsBasicRemark(ReadOnlySpan<char> line)
    {
        var code = line.TrimStart("0123456789").TrimStart(" \t:");
        var numbered = code.Length < line.Length;
        return code is ['\'', ..]
            || (code.StartsWith("REM", StringComparison.OrdinalIgnoreCase) && (numbered || code.Length == 3 || !char.IsLetterOrDigit(code[3])));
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
