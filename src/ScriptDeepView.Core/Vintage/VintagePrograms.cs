using ScriptDeepView.Core.Model;

namespace ScriptDeepView.Core.Vintage;

/// <summary>Distingue les programmes d'époque des sources récents écrits dans le même langage (Delphi, assembleur 64 bits).</summary>
public static class VintagePrograms
{
    /// <param name="language">Langage.</param>
    /// <param name="version">Version ou dialecte estimé, si connu.</param>
    public static bool IsVintage(ScriptLanguage language, string? version) => language switch
    {
        ScriptLanguage.Basic or ScriptLanguage.AsmZ80 or ScriptLanguage.Asm68000 => true,
        ScriptLanguage.AsmX86 => version?.StartsWith("8086", StringComparison.Ordinal) == true,
        ScriptLanguage.Pascal => version is null || version.StartsWith("Turbo", StringComparison.Ordinal) || version.StartsWith("Pascal", StringComparison.Ordinal),
        _ => false,
    };

    public static bool IsVintage(string language, string? version) =>
        Enum.TryParse<ScriptLanguage>(language, out var value) && IsVintage(value, version);
}
