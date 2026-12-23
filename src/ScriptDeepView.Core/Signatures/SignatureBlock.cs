using System.Text;

namespace ScriptDeepView.Core.Signatures;

/// <summary>
/// Bloc de signature placé à la fin d'un script PowerShell (<c># SIG # Begin signature block</c>), ou en commentaires XML dans
/// un fichier <c>.ps1xml</c>.
/// </summary>
/// <param name="ContentLength">Longueur du contenu signé : tout ce qui précède le bloc, sans le retour à la ligne qui l'introduit.</param>
/// <param name="Start">Position de la première ligne du bloc.</param>
/// <param name="Base64">Signature encodée ; <c>null</c> si le bloc est incomplet, trop grand ou contient autre chose.</param>
/// <param name="HasTrailingContent">Quelque chose suit le bloc : ce n'est pas couvert par la signature.</param>
public sealed record SignatureBlock(int ContentLength, int Start, string? Base64, bool HasTrailingContent)
{
    /// <summary>Une signature réelle fait 5 à 30 Ko.</summary>
    private const int MaxBase64Chars = 1024 * 1024;

    private const string Begin = "SIG # Begin signature block";
    private const string End = "SIG # End signature block";

    /// <summary>Bloc bien formé et suivi de rien : il ne contient pas de code.</summary>
    public bool IsInert => Base64 is not null && !HasTrailingContent;

    /// <summary>
    /// Texte sans les lignes encodées de la signature (la première ligne du bloc reste) : des milliers de caractères sans intérêt pour
    /// le lecteur ni pour l'IA. Un bloc qui contient ou précède autre chose est laissé entier : il pourrait cacher du code.
    /// </summary>
    public static string Strip(string text) => Find(text) is { IsInert: true } block ? text[..NextLine(text, block.Start)] : text;

    /// <summary>Cherche le dernier bloc du texte ; <c>null</c> s'il n'y en a pas.</summary>
    public static SignatureBlock? Find(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        foreach (var (prefix, suffix) in ((string, string)[])[("# ", string.Empty), ("<!-- ", " -->")])
        {
            var start = LastLine(text, prefix + Begin + suffix);
            if (start >= 0)
            {
                return Read(text, start, prefix, suffix);
            }
        }

        return null;
    }

    private static SignatureBlock Read(string text, int start, string prefix, string suffix)
    {
        var contentLength = start;
        if (contentLength > 0 && text[contentLength - 1] == '\n')
        {
            contentLength--;
            if (contentLength > 0 && text[contentLength - 1] == '\r')
            {
                contentLength--;
            }
        }

        var base64 = new StringBuilder();
        var position = NextLine(text, start);
        while (position < text.Length)
        {
            var next = NextLine(text, position);
            var line = text.AsSpan(position, next - position).TrimEnd();
            position = next;
            if (!line.StartsWith(prefix, StringComparison.Ordinal) || !line.EndsWith(suffix, StringComparison.Ordinal) || line.Length < prefix.Length + suffix.Length)
            {
                break;
            }

            var value = line[prefix.Length..^suffix.Length];
            if (value.Equals(End, StringComparison.OrdinalIgnoreCase))
            {
                return new SignatureBlock(contentLength, start, base64.Length == 0 ? null : base64.ToString(), !text.AsSpan(position).IsWhiteSpace());
            }

            if (value.ContainsAnyExcept(Base64Chars) || base64.Length + value.Length > MaxBase64Chars)
            {
                break;
            }

            base64.Append(value);
        }

        return new SignatureBlock(contentLength, start, null, HasTrailingContent: true);
    }

    private static readonly System.Buffers.SearchValues<char> Base64Chars =
        System.Buffers.SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/=");

    /// <summary>Dernière ligne exactement égale à <paramref name="line"/> (espaces de fin ignorés) : une simple mention dans du code ne compte pas.</summary>
    private static int LastLine(string text, string line)
    {
        var from = text.Length;
        while (from > 0)
        {
            var i = text.AsSpan(0, from).LastIndexOf(line, StringComparison.OrdinalIgnoreCase);
            if (i < 0)
            {
                return -1;
            }

            if ((i == 0 || text[i - 1] == '\n') && text.AsSpan(i + line.Length, NextLine(text, i) - i - line.Length).IsWhiteSpace())
            {
                return i;
            }

            from = i;
        }

        return -1;
    }

    private static int NextLine(string text, int from)
    {
        var i = text.IndexOf('\n', from);
        return i < 0 ? text.Length : i + 1;
    }
}
