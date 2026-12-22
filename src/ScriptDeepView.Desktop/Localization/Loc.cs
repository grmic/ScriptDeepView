using System.Globalization;
using System.Resources;
using ScriptDeepView.Core.Localization;

namespace ScriptDeepView.Desktop.Localization;

/// <summary>
/// Textes de l'interface de bureau. Le français est la langue neutre (<c>UiStrings.resx</c>) ; chaque autre langue est un
/// fichier satellite <c>UiStrings.&lt;culture&gt;.resx</c>. La culture est celle de <see cref="Strings.Culture"/>, partagée
/// avec le reste de l'application (règles, rapports, IA).
/// </summary>
public static class Loc
{
    private static readonly ResourceManager Manager = new("ScriptDeepView.Desktop.Localization.UiStrings", typeof(Loc).Assembly);

    /// <summary>Texte de l'interface, ou la clé entre crochets si elle est absente.</summary>
    public static string Get(string key) => Manager.GetString(key, Strings.Culture) ?? $"[{key}]";

    public static string Format(string key, params object?[] args) =>
        string.Format(Strings.EffectiveCulture, Get(key), args);

    /// <summary>Clés présentes pour une culture, sans repli (tests de complétude).</summary>
    internal static IEnumerable<string> KeysFor(CultureInfo culture)
    {
        var set = Manager.GetResourceSet(culture, createIfNotExists: true, tryParents: false);
        if (set is null)
        {
            yield break;
        }

        foreach (System.Collections.DictionaryEntry entry in set)
        {
            yield return (string)entry.Key;
        }
    }

    internal static string? GetIn(CultureInfo culture, string key) => Manager.GetString(key, culture);
}
