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
            _ => false,
        };
    }
}
