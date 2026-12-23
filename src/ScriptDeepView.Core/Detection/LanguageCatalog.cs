using System.Collections.Frozen;
using ScriptDeepView.Core.Model;

namespace ScriptDeepView.Core.Detection;

/// <summary>Correspondances extensions / interpréteurs → langages.</summary>
public static class LanguageCatalog
{
    /// <summary>Extensions de fichiers (en minuscules, avec le point) associées à un langage.</summary>
    public static FrozenDictionary<string, ScriptLanguage> Extensions { get; } = new Dictionary<string, ScriptLanguage>(StringComparer.OrdinalIgnoreCase)
    {
        [".ps1"] = ScriptLanguage.PowerShell,
        [".psm1"] = ScriptLanguage.PowerShell,
        [".psd1"] = ScriptLanguage.PowerShell,
        [".sh"] = ScriptLanguage.Sh,
        [".bash"] = ScriptLanguage.Bash,
        [".zsh"] = ScriptLanguage.Zsh,
        [".command"] = ScriptLanguage.Bash,
        [".py"] = ScriptLanguage.Python,
        [".pyw"] = ScriptLanguage.Python,
        [".js"] = ScriptLanguage.JavaScript,
        [".mjs"] = ScriptLanguage.JavaScript,
        [".cjs"] = ScriptLanguage.JavaScript,
        [".ts"] = ScriptLanguage.TypeScript,
        [".mts"] = ScriptLanguage.TypeScript,
        [".cts"] = ScriptLanguage.TypeScript,
        [".bat"] = ScriptLanguage.Batch,
        [".cmd"] = ScriptLanguage.Batch,
        [".vbs"] = ScriptLanguage.VBScript,
        [".vbe"] = ScriptLanguage.VBScript,
        [".pl"] = ScriptLanguage.Perl,
        [".pm"] = ScriptLanguage.Perl,
        [".rb"] = ScriptLanguage.Ruby,
        [".php"] = ScriptLanguage.Php,
        [".lua"] = ScriptLanguage.Lua,
        [".applescript"] = ScriptLanguage.AppleScript,
        [".scpt"] = ScriptLanguage.AppleScript,
        [".au3"] = ScriptLanguage.AutoIt,
        [".ahk"] = ScriptLanguage.AutoHotkey,
        [".ah2"] = ScriptLanguage.AutoHotkey,
        [".fish"] = ScriptLanguage.Fish,
        [".csh"] = ScriptLanguage.Csh,
        [".tcsh"] = ScriptLanguage.Csh,
        [".tcl"] = ScriptLanguage.Tcl,
        [".tk"] = ScriptLanguage.Tcl,
        [".awk"] = ScriptLanguage.Awk,
        [".gawk"] = ScriptLanguage.Awk,
        [".sed"] = ScriptLanguage.Sed,
        [".groovy"] = ScriptLanguage.Groovy,
        [".gvy"] = ScriptLanguage.Groovy,
        [".gsh"] = ScriptLanguage.Groovy,
        [".r"] = ScriptLanguage.R,
        [".cs"] = ScriptLanguage.CSharp,
        [".csx"] = ScriptLanguage.CSharp,
        [".c"] = ScriptLanguage.C,
        [".h"] = ScriptLanguage.C,
        [".rs"] = ScriptLanguage.Rust,
        [".cpp"] = ScriptLanguage.Cpp,
        [".cc"] = ScriptLanguage.Cpp,
        [".cxx"] = ScriptLanguage.Cpp,
        [".c++"] = ScriptLanguage.Cpp,
        [".hpp"] = ScriptLanguage.Cpp,
        [".hh"] = ScriptLanguage.Cpp,
        [".hxx"] = ScriptLanguage.Cpp,
        [".h++"] = ScriptLanguage.Cpp,
        [".ipp"] = ScriptLanguage.Cpp,
        [".tpp"] = ScriptLanguage.Cpp,

        // Extensions partagées par plusieurs langages : le contenu tranche (voir LanguageDetector.RefineShared).
        [".bas"] = ScriptLanguage.Basic,
        [".prg"] = ScriptLanguage.Basic,
        [".asc"] = ScriptLanguage.Basic,
        [".pas"] = ScriptLanguage.Pascal,
        [".pp"] = ScriptLanguage.Pascal,
        [".dpr"] = ScriptLanguage.Pascal,
        [".lpr"] = ScriptLanguage.Pascal,
        [".dpk"] = ScriptLanguage.Pascal,
        [".inc"] = ScriptLanguage.Pascal,
        [".asm"] = ScriptLanguage.AsmX86,
        [".s"] = ScriptLanguage.AsmX86,
        [".nasm"] = ScriptLanguage.AsmX86,
        [".z80"] = ScriptLanguage.AsmZ80,
        [".a80"] = ScriptLanguage.AsmZ80,
        [".68k"] = ScriptLanguage.Asm68000,
        [".m68k"] = ScriptLanguage.Asm68000,
        [".x68"] = ScriptLanguage.Asm68000,
        [".a68"] = ScriptLanguage.Asm68000,
        [".logo"] = ScriptLanguage.Logo,
        [".lgo"] = ScriptLanguage.Logo,
        [".lg"] = ScriptLanguage.Logo,
    }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    /// <summary>Nom d'interpréteur (dans un shebang) → langage.</summary>
    public static FrozenDictionary<string, ScriptLanguage> Interpreters { get; } = new Dictionary<string, ScriptLanguage>(StringComparer.Ordinal)
    {
        ["pwsh"] = ScriptLanguage.PowerShell,
        ["powershell"] = ScriptLanguage.PowerShell,
        ["bash"] = ScriptLanguage.Bash,
        ["sh"] = ScriptLanguage.Sh,
        ["dash"] = ScriptLanguage.Sh,
        ["ash"] = ScriptLanguage.Sh,
        ["ksh"] = ScriptLanguage.Sh,
        ["zsh"] = ScriptLanguage.Zsh,
        ["python"] = ScriptLanguage.Python,
        ["python2"] = ScriptLanguage.Python,
        ["python3"] = ScriptLanguage.Python,
        ["node"] = ScriptLanguage.JavaScript,
        ["nodejs"] = ScriptLanguage.JavaScript,
        ["deno"] = ScriptLanguage.TypeScript,
        ["bun"] = ScriptLanguage.JavaScript,
        ["ts-node"] = ScriptLanguage.TypeScript,
        ["perl"] = ScriptLanguage.Perl,
        ["ruby"] = ScriptLanguage.Ruby,
        ["php"] = ScriptLanguage.Php,
        ["lua"] = ScriptLanguage.Lua,
        ["osascript"] = ScriptLanguage.AppleScript,
        ["fish"] = ScriptLanguage.Fish,
        ["csh"] = ScriptLanguage.Csh,
        ["tcsh"] = ScriptLanguage.Csh,
        ["tclsh"] = ScriptLanguage.Tcl,
        ["wish"] = ScriptLanguage.Tcl,
        ["awk"] = ScriptLanguage.Awk,
        ["gawk"] = ScriptLanguage.Awk,
        ["mawk"] = ScriptLanguage.Awk,
        ["nawk"] = ScriptLanguage.Awk,
        ["sed"] = ScriptLanguage.Sed,
        ["gsed"] = ScriptLanguage.Sed,
        ["groovy"] = ScriptLanguage.Groovy,
        ["Rscript"] = ScriptLanguage.R,
        ["dotnet"] = ScriptLanguage.CSharp,
        ["dotnet-script"] = ScriptLanguage.CSharp,
        ["csi"] = ScriptLanguage.CSharp,
        ["tcc"] = ScriptLanguage.C,
        ["cargo"] = ScriptLanguage.Rust,
        ["rust-script"] = ScriptLanguage.Rust,
        ["bwbasic"] = ScriptLanguage.Basic,
        ["instantfpc"] = ScriptLanguage.Pascal,
        ["ucblogo"] = ScriptLanguage.Logo,
        ["logo"] = ScriptLanguage.Logo,
    }.ToFrozenDictionary(StringComparer.Ordinal);

    public static bool IsKnownExtension(string extension) => Extensions.ContainsKey(extension);

    /// <summary>
    /// Extensions génériques (texte) qui peuvent cacher un script : examinées comme les fichiers sans extension,
    /// mais retenues uniquement si elles commencent par un shebang connu (ex. payload.txt d'une clé Bash Bunny).
    /// </summary>
    public static FrozenSet<string> ShebangOnlyExtensions { get; } =
        new[] { ".txt", ".text", ".run", ".payload" }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    public static bool IsShebangOnlyExtension(ReadOnlySpan<char> extension) =>
        ShebangOnlyExtensions.GetAlternateLookup<ReadOnlySpan<char>>().Contains(extension);
}
