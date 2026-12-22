using System.Globalization;
using ScriptDeepView.Core.Model;

namespace ScriptDeepView.Core.Analysis;

/// <summary>Métadonnées d'une règle, avec ses textes dans chaque langue (code de langue sur deux lettres → texte).</summary>
/// <param name="Id">Identifiant stable, ex. <c>SDV-PY-001</c>.</param>
/// <param name="Category">Famille du constat.</param>
/// <param name="Severity">Gravité.</param>
/// <param name="Languages">Langages concernés ; vide = tous.</param>
/// <param name="Titles">Titre du constat par langue.</param>
/// <param name="Fixes">Correction proposée par langue.</param>
/// <param name="Source">Fichier d'où provient la règle (pour les messages d'erreur et <c>sdv rules</c>).</param>
public sealed record RuleDescriptor(
    string Id,
    FindingCategory Category,
    Severity Severity,
    IReadOnlySet<ScriptLanguage> Languages,
    IReadOnlyDictionary<string, string> Titles,
    IReadOnlyDictionary<string, string> Fixes,
    string Source = "")
{
    /// <summary>Langue de repli quand la langue demandée n'est pas traduite.</summary>
    public const string FallbackLanguage = "fr";

    public bool AppliesTo(ScriptLanguage language) => Languages.Count == 0 || Languages.Contains(language);

    /// <summary>Titre dans la langue de l'interface.</summary>
    public string Title => TitleIn(CurrentLanguage);

    /// <summary>Correction dans la langue de l'interface.</summary>
    public string Fix => FixIn(CurrentLanguage);

    /// <summary>Titre dans une langue donnée (code sur deux lettres), avec repli sur le français puis l'anglais.</summary>
    public string TitleIn(string language) => Localize(Titles, language) ?? Id;

    /// <summary>Correction dans une langue donnée, avec repli sur le français puis l'anglais.</summary>
    public string FixIn(string language) => Localize(Fixes, language) ?? string.Empty;

    private static string CurrentLanguage => (Localization.Strings.Culture ?? CultureInfo.CurrentUICulture).TwoLetterISOLanguageName;

    private static string? Localize(IReadOnlyDictionary<string, string> texts, string language)
    {
        return texts.GetValueOrDefault(language)
            ?? texts.GetValueOrDefault(FallbackLanguage)
            ?? texts.GetValueOrDefault("en")
            ?? texts.Values.FirstOrDefault();
    }
}

/// <summary>Règle d'analyse statique.</summary>
public interface IRule
{
    RuleDescriptor Descriptor { get; }

    /// <summary>Empreinte de la logique de la règle (motif, options) ; un changement invalide les résultats en cache.</summary>
    string Fingerprint { get; }

    IEnumerable<Finding> Analyze(ScriptSource source);
}

/// <summary>Moteur d'analyse appliquant un ensemble de règles à un script.</summary>
public interface IScriptAnalyzer
{
    /// <summary>Version de l'ensemble de règles ; deux scans avec la même version donnent les mêmes résultats pour un même contenu.</summary>
    string RulesetVersion { get; }

    IReadOnlyList<IRule> Rules { get; }

    IReadOnlyList<Finding> Analyze(ScriptSource source);
}
