using ScriptDeepView.AI.Analysis;
using ScriptDeepView.Core.Detection;
using ScriptDeepView.Core.Hashing;
using ScriptDeepView.Core.Model;
using ScriptDeepView.Storage;
using ScriptDeepView.Storage.Entities;

namespace ScriptDeepView.Application;

/// <summary>Enregistrement des corrections de langage indiquées par l'utilisateur.</summary>
public static class LanguageLearning
{
    private const int SampleChars = 1500;

    /// <summary>
    /// Enregistre le langage d'un fichier : empreinte, extension, interpréteur, mots caractéristiques et début du contenu
    /// (secrets masqués). Lève <see cref="InvalidDataException"/> si le fichier n'est pas du texte.
    /// </summary>
    public static async Task<LanguageCorrectionEntity> TeachAsync(ScanStore store, string path, ScriptLanguage language, long maxFileSizeBytes = 5 * 1024 * 1024, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (language == ScriptLanguage.Unknown || !Enum.IsDefined(language))
        {
            throw new ArgumentOutOfRangeException(nameof(language));
        }

        var info = new FileInfo(path);
        if (!info.Exists)
        {
            throw new FileNotFoundException(null, path);
        }

        if (info.Length > maxFileSizeBytes)
        {
            throw new InvalidDataException($"Fichier trop volumineux ({info.Length} octets).");
        }

        var data = await File.ReadAllBytesAsync(info.FullName, ct).ConfigureAwait(false);
        var text = TextDecoder.Decode(data, path)?.Text ?? throw new InvalidDataException("Fichier binaire : pas un script.");
        return await store.SaveCorrectionAsync(Create(info.FullName, FileHasher.Sha256(data), text, language), ct).ConfigureAwait(false);
    }

    public static LanguageCorrectionEntity Create(string path, string sha256, string content, ScriptLanguage language)
    {
        var features = LearnedLanguages.ExtractFeatures(content);
        var sample = SecretRedactor.Redact(content.Length > SampleChars * 2 ? content[..(SampleChars * 2)] : content);
        return new LanguageCorrectionEntity
        {
            Sha256 = sha256,
            Path = path.Length > 1024 ? path[^1024..] : path,
            Extension = Truncate(LearnedLanguages.NormalizeExtension(path), 32),
            Interpreter = Truncate(LearnedLanguages.Interpreter(content), 64),
            Language = language,
            Features = string.Join(' ', features),
            Sample = sample.Length > SampleChars ? sample[..SampleChars] : sample,
            CreatedAtUtc = DateTime.UtcNow,
        };
    }

    public static LanguageExample ToExample(LanguageCorrectionEntity c)
    {
        ArgumentNullException.ThrowIfNull(c);
        return new LanguageExample(
            c.Sha256,
            c.Extension,
            c.Interpreter,
            c.Features.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal),
            c.Language,
            c.Sample);
    }

    private static string? Truncate(string? s, int max) => s is null || s.Length <= max ? s : s[..max];
}
