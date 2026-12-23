using System.Text;
using ScriptDeepView.Core.Vintage;

namespace ScriptDeepView.Core.Model;

/// <summary>Texte d'un fichier.</summary>
/// <param name="Text">Contenu lisible.</param>
/// <param name="Dialect">Dialecte établi par le format, pour un programme BASIC enregistré sous forme binaire.</param>
public sealed record DecodedText(string Text, BasicDialect Dialect = BasicDialect.Unknown);

/// <summary>Convertit le contenu brut d'un fichier en texte, en écartant les fichiers binaires.</summary>
public static class TextDecoder
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>Extensions des vieux langages, dont les fichiers viennent souvent de MS-DOS ou de CP/M.</summary>
    private static readonly string[] VintageExtensions = [".bas", ".asc", ".pas", ".pp", ".inc", ".asm", ".z80", ".a80", ".lgo", ".logo"];

    /// <summary>
    /// Décode le contenu d'un fichier en tenant compte de son nom ; renvoie <c>null</c> si le fichier semble binaire.
    /// Les programmes BASIC binaires sont restitués sous forme de listing.
    /// </summary>
    public static DecodedText? Decode(ReadOnlySpan<byte> data, string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (TokenizedBasic.TryDecode(data, out var dialect) is { } listing)
        {
            return new DecodedText(listing, dialect);
        }

        if (VintageExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
        {
            var trimmed = DosText.TrimEndOfFile(data);
            if (!trimmed.Contains((byte)0) && !IsUtf8(trimmed) && DosText.LooksLikeDos(trimmed))
            {
                return new DecodedText(DosText.Decode(trimmed));
            }

            data = trimmed;
        }

        return TryDecode(data) is { } text ? new DecodedText(text) : null;
    }

    private static bool IsUtf8(ReadOnlySpan<byte> data) => System.Text.Unicode.Utf8.IsValid(data);

    /// <summary>Décode le contenu ; renvoie <c>null</c> si le fichier semble binaire.</summary>
    public static string? TryDecode(ReadOnlySpan<byte> data)
    {
        if (data.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]))
        {
            return Encoding.UTF8.GetString(data[3..]);
        }

        if (data.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE]))
        {
            return Encoding.Unicode.GetString(data[2..]);
        }

        if (data.StartsWith((ReadOnlySpan<byte>)[0xFE, 0xFF]))
        {
            return Encoding.BigEndianUnicode.GetString(data[2..]);
        }

        var probe = data[..Math.Min(data.Length, 8192)];
        if (probe.Contains((byte)0))
        {
            return null;
        }

        try
        {
            return StrictUtf8.GetString(data);
        }
        catch (DecoderFallbackException)
        {
            // Scripts Windows historiques : Latin-1 est un repli sans perte d'octets.
            return Encoding.Latin1.GetString(data);
        }
    }
}
