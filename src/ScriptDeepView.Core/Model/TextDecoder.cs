using System.Text;

namespace ScriptDeepView.Core.Model;

/// <summary>Convertit le contenu brut d'un fichier en texte, en écartant les fichiers binaires.</summary>
public static class TextDecoder
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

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
