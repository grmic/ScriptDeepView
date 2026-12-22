using System.Globalization;
using System.Resources;

namespace ScriptDeepView.Core.Localization;

/// <summary>
/// Accès aux textes localisés. Le français est la langue neutre (<c>Strings.resx</c>) ;
/// chaque autre langue est un fichier satellite <c>Strings.&lt;culture&gt;.resx</c>.
/// </summary>
public static class Strings
{
    private static readonly ResourceManager Manager = new("ScriptDeepView.Core.Localization.Strings", typeof(Strings).Assembly);

    /// <summary>Cultures livrées avec l'application.</summary>
    public static IReadOnlyList<string> SupportedCultures { get; } = ["fr", "en"];

    /// <summary>Culture utilisée ; <c>null</c> = culture d'interface du thread courant.</summary>
    public static CultureInfo? Culture { get; set; }

    /// <summary>Renvoie le texte associé à la clé, ou la clé entre crochets si elle est absente.</summary>
    public static string Get(string key) => Manager.GetString(key, Culture) ?? $"[{key}]";

    /// <summary>Texte dans une culture donnée (indépendamment de la culture courante), ou la clé entre crochets.</summary>
    public static string GetIn(CultureInfo culture, string key) => Manager.GetString(key, culture) ?? $"[{key}]";

    /// <summary>Texte formaté dans une culture donnée.</summary>
    public static string FormatIn(CultureInfo culture, string key, params object?[] args) =>
        string.Format(culture, GetIn(culture, key), args);

    /// <summary>Culture effective : <see cref="Culture"/>, sinon la culture d'interface du thread courant.</summary>
    public static CultureInfo EffectiveCulture => Culture ?? CultureInfo.CurrentUICulture;

    /// <summary>Renvoie le texte associé à la clé, ou <c>null</c> s'il est absent.</summary>
    public static string? TryGet(string key) => Manager.GetString(key, Culture);

    /// <summary>Renvoie le texte formaté avec les arguments donnés.</summary>
    public static string Format(string key, params object?[] args) =>
        string.Format(Culture ?? CultureInfo.CurrentUICulture, Get(key), args);

    /// <summary>Clés présentes dans la langue neutre (pour les tests de complétude).</summary>
    public static IEnumerable<string> NeutralKeys()
    {
        // Le jeu de ressources est mis en cache par le ResourceManager : ne pas le libérer.
        var set = Manager.GetResourceSet(CultureInfo.InvariantCulture, createIfNotExists: true, tryParents: false)
            ?? throw new InvalidOperationException("Ressources neutres introuvables.");
        foreach (System.Collections.DictionaryEntry entry in set)
        {
            yield return (string)entry.Key;
        }
    }

    /// <summary>Clés présentes pour une culture donnée, sans repli sur la langue neutre.</summary>
    public static IEnumerable<string> KeysFor(CultureInfo culture)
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

    /// <summary>Libellé localisé d'une valeur d'énumération (clé <c>Enum.&lt;Type&gt;.&lt;Valeur&gt;</c>).</summary>
    public static string ForEnum<TEnum>(TEnum value)
        where TEnum : struct, Enum =>
        TryGet($"Enum.{typeof(TEnum).Name}.{value}") ?? value.ToString();
}
