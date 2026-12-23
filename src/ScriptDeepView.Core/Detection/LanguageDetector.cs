using System.Text.RegularExpressions;
using ScriptDeepView.Core.Model;

namespace ScriptDeepView.Core.Detection;

/// <summary>
/// Détermine le langage d'un script à partir, par ordre de priorité, du shebang, de l'extension
/// puis d'heuristiques sur le contenu.
/// </summary>
public sealed partial class LanguageDetector
{
    private static readonly (ScriptLanguage Language, Regex Pattern, int Weight)[] ContentSignals =
    [
        (ScriptLanguage.Php, PhpOpenTag(), 10),
        (ScriptLanguage.Batch, BatchEchoOff(), 8),
        (ScriptLanguage.Batch, BatchCommands(), 3),
        (ScriptLanguage.PowerShell, PowerShellCmdlets(), 4),
        (ScriptLanguage.PowerShell, PowerShellParam(), 4),
        (ScriptLanguage.Python, PythonImports(), 3),
        (ScriptLanguage.Python, PythonDef(), 3),
        (ScriptLanguage.Python, PythonMain(), 6),
        (ScriptLanguage.Bash, BashIdioms(), 4),
        (ScriptLanguage.Sh, ShIdioms(), 2),
        (ScriptLanguage.JavaScript, JsIdioms(), 3),
        (ScriptLanguage.VBScript, VbsIdioms(), 5),
        (ScriptLanguage.Perl, PerlIdioms(), 5),
        (ScriptLanguage.Ruby, RubyIdioms(), 3),
        (ScriptLanguage.Lua, LuaIdioms(), 3),
        (ScriptLanguage.AppleScript, AppleScriptIdioms(), 6),
        (ScriptLanguage.AutoIt, AutoItIdioms(), 6),
        (ScriptLanguage.AutoHotkey, AutoHotkeyIdioms(), 6),
        (ScriptLanguage.Fish, FishIdioms(), 5),
        (ScriptLanguage.Tcl, TclIdioms(), 4),
        (ScriptLanguage.CSharp, CSharpIdioms(), 4),
        (ScriptLanguage.C, CIdioms(), 4),
        (ScriptLanguage.Rust, RustIdioms(), 4),
    ];

    /// <summary>Détecte le langage d'un script.</summary>
    /// <param name="path">Chemin du fichier (utilisé pour l'extension).</param>
    /// <param name="content">Contenu texte du fichier.</param>
    public LanguageDetection Detect(string path, string content)
    {
        var interpreter = Shebang.GetInterpreter(content);
        if (interpreter is not null)
        {
            var (name, _) = Shebang.SplitVersion(interpreter);
            if (LanguageCatalog.Interpreters.TryGetValue(name, out var fromShebang))
            {
                return new LanguageDetection(fromShebang, 0.95, DetectionMethod.Shebang);
            }
        }

        var ext = Path.GetExtension(path);
        if (!string.IsNullOrEmpty(ext) && LanguageCatalog.Extensions.TryGetValue(ext, out var fromExt))
        {
            // Un en-tête .h peut aussi être du C++ ou de l'Objective-C, qui ne sont pas pris en charge.
            return fromExt == ScriptLanguage.C && ext.Equals(".h", StringComparison.OrdinalIgnoreCase) && IsCppOrObjectiveC(content)
                ? LanguageDetection.Unknown
                : new LanguageDetection(fromExt, 0.9, DetectionMethod.Extension);
        }

        // Fichier texte générique sans shebang connu : pas d'heuristique de contenu (trop de faux positifs).
        if (LanguageCatalog.IsShebangOnlyExtension(ext))
        {
            return LanguageDetection.Unknown;
        }

        return DetectFromContent(content);
    }

    private static LanguageDetection DetectFromContent(string content)
    {
        // Limite l'analyse heuristique aux premiers 16 Ko.
        var sample = content.Length > 16_384 ? content[..16_384] : content;
        var scores = new Dictionary<ScriptLanguage, int>();
        foreach (var (language, pattern, weight) in ContentSignals)
        {
            var count = Math.Min(pattern.Count(sample), 5);
            if (count > 0)
            {
                scores[language] = scores.GetValueOrDefault(language) + (count * weight);
            }
        }

        if (scores.Count == 0)
        {
            return LanguageDetection.Unknown;
        }

        var ordered = scores.OrderByDescending(kv => kv.Value).ToList();
        var best = ordered[0];
        if (best.Value < 6 || (best.Key == ScriptLanguage.C && IsCppOrObjectiveC(content)))
        {
            return LanguageDetection.Unknown;
        }

        var second = ordered.Count > 1 ? ordered[1].Value : 0;
        var confidence = Math.Clamp(0.4 + ((best.Value - second) / (double)(best.Value + 10)), 0.4, 0.8);
        return new LanguageDetection(best.Key, Math.Round(confidence, 2), DetectionMethod.Content);
    }

    /// <summary>
    /// Syntaxe propre au C++ ou à l'Objective-C. Le bloc <c>#ifdef __cplusplus</c> des en-têtes C (<c>extern "C" {</c>) n'en est pas une.
    /// </summary>
    private static bool IsCppOrObjectiveC(string content) =>
        CppIdioms().IsMatch(content.Length > 65_536 ? content[..65_536] : content);

    [GeneratedRegex(@"^[ \t]*(using\s+namespace\s+\w|(inline\s+)?namespace(\s+[\w:]+)?\s*\{?\s*$|template\s*<|(public|private|protected)\s*:|class\s+\w[\w\s]*([:{]|$)|#\s*include\s*<[a-z_]+>|@(interface|protocol|class|end)\b|#\s*import\s*[<""])|\bstd::\w", RegexOptions.Multiline)]
    private static partial Regex CppIdioms();

    [GeneratedRegex(@"^\s*(using\s+(static\s+)?[A-Z][\w.]*\s*;|namespace\s+[\w.]+\s*[;{]?\s*$|(public|internal)\s+(static\s+|sealed\s+|abstract\s+|partial\s+)*(class|struct|record|interface|enum)\s+\w+|#:(package|sdk|property|project)\s)|\bConsole\.Write(Line)?\(", RegexOptions.Multiline)]
    private static partial Regex CSharpIdioms();

    [GeneratedRegex(@"^\s*(#\s*include\s*(<[\w/.-]+\.h>|""[\w/.-]+\.h"")|#\s*(ifndef|define)\s+\w+|(int|void)\s+main\s*\(|typedef\s+(struct|enum|union)\b)", RegexOptions.Multiline)]
    private static partial Regex CIdioms();

    [GeneratedRegex(@"^\s*(use\s+(std|core|alloc|crate|super)::|(pub(\([\w\s]+\))?\s+)?(async\s+|const\s+|unsafe\s+)*fn\s+\w+\s*(<[^>]*>)?\(|impl(<[^>]*>)?\s+\w|#!?\[(derive|allow|cfg|no_std)\b|let\s+mut\s+\w)|\b(println|eprintln|format|vec)!\s*[(\[]", RegexOptions.Multiline)]
    private static partial Regex RustIdioms();

    [GeneratedRegex(@"<\?php\b")]
    private static partial Regex PhpOpenTag();

    [GeneratedRegex(@"^\s*@echo\s+off\b", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex BatchEchoOff();

    [GeneratedRegex(@"^\s*(setlocal|goto\s+:?\w+|if\s+(not\s+)?(exist|errorlevel|defined)\b|rem\s|::)", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex BatchCommands();

    [GeneratedRegex(@"\b(Get|Set|New|Remove|Write|Invoke|Import|Export|Start|Stop|Test)-[A-Z][A-Za-z]+\b")]
    private static partial Regex PowerShellCmdlets();

    [GeneratedRegex(@"^\s*(param\s*\(|\[CmdletBinding\(|\$PSScriptRoot|\$ErrorActionPreference)", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex PowerShellParam();

    [GeneratedRegex(@"^\s*(import\s+\w+(\.\w+)*\s*$|from\s+[\w.]+\s+import\s+)", RegexOptions.Multiline)]
    private static partial Regex PythonImports();

    [GeneratedRegex(@"^\s*(def\s+\w+\s*\(.*\)\s*(->\s*[^:]+)?:|class\s+\w+(\(.*\))?:)\s*$", RegexOptions.Multiline)]
    private static partial Regex PythonDef();

    [GeneratedRegex(@"if\s+__name__\s*==\s*['""]__main__['""]")]
    private static partial Regex PythonMain();

    [GeneratedRegex(@"(\[\[\s.*\s\]\]|^\s*(declare|local|readonly)\s+-[aAirx]|\$\{\w+\[@\]\}|^\s*function\s+\w+\s*\{|\bset\s+-[euo]+\b)", RegexOptions.Multiline)]
    private static partial Regex BashIdioms();

    [GeneratedRegex(@"(^\s*(if|elif)\s+\[\s.*\];\s*then|^\s*fi\s*$|^\s*done\s*$|^\s*esac\s*$|\$\(\s*\w+)", RegexOptions.Multiline)]
    private static partial Regex ShIdioms();

    [GeneratedRegex(@"(\bconst\s+\w+\s*=|\blet\s+\w+\s*=|\bfunction\s+\w+\s*\(|=>\s*\{|\brequire\(['""]|\bconsole\.log\(|\bmodule\.exports\b)")]
    private static partial Regex JsIdioms();

    [GeneratedRegex(@"(\bCreateObject\(""|^\s*Dim\s+\w+|\bWScript\.|^\s*On\s+Error\s+Resume\s+Next|^\s*End\s+(Sub|Function)\b)", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex VbsIdioms();

    [GeneratedRegex(@"(^\s*use\s+(strict|warnings);|^\s*my\s+[\$@%]\w+|^\s*sub\s+\w+\s*\{)", RegexOptions.Multiline)]
    private static partial Regex PerlIdioms();

    [GeneratedRegex(@"(^\s*require\s+['""][\w/]+['""]\s*$|^\s*def\s+\w+[?!]?(\(.*\))?\s*$|^\s*end\s*$|\bputs\s)", RegexOptions.Multiline)]
    private static partial Regex RubyIdioms();

    [GeneratedRegex(@"(^\s*local\s+function\s+\w+|^\s*local\s+\w+\s*=|\bthen\s*$|\bpairs\(|\brequire\s*\(?['""])", RegexOptions.Multiline)]
    private static partial Regex LuaIdioms();

    [GeneratedRegex(@"(^\s*#include\s*<\w+\.au3>|^\s*#include-once\b|^\s*EndFunc\b|^\s*#RequireAdmin\b|\bConsoleWrite\(|@ScriptDir\b|^\s*(Local|Global|Dim)\s+\$\w+)", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex AutoItIdioms();

    [GeneratedRegex(@"(^\s*#(NoEnv|SingleInstance|Persistent|Requires\s+AutoHotkey)\b|^\s*SendMode\s+Input\b|^\s*[\^!+#<>*~$]*\w+::|^\s*SetWorkingDir\b)", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex AutoHotkeyIdioms();

    [GeneratedRegex(@"(^\s*function\s+\w+\s*$|^\s*set\s+-[gxlU]+\s+\w+|^\s*end\s*$|\(status\s+\w+)", RegexOptions.Multiline)]
    private static partial Regex FishIdioms();

    [GeneratedRegex(@"(^\s*proc\s+\w+\s+\{|^\s*package\s+require\s+\w+|^\s*puts\s|\[expr\s|^\s*set\s+\w+\s+\[)", RegexOptions.Multiline)]
    private static partial Regex TclIdioms();

    [GeneratedRegex(@"(^\s*tell\s+application\s+""|^\s*end\s+tell\b|\bdisplay\s+dialog\b)", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex AppleScriptIdioms();
}
