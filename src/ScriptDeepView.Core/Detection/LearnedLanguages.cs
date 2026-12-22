using System.Text.RegularExpressions;
using ScriptDeepView.Core.Model;

namespace ScriptDeepView.Core.Detection;

/// <summary>Exemple de langage indiqué par l'utilisateur pour un fichier.</summary>
/// <param name="Sha256">Empreinte du contenu corrigé.</param>
/// <param name="Extension">Extension du fichier (minuscules, avec le point), si elle existe.</param>
/// <param name="Interpreter">Interpréteur du shebang (sans version), s'il existe.</param>
/// <param name="Features">Mots caractéristiques du contenu (voir <see cref="LearnedLanguages.ExtractFeatures"/>).</param>
/// <param name="Language">Langage indiqué.</param>
/// <param name="Sample">Début du contenu (exemple fourni à l'IA).</param>
public sealed record LanguageExample(string Sha256, string? Extension, string? Interpreter, IReadOnlySet<string> Features, ScriptLanguage Language, string Sample = "");

/// <summary>
/// Apprentissage par l'exemple à partir des corrections de l'utilisateur, sans réentraîner de modèle. Ordre de consultation :
/// <list type="number">
/// <item>même contenu (hash) : la correction s'applique toujours, même si la détection intégrée avait répondu autre chose ;</item>
/// <item>même extension, puis même interpréteur de shebang, si toutes les corrections concernées s'accordent ;</item>
/// <item>contenu proche (indice de Jaccard sur les mots caractéristiques).</item>
/// </list>
/// Les indices 2 et 3 ne remplacent qu'une détection absente ou purement heuristique : ils ne contredisent ni une extension
/// ni un shebang connus.
/// </summary>
public sealed partial class LearnedLanguages
{
    public const double SimilarityThreshold = 0.45;
    private const int MaxFeatures = 200;

    private readonly Dictionary<string, ScriptLanguage> _byHash = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ScriptLanguage> _byExtension = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ScriptLanguage> _byInterpreter = new(StringComparer.Ordinal);
    private readonly List<LanguageExample> _examples;

    public LearnedLanguages(IEnumerable<LanguageExample> examples)
    {
        _examples = examples.Where(e => e.Language != ScriptLanguage.Unknown).ToList();
        foreach (var e in _examples)
        {
            _byHash[e.Sha256] = e.Language;
        }

        // Une extension ou un interpréteur n'est appris que si toutes les corrections le concernant s'accordent.
        foreach (var g in _examples.Where(e => !string.IsNullOrEmpty(e.Extension)).GroupBy(e => e.Extension!, StringComparer.OrdinalIgnoreCase))
        {
            if (g.Select(e => e.Language).Distinct().Count() == 1)
            {
                _byExtension[g.Key] = g.First().Language;
            }
        }

        foreach (var g in _examples.Where(e => !string.IsNullOrEmpty(e.Interpreter)).GroupBy(e => e.Interpreter!, StringComparer.Ordinal))
        {
            if (g.Select(e => e.Language).Distinct().Count() == 1)
            {
                _byInterpreter[g.Key] = g.First().Language;
            }
        }
    }

    public static LearnedLanguages Empty { get; } = new([]);

    public int Count => _examples.Count;

    /// <summary>Extensions apprises : la découverte les inclut en plus des extensions connues.</summary>
    public IReadOnlyCollection<string> Extensions => _byExtension.Keys;

    /// <summary>Combine la détection intégrée et les corrections apprises.</summary>
    public LanguageDetection Refine(LanguageDetection builtIn, string sha256, string path, string content)
    {
        ArgumentNullException.ThrowIfNull(builtIn);
        if (_examples.Count == 0)
        {
            return builtIn;
        }

        if (_byHash.TryGetValue(sha256, out var exact))
        {
            return new LanguageDetection(exact, 1.0, DetectionMethod.Learned);
        }

        if (builtIn.Method is DetectionMethod.Extension or DetectionMethod.Shebang)
        {
            return builtIn;
        }

        var ext = NormalizeExtension(path);
        if (ext is not null && _byExtension.TryGetValue(ext, out var fromExt))
        {
            return new LanguageDetection(fromExt, 0.85, DetectionMethod.Learned);
        }

        if (Interpreter(content) is { } interpreter && _byInterpreter.TryGetValue(interpreter, out var fromShebang))
        {
            return new LanguageDetection(fromShebang, 0.85, DetectionMethod.Learned);
        }

        var nearest = Nearest(content, 1).FirstOrDefault();
        if (nearest is not null && nearest.Value.Similarity >= SimilarityThreshold)
        {
            var confidence = Math.Round(0.5 + (0.3 * nearest.Value.Similarity), 2);
            if (builtIn.Language == ScriptLanguage.Unknown || confidence > builtIn.Confidence)
            {
                return new LanguageDetection(nearest.Value.Example.Language, confidence, DetectionMethod.Learned);
            }
        }

        return builtIn;
    }

    /// <summary>Corrections les plus proches de ce contenu (exemples fournis à l'IA).</summary>
    public IEnumerable<(LanguageExample Example, double Similarity)?> Nearest(string content, int count)
    {
        if (_examples.Count == 0)
        {
            return [];
        }

        var features = ExtractFeatures(content);
        if (features.Count == 0)
        {
            return [];
        }

        return _examples
            .Select(e => ((LanguageExample Example, double Similarity)?)(e, Jaccard(features, e.Features)))
            .Where(x => x!.Value.Similarity > 0)
            .OrderByDescending(x => x!.Value.Similarity)
            .Take(count)
            .ToList();
    }

    /// <summary>
    /// Mots caractéristiques : mots-clés et symboles fréquents des 16 premiers Ko (identifiants de 2 à 30 caractères, en minuscules,
    /// et opérateurs typiques), au plus 200, les plus fréquents d'abord. Les littéraux de chaîne sont ignorés.
    /// </summary>
    public static IReadOnlySet<string> ExtractFeatures(string content)
    {
        ArgumentNullException.ThrowIfNull(content);
        var sample = content.Length > 16_384 ? content[..16_384] : content;
        sample = StringLiteral().Replace(sample, " ");
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (Match m in Token().Matches(sample))
        {
            var t = m.Value.ToLowerInvariant();
            if (t.Length > 30 || t.All(char.IsDigit))
            {
                continue;
            }

            counts[t] = counts.GetValueOrDefault(t) + 1;
        }

        return counts.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.Ordinal)
            .Take(MaxFeatures).Select(kv => kv.Key).ToHashSet(StringComparer.Ordinal);
    }

    public static string? NormalizeExtension(string path)
    {
        var ext = Path.GetExtension(path.Replace('\\', '/').Split('!')[^1]);
        return string.IsNullOrEmpty(ext) ? null : ext.ToLowerInvariant();
    }

    /// <summary>Interpréteur du shebang sans numéro de version (<c>python3.11</c> → <c>python</c>).</summary>
    public static string? Interpreter(string content)
    {
        var interpreter = Shebang.GetInterpreter(content);
        if (interpreter is null)
        {
            return null;
        }

        var (name, _) = Shebang.SplitVersion(interpreter);
        return name.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9', '.');
    }

    private static double Jaccard(IReadOnlySet<string> a, IReadOnlySet<string> b)
    {
        if (a.Count == 0 || b.Count == 0)
        {
            return 0;
        }

        var inter = a.Count(b.Contains);
        return inter / (double)(a.Count + b.Count - inter);
    }

    [GeneratedRegex(@"[A-Za-z_$@%][A-Za-z0-9_\-]{1,40}|::|:=|=>|->|\|\||&&|<<|>>|\$\(|\{%|%\}|<\?|\?>", RegexOptions.None, 2000)]
    private static partial Regex Token();

    [GeneratedRegex(@"""(?:[^""\\\n]|\\.){0,500}""|'(?:[^'\\\n]|\\.){0,500}'", RegexOptions.None, 2000)]
    private static partial Regex StringLiteral();
}
