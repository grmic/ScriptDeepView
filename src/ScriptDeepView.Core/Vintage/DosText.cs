using System.Text;

namespace ScriptDeepView.Core.Vintage;

/// <summary>Textes écrits sous MS-DOS, CP/M ou MSX : page de codes 437 et marque de fin de fichier Ctrl-Z.</summary>
public static class DosText
{
    private static readonly char[] Cp437 = BuildTable();

    /// <summary>Caractère de la page de codes 437 (les lettres accentuées y ont les mêmes codes qu'en 850 et sur MSX).</summary>
    public static char ToChar(byte b) => Cp437[b];

    /// <summary>
    /// Vrai si un texte qui n'est pas en UTF-8 semble venir de MS-DOS plutôt que de Windows ou de l'Amiga : « é », « è » et « à » sont
    /// codés entre 0x80 et 0x9F sous DOS, entre 0xC0 et 0xFF ailleurs.
    /// </summary>
    public static bool LooksLikeDos(ReadOnlySpan<byte> data)
    {
        int dos = 0, windows = 0;
        foreach (var b in data)
        {
            // 0x91 à 0x97 : guillemets, apostrophes et tirets de Windows-1252.
            if (b is (>= 0x80 and < 0x91) or (> 0x97 and < 0xA0) or (>= 0xB0 and < 0xC0))
            {
                dos++;
            }
            else if (b >= 0xC0)
            {
                windows += b is (>= 0xC0 and <= 0xDF) ? 0 : 1; // C0 à DF : aussi des traits de cadre DOS
            }
        }

        return dos > windows;
    }

    public static string Decode(ReadOnlySpan<byte> data)
    {
        var text = new StringBuilder(data.Length);
        foreach (var b in data)
        {
            text.Append(Cp437[b]);
        }

        return text.ToString();
    }

    /// <summary>Retire le remplissage final (Ctrl-Z, octets nuls) laissé par CP/M et MS-DOS.</summary>
    public static ReadOnlySpan<byte> TrimEndOfFile(ReadOnlySpan<byte> data)
    {
        var trimmed = data.TrimEnd((ReadOnlySpan<byte>)[0x1A, 0x00]);
        return trimmed.Length < data.Length && data[trimmed.Length] == 0x1A ? trimmed : data;
    }

    private static char[] BuildTable()
    {
        const string high =
            "ÇüéâäàåçêëèïîìÄÅÉæÆôöòûùÿÖÜ¢£¥₧ƒáíóúñÑªº¿⌐¬½¼¡«»░▒▓│┤╡╢╖╕╣║╗╝╜╛┐" +
            "└┴┬├─┼╞╟╚╔╩╦╠═╬╧╨╤╥╙╘╒╓╫╪┘┌█▄▌▐▀αßΓπΣσµτΦΘΩδ∞φε∩≡±≥≤⌠⌡÷≈°∙·√ⁿ²■\u00A0";
        var table = new char[256];
        for (var i = 0; i < 256; i++)
        {
            table[i] = i < 128 ? (char)i : high[i - 128];
        }

        return table;
    }
}
