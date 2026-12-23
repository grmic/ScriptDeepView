using System.Collections.Frozen;
using System.Text.RegularExpressions;
using ScriptDeepView.Analyzers.Rules;
using ScriptDeepView.Core.Analysis;
using ScriptDeepView.Core.Model;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace ScriptDeepView.Analyzers.Loading;

/// <summary>Erreur de chargement d'un fichier de règles.</summary>
/// <param name="Source">Fichier concerné.</param>
/// <param name="RuleId">Règle concernée, si connue.</param>
/// <param name="Message">Description (en français ; destinée aux auteurs de règles).</param>
public sealed record RuleLoadError(string Source, string? RuleId, string Message)
{
    public override string ToString() => RuleId is null ? $"{Source} : {Message}" : $"{Source} [{RuleId}] : {Message}";
}

/// <summary>Où chercher les règles.</summary>
public sealed class RuleSources
{
    /// <summary>Dossier des règles personnelles, chargé automatiquement s'il existe.</summary>
    public static string DefaultUserDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ScriptDeepView", "rules");

    /// <summary>Charge les règles livrées avec l'application.</summary>
    public bool IncludeBuiltIn { get; init; } = true;

    /// <summary>Charge le dossier <see cref="DefaultUserDirectory"/> s'il existe.</summary>
    public bool IncludeUserDirectory { get; init; } = true;

    /// <summary>Dossiers ou fichiers <c>.yaml</c>/<c>.yml</c> supplémentaires.</summary>
    public IList<string> Paths { get; init; } = [];

    /// <summary>Identifiants de règles à désactiver.</summary>
    public IList<string> Disabled { get; init; } = [];
}

/// <summary>Résultat du chargement : règles valides et erreurs rencontrées.</summary>
public sealed class RuleSet
{
    internal RuleSet(IReadOnlyList<IRule> rules, IReadOnlyList<RuleLoadError> errors, IReadOnlyList<string> files)
    {
        Rules = rules;
        Errors = errors;
        Files = files;
    }

    public IReadOnlyList<IRule> Rules { get; }

    public IReadOnlyList<RuleLoadError> Errors { get; }

    /// <summary>Fichiers chargés (ressources intégrées : <c>builtin:nom.yaml</c>).</summary>
    public IReadOnlyList<string> Files { get; }

    public bool IsValid => Errors.Count == 0;
}

/// <summary>
/// Charge les règles depuis des fichiers YAML, de façon sûre : taille bornée, alias YAML refusés, propriétés
/// inconnues refusées, valeurs validées, expressions régulières compilées avec un délai maximal d'évaluation.
/// Aucun type arbitraire n'est instancié : le YAML ne peut décrire que des règles.
/// </summary>
public static partial class RuleLoader
{
    public const int SupportedVersion = 1;
    public const long MaxFileBytes = 1024 * 1024;
    public const int MaxRulesPerFile = 2000;
    public const int MaxPatternLength = 4000;

    private const string ResourcePrefix = "rules/";

    private static readonly IDeserializer Deserializer = new DeserializerBuilder()
        .WithNamingConvention(HyphenatedNamingConvention.Instance)
        .WithDuplicateKeyChecking()
        .Build();

    /// <summary>Implémentations C# disponibles pour <c>type: builtin</c>.</summary>
    private static readonly FrozenDictionary<string, Func<RuleDescriptor, IRule>> BuiltIns =
        new Dictionary<string, Func<RuleDescriptor, IRule>>(StringComparer.Ordinal)
        {
            ["powershell-array-append"] = d => new PowerShellArrayAppendRule(d),
            ["powershell-signature"] = d => new PowerShellSignatureRule(d),
            ["high-entropy-string"] = d => new HighEntropyStringRule(d),
            ["basic-missing-line"] = d => new BasicMissingLineRule(d),
            ["basic-name-collision"] = d => new BasicNameCollisionRule(d),
            ["assembly-tail-call"] = d => new AssemblyTailCallRule(d),
            ["logo-endless-recursion"] = d => new LogoEndlessRecursionRule(d),
        }.ToFrozenDictionary();

    public static IReadOnlyCollection<string> BuiltInImplementations => BuiltIns.Keys;

    /// <summary>Règles livrées avec l'application uniquement.</summary>
    public static RuleSet LoadBuiltIn() => Load(new RuleSources { IncludeUserDirectory = false });

    public static RuleSet Load(RuleSources sources)
    {
        ArgumentNullException.ThrowIfNull(sources);
        var errors = new List<RuleLoadError>();
        var files = new List<string>();
        var rules = new List<IRule>();
        var disabled = new HashSet<string>(sources.Disabled, StringComparer.Ordinal);

        if (sources.IncludeBuiltIn)
        {
            var assembly = typeof(RuleLoader).Assembly;
            foreach (var name in assembly.GetManifestResourceNames().Where(n => n.StartsWith(ResourcePrefix, StringComparison.Ordinal)).Order(StringComparer.Ordinal))
            {
                using var stream = assembly.GetManifestResourceStream(name)!;
                using var reader = new StreamReader(stream);
                var source = "builtin:" + name[ResourcePrefix.Length..];
                files.Add(source);
                LoadText(reader.ReadToEnd(), source, rules, disabled, errors);
            }
        }

        var paths = new List<string>(sources.Paths);
        if (sources.IncludeUserDirectory && Directory.Exists(RuleSources.DefaultUserDirectory))
        {
            paths.Insert(0, RuleSources.DefaultUserDirectory);
        }

        foreach (var file in paths.SelectMany(p => ExpandPath(p, errors)))
        {
            files.Add(file);
            LoadFile(file, rules, disabled, errors);
        }

        // Doublons d'identifiants : une règle personnelle ne peut pas remplacer silencieusement une règle livrée.
        foreach (var dup in rules.GroupBy(r => r.Descriptor.Id, StringComparer.Ordinal).Where(g => g.Count() > 1))
        {
            errors.Add(new RuleLoadError(string.Join(", ", dup.Select(r => r.Descriptor.Source)), dup.Key,
                "identifiant défini plusieurs fois (désactivez la règle d'origine avec « disable » avant d'en définir une autre)."));
        }

        // Désactiver une règle absente n'est pas une erreur (règle retirée d'une version, par exemple).
        var result = rules
            .GroupBy(r => r.Descriptor.Id, StringComparer.Ordinal)
            .Select(g => g.First())
            .Where(r => !disabled.Contains(r.Descriptor.Id))
            .OrderBy(r => r.Descriptor.Id, StringComparer.Ordinal)
            .ToList();
        return new RuleSet(result, errors, files);
    }

    /// <summary>Valide un fichier ou un dossier de règles sans les règles livrées (commande <c>sdv rules --validate</c>).</summary>
    public static RuleSet Validate(string path) =>
        Load(new RuleSources { IncludeBuiltIn = false, IncludeUserDirectory = false, Paths = [path] });

    private static IEnumerable<string> ExpandPath(string path, List<RuleLoadError> errors)
    {
        if (File.Exists(path))
        {
            return [Path.GetFullPath(path)];
        }

        if (Directory.Exists(path))
        {
            return Directory.EnumerateFiles(path, "*.*", SearchOption.TopDirectoryOnly)
                .Where(f => f.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".yml", StringComparison.OrdinalIgnoreCase))
                .Order(StringComparer.Ordinal)
                .ToList();
        }

        errors.Add(new RuleLoadError(path, null, "fichier ou dossier introuvable."));
        return [];
    }

    private static void LoadFile(string file, List<IRule> rules, HashSet<string> disabled, List<RuleLoadError> errors)
    {
        try
        {
            var info = new FileInfo(file);
            if (info.Length > MaxFileBytes)
            {
                errors.Add(new RuleLoadError(file, null, $"fichier trop volumineux (maximum {MaxFileBytes / 1024} Ko)."));
                return;
            }

            LoadText(File.ReadAllText(file), file, rules, disabled, errors);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            errors.Add(new RuleLoadError(file, null, ex.Message));
        }
    }

    /// <summary>Analyse le texte YAML d'un fichier de règles.</summary>
    internal static void LoadText(string yaml, string source, List<IRule> rules, HashSet<string> disabled, List<RuleLoadError> errors)
    {
        RuleFileModel? model;
        try
        {
            RejectAliases(yaml);
            model = Deserializer.Deserialize<RuleFileModel>(yaml);
        }
        catch (YamlException ex)
        {
            errors.Add(new RuleLoadError(source, null, $"YAML invalide (ligne {ex.Start.Line}, colonne {ex.Start.Column}) : {(ex.InnerException ?? ex).Message}"));
            return;
        }

        if (model is null)
        {
            errors.Add(new RuleLoadError(source, null, "fichier vide."));
            return;
        }

        if (model.Version != SupportedVersion)
        {
            errors.Add(new RuleLoadError(source, null, $"« version » doit valoir {SupportedVersion}."));
            return;
        }

        foreach (var id in model.Disable ?? [])
        {
            disabled.Add(id);
        }

        var list = model.Rules ?? [];
        if (list.Count > MaxRulesPerFile)
        {
            errors.Add(new RuleLoadError(source, null, $"trop de règles (maximum {MaxRulesPerFile})."));
            return;
        }

        foreach (var m in list)
        {
            var rule = Build(m, source, errors);
            if (rule is not null && m.Enabled)
            {
                rules.Add(rule);
            }
        }
    }

    /// <summary>Les alias YAML (&amp;ancre / *alias) permettent des expansions exponentielles : ils sont refusés.</summary>
    private static void RejectAliases(string yaml)
    {
        var parser = new Parser(new StringReader(yaml));
        while (parser.MoveNext())
        {
            if (parser.Current is AnchorAlias alias)
            {
                throw new YamlException(alias.Start, alias.End, "les alias YAML ne sont pas autorisés.");
            }
        }
    }

    private static IRule? Build(RuleModel m, string source, List<RuleLoadError> errors)
    {
        var id = m.Id?.Trim();
        void Error(string message) => errors.Add(new RuleLoadError(source, id, message));

        if (string.IsNullOrEmpty(id) || !RuleId().IsMatch(id))
        {
            Error("« id » manquant ou invalide (format attendu : PREFIXE-GROUPE-001, majuscules, chiffres et tirets).");
            return null;
        }

        var ok = true;
        if (!Enum.TryParse<FindingCategory>(m.Category, ignoreCase: true, out var category) || !Enum.IsDefined(category) || int.TryParse(m.Category, out _))
        {
            Error("« category » doit valoir security, bug ou performance.");
            ok = false;
        }

        if (!Enum.TryParse<Severity>(m.Severity, ignoreCase: true, out var severity) || !Enum.IsDefined(severity) || int.TryParse(m.Severity, out _))
        {
            Error("« severity » doit valoir info, low, medium, high ou critical.");
            ok = false;
        }

        var languages = new HashSet<ScriptLanguage>();
        foreach (var l in m.Languages ?? [])
        {
            if (Enum.TryParse<ScriptLanguage>(l, ignoreCase: true, out var lang) && lang != ScriptLanguage.Unknown && Enum.IsDefined(lang) && !int.TryParse(l, out _))
            {
                languages.Add(lang);
            }
            else
            {
                Error($"langage inconnu : « {l} ».");
                ok = false;
            }
        }

        var titles = CleanTexts(m.Title);
        var fixes = CleanTexts(m.Fix);
        if (titles.Count == 0)
        {
            Error("« title » doit contenir au moins un texte (ex. fr: …).");
            ok = false;
        }

        foreach (var lang in titles.Keys.Concat(fixes.Keys).Where(k => !LanguageCode().IsMatch(k)).Distinct())
        {
            Error($"code de langue invalide : « {lang} » (deux lettres minuscules, ex. fr, en, de).");
            ok = false;
        }

        if (!ok)
        {
            return null;
        }

        var descriptor = new RuleDescriptor(id, category, severity, languages, titles, fixes, source);
        var type = (m.Type ?? "regex").Trim().ToLowerInvariant();
        try
        {
            switch (type)
            {
                case "regex":
                    if (!CheckPattern(m.Pattern, "pattern", Error, required: true)
                        || !CheckPattern(m.ExcludeLine, "exclude-line", Error)
                        || !CheckPattern(m.SkipIfFile, "skip-if-file", Error)
                        || !CheckPattern(m.RequireFile, "require-file", Error))
                    {
                        return null;
                    }

                    if (m.MinLines is not null || m.Implementation is not null)
                    {
                        Error("« min-lines » et « implementation » ne s'appliquent pas à une règle « regex ».");
                        return null;
                    }

                    return new RegexRule(descriptor, m.Pattern!, m.IgnoreCase, m.ExcludeLine, m.SkipIfFile, m.RequireFile, m.IncludeComments, m.Secret, m.Once);

                case "missing":
                    if (!CheckPattern(m.Pattern, "pattern", Error, required: true))
                    {
                        return null;
                    }

                    if (m.MinLines is < 0 or > 100_000)
                    {
                        Error("« min-lines » doit être compris entre 0 et 100 000.");
                        return null;
                    }

                    return new MissingPatternRule(descriptor, m.Pattern!, m.MinLines ?? 5, m.IgnoreCase);

                case "builtin":
                    if (m.Implementation is null || !BuiltIns.TryGetValue(m.Implementation, out var factory))
                    {
                        Error($"« implementation » inconnue. Valeurs possibles : {string.Join(", ", BuiltIns.Keys)}.");
                        return null;
                    }

                    return factory(descriptor);

                default:
                    Error("« type » doit valoir regex, missing ou builtin.");
                    return null;
            }
        }
        catch (ArgumentException ex)
        {
            Error($"expression régulière invalide : {ex.Message}");
            return null;
        }
    }

    private static bool CheckPattern(string? pattern, string name, Action<string> error, bool required = false)
    {
        if (pattern is null)
        {
            if (required)
            {
                error($"« {name} » est obligatoire.");
            }

            return !required;
        }

        if (pattern.Length == 0 || pattern.Length > MaxPatternLength)
        {
            error($"« {name} » doit contenir entre 1 et {MaxPatternLength} caractères.");
            return false;
        }

        try
        {
            _ = new Regex(pattern, RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(250));
            return true;
        }
        catch (ArgumentException ex)
        {
            error($"« {name} » n'est pas une expression régulière valide : {ex.Message}");
            return false;
        }
    }

    private static Dictionary<string, string> CleanTexts(Dictionary<string, string>? texts) =>
        texts?.Where(kv => !string.IsNullOrWhiteSpace(kv.Value))
            .ToDictionary(kv => kv.Key.Trim(), kv => kv.Value.Trim(), StringComparer.Ordinal) ?? [];

    [GeneratedRegex(@"^[A-Z][A-Z0-9]{0,15}(-[A-Z0-9]{1,16}){1,4}$")]
    private static partial Regex RuleId();

    [GeneratedRegex(@"^[a-z]{2}$")]
    private static partial Regex LanguageCode();
}
