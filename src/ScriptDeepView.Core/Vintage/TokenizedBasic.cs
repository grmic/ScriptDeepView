using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace ScriptDeepView.Core.Vintage;

/// <summary>
/// Lit les programmes BASIC enregistrés sous forme binaire (« tokenisée ») par GW-BASIC/BASICA, MSX BASIC et le BASIC V2 du Commodore 64,
/// et en restitue le listing. Seule la lecture est faite : rien n'est exécuté, et le fichier n'est jamais modifié.
/// </summary>
/// <remarks>
/// Les trois formats enchaînent des lignes : adresse de la ligne suivante (2 octets), numéro (2 octets), instructions codées, octet nul.
/// Cette structure est vérifiée avant d'accepter un fichier, car un premier octet 0xFF ne suffit pas à reconnaître un programme.
/// </remarks>
public static class TokenizedBasic
{
    private const int MaxLines = 65_536;
    private const ushort C64Start = 0x0801;

    // Mots-clés à partir du code 0x80 ; « ? » : code inutilisé.
    private static readonly string[] Gw = Table("? END FOR NEXT DATA INPUT DIM READ LET GOTO RUN IF RESTORE GOSUB RETURN REM STOP PRINT CLEAR LIST NEW ON WAIT DEF POKE CONT ? ? OUT LPRINT LLIST ? WIDTH ELSE TRON TROFF SWAP ERASE EDIT ERROR RESUME DELETE AUTO RENUM DEFSTR DEFINT DEFSNG DEFDBL LINE WHILE WEND CALL ? ? ? WRITE OPTION RANDOMIZE OPEN CLOSE LOAD MERGE SAVE COLOR CLS MOTOR BSAVE BLOAD SOUND BEEP PSET PRESET SCREEN KEY LOCATE ? TO THEN TAB( STEP USR FN SPC( NOT ERL ERR STRING$ USING INSTR ' VARPTR CSRLIN POINT OFF INKEY$ ? ? ? ? ? ? ? > = < + - * / ^ AND OR XOR EQV IMP MOD \\");
    private static readonly string[] GwFd = Table("? CVI CVS CVD MKI$ MKS$ MKD$ ? ? ? ? EXTERR");
    private static readonly string[] GwFe = Table("? FILES FIELD SYSTEM NAME LSET RSET KILL PUT GET RESET COMMON CHAIN DATE$ TIME$ PAINT COM CIRCLE DRAW PLAY TIMER ERDEV IOCTL CHDIR MKDIR RMDIR SHELL ENVIRON VIEW WINDOW PMAP PALETTE LCOPY CALLS ? ? NOISE PCOPY TERM LOCK UNLOCK");
    private static readonly string[] GwFf = Table("? LEFT$ RIGHT$ MID$ SGN INT ABS SQR RND SIN LOG EXP COS TAN ATN FRE INP POS LEN STR$ VAL ASC CHR$ PEEK SPACE$ OCT$ HEX$ LPOS CINT CSNG CDBL FIX PEN STICK STRIG EOF LOC LOF");
    private static readonly string[] Msx = Table("? END FOR NEXT DATA INPUT DIM READ LET GOTO RUN IF RESTORE GOSUB RETURN REM STOP PRINT CLEAR LIST NEW ON WAIT DEF POKE CONT CSAVE CLOAD OUT LPRINT LLIST CLS WIDTH ELSE TRON TROFF SWAP ERASE ERROR RESUME DELETE AUTO RENUM DEFSTR DEFINT DEFSNG DEFDBL LINE OPEN FIELD GET PUT CLOSE LOAD MERGE FILES LSET RSET SAVE LFILES CIRCLE COLOR DRAW PAINT BEEP PLAY PSET PRESET SOUND SCREEN VPOKE SPRITE VDP BASE CALL TIME KEY MAX MOTOR BLOAD BSAVE DSKO$ SET NAME KILL IPL COPY CMD LOCATE TO THEN TAB( STEP USR FN SPC( NOT ERL ERR STRING$ USING INSTR ' VARPTR CSRLIN ATTR$ DSKI$ OFF INKEY$ POINT > = < + - * / ^ AND OR XOR EQV IMP MOD \\");
    private static readonly string[] MsxFf = Table("? LEFT$ RIGHT$ MID$ SGN INT ABS SQR RND SIN LOG EXP COS TAN ATN FRE INP POS LEN STR$ VAL ASC CHR$ PEEK VPEEK SPACE$ OCT$ HEX$ LPOS BIN$ CINT CSNG CDBL FIX STICK STRIG PDL PAD DSKF FPOS CVI CVS CVD EOF LOC LOF MKI$ MKS$ MKD$");
    private static readonly string[] C64 = Table("END FOR NEXT DATA INPUT# INPUT DIM READ LET GOTO RUN IF RESTORE GOSUB RETURN REM STOP ON WAIT LOAD SAVE VERIFY DEF POKE PRINT# PRINT CONT LIST CLR CMD SYS OPEN CLOSE GET NEW TAB( TO FN SPC( THEN NOT STEP + - * / ^ AND OR > = < SGN INT ABS USR FRE POS SQR RND LOG EXP COS SIN TAN ATN PEEK LEN STR$ VAL ASC CHR$ LEFT$ RIGHT$ MID$ GO");

    // Clés de l'enregistrement « protégé » de GW-BASIC (SAVE "…",P), publiées par Paul Kocher (The Cryptogram, 1994).
    private static ReadOnlySpan<byte> Key13 => [0xA9, 0x84, 0x8D, 0xCD, 0x75, 0x83, 0x43, 0x63, 0x24, 0x83, 0x19, 0xF7, 0x9A];

    private static ReadOnlySpan<byte> Key11 => [0x1E, 0x1D, 0xC4, 0x77, 0x26, 0x97, 0xE0, 0x74, 0x59, 0x88, 0x7C];

    /// <summary>Décode le programme ; <c>null</c> si le contenu n'a pas la structure d'un BASIC binaire connu.</summary>
    /// <param name="data">Contenu du fichier.</param>
    /// <param name="dialect">Dialecte déterminé par le format.</param>
    public static string? TryDecode(ReadOnlySpan<byte> data, out BasicDialect dialect)
    {
        dialect = BasicDialect.Unknown;
        if (data.Length < 8)
        {
            return null;
        }

        if (BinaryPrimitives.ReadUInt16LittleEndian(data) == C64Start)
        {
            dialect = BasicDialect.Commodore64;
            return DecodeC64(data[2..]);
        }

        if (data[0] == 0xFF)
        {
            return DecodeMicrosoft(data[1..], out dialect);
        }

        if (data[0] == 0xFE)
        {
            // Même premier octet que les fichiers BSAVE du MSX (code machine) : la structure des lignes les départage.
            var text = DecodeMicrosoft(Unprotect(data[1..]), out dialect);
            return dialect == BasicDialect.GwBasic ? text : null;
        }

        return null;
    }

    /// <summary>Nom d'un format BASIC binaire reconnu à son en-tête mais non décodé ; <c>null</c> sinon.</summary>
    public static string? UnsupportedFormat(ReadOnlySpan<byte> data) => data switch
    {
        [0xFC, 0x00, ..] => "QuickBASIC 4.x",
        [0xF4 or 0xF5, 0x00, ..] => "AmigaBASIC",
        _ => null,
    };

    private static string[] Table(string words) => words.Split(' ');

    private static byte[] Unprotect(ReadOnlySpan<byte> data)
    {
        var output = new byte[data.Length];
        for (var i = 0; i < data.Length; i++)
        {
            var c = data[i] - (11 - (i % 11));
            c = (c & 0xFF) ^ Key13[i % 13] ^ Key11[i % 11];
            output[i] = (byte)(c + 13 - (i % 13));
        }

        return output;
    }

    private static string? DecodeMicrosoft(ReadOnlySpan<byte> data, out BasicDialect dialect)
    {
        dialect = BasicDialect.Unknown;
        var output = new StringBuilder(data.Length * 2);
        var position = 0;
        var previousNumber = -1;
        var origin = -1; // adresse en mémoire du début du programme
        for (var count = 0; count < MaxLines; count++)
        {
            if (position + 2 > data.Length)
            {
                return null; // pas de marque de fin : fichier tronqué ou autre format
            }

            var link = BinaryPrimitives.ReadUInt16LittleEndian(data[position..]);
            if (link == 0)
            {
                break;
            }

            if (position + 5 > data.Length)
            {
                return null;
            }

            var number = BinaryPrimitives.ReadUInt16LittleEndian(data[(position + 2)..]);
            var end = LineEnd(data, position + 4);
            if (end < 0 || number <= previousNumber)
            {
                return null;
            }

            // Chaque ligne donne l'adresse de la suivante : l'origine du programme doit rester la même du début à la fin.
            var lineOrigin = (link - (end + 1)) & 0xFFFF;
            if (origin < 0)
            {
                origin = lineOrigin;
                // Le programme commence en 8001h (32 Ko de RAM ou plus) ou C001h/E001h sur MSX, dans la moitié basse de la mémoire sous GW-BASIC.
                dialect = origin >= 0x8000 ? BasicDialect.Msx : BasicDialect.GwBasic;
            }
            else if (lineOrigin != origin)
            {
                dialect = BasicDialect.Unknown;
                return null;
            }

            AppendMicrosoftLine(output, number, data[(position + 4)..end], dialect == BasicDialect.Msx);
            previousNumber = number;
            position = end + 1;
        }

        return previousNumber < 0 ? null : output.ToString();
    }

    /// <summary>Position de l'octet nul qui termine la ligne : une constante numérique peut elle-même contenir des octets nuls.</summary>
    private static int LineEnd(ReadOnlySpan<byte> data, int start)
    {
        var raw = false; // chaîne, DATA ou REM : octets de texte
        var inString = false;
        var inData = false;
        for (var i = start; i < data.Length; i++)
        {
            var b = data[i];
            if (b == 0)
            {
                return i;
            }

            if (b == '"')
            {
                inString = !inString;
            }
            else if (inData && !inString && b == ':')
            {
                inData = false;
            }
            else if (!raw && !inString && !inData)
            {
                inData = b == 0x84;
                raw = b == 0x8F;
                i += ConstantLength(b);
            }
        }

        return -1;
    }

    /// <summary>Nombre d'octets qui suivent un code de constante.</summary>
    private static int ConstantLength(byte code) => code switch
    {
        0x0F => 1,
        0x0B or 0x0C or 0x0D or 0x0E or 0x1C => 2,
        0x1D => 4,
        0x1F => 8,
        _ => 0,
    };

    private static void AppendMicrosoftLine(StringBuilder output, int number, ReadOnlySpan<byte> code, bool msx)
    {
        var writer = new LineWriter(output, number);
        var inString = false;
        var inData = false;
        for (var i = 0; i < code.Length; i++)
        {
            var b = code[i];
            if (b == '"')
            {
                inString = !inString;
                writer.Text('"');
                continue;
            }

            if (inString || (inData && b != ':'))
            {
                writer.Text(DosChar(b));
                continue;
            }

            inData = false;
            var length = ConstantLength(b);
            if (length > 0)
            {
                if (i + length >= code.Length + 1)
                {
                    break;
                }

                writer.Word(Constant(b, code.Slice(i + 1, length), msx));
                i += length;
                continue;
            }

            switch (b)
            {
                case >= 0x11 and <= 0x1B:
                    writer.Word((b - 0x11).ToString(CultureInfo.InvariantCulture));
                    break;

                // « ' » est codé « :REM' » et ELSE « :ELSE » : les deux-points ne font pas partie du listing.
                case (byte)':' when i + 2 < code.Length && code[i + 1] == 0x8F && code[i + 2] == (msx ? 0xE6 : 0xD9):
                    writer.Text('\'');
                    writer.Rest(code[(i + 3)..]);
                    i = code.Length;
                    break;
                case (byte)':' when i + 1 < code.Length && code[i + 1] == 0xA1:
                    break;
                case 0x8F:
                    writer.Word("REM");
                    writer.Rest(code[(i + 1)..]);
                    i = code.Length;
                    break;
                case 0x84:
                    inData = true;
                    writer.Word("DATA");
                    break;

                // GW-BASIC code WHILE par deux octets, dont le second est celui de « + ».
                case 0xB1 when !msx:
                    writer.Word("WHILE");
                    i += i + 1 < code.Length && code[i + 1] == 0xE9 ? 1 : 0;
                    break;
                case 0xFF or 0xFE or 0xFD when i + 1 < code.Length && (b == 0xFF || !msx):
                    var table = b switch { 0xFE => GwFe, 0xFD => GwFd, _ => msx ? MsxFf : GwFf };
                    writer.Word(Keyword(table, code[++i]));
                    break;
                case >= 0x80:
                    writer.Word(Keyword(msx ? Msx : Gw, b));
                    break;
                default:
                    writer.Text(DosChar(b));
                    break;
            }
        }

        output.Append('\n');
    }

    private static string Constant(byte code, ReadOnlySpan<byte> value, bool msx) => code switch
    {
        0x0F => value[0].ToString(CultureInfo.InvariantCulture),
        0x0B => "&O" + Convert.ToString(BinaryPrimitives.ReadUInt16LittleEndian(value), 8),
        0x0C => "&H" + BinaryPrimitives.ReadUInt16LittleEndian(value).ToString("X", CultureInfo.InvariantCulture),
        0x1C => BinaryPrimitives.ReadInt16LittleEndian(value).ToString(CultureInfo.InvariantCulture),
        0x1D or 0x1F => Real(value, msx),
        _ => BinaryPrimitives.ReadUInt16LittleEndian(value).ToString(CultureInfo.InvariantCulture),
    };

    /// <summary>Nombre réel : décimal codé binaire sur MSX, format binaire de Microsoft (mantisse puis exposant) sous GW-BASIC.</summary>
    private static string Real(ReadOnlySpan<byte> value, bool msx)
    {
        var isDouble = value.Length == 8;
        string text;
        if (msx)
        {
            // Un octet qui n'est pas du décimal codé binaire (fichier abîmé) ne donne aucun nombre.
            var scientific = "0." + Convert.ToHexString(value[1..]) + "E" + ((value[0] & 0x7F) - 0x40).ToString(CultureInfo.InvariantCulture);
            text = value[0] == 0
                ? "0"
                : value[1..].IndexOfAnyInRange((byte)0xA0, (byte)0xFF) < 0 && double.TryParse(scientific, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
                    ? Shorten(parsed, isDouble ? 14 : 6)
                    : "?";
        }
        else
        {
            var exponent = value[^1];
            double mantissa = value[^2] | 0x80;
            for (var i = value.Length - 3; i >= 0; i--)
            {
                mantissa = (mantissa * 256) + value[i];
            }

            var number = exponent == 0 ? 0 : mantissa * Math.Pow(2, exponent - 128 - (8 * (value.Length - 1)));
            text = Shorten((value[^2] & 0x80) != 0 ? -number : number, isDouble ? 16 : 7);
        }

        // Sous GW-BASIC, le suffixe conserve la précision déclarée : « ! » simple, « # » double. Le MSX l'affiche sans suffixe.
        if (msx)
        {
            return text;
        }

        if (isDouble)
        {
            return text.Contains('E', StringComparison.Ordinal) ? text.Replace('E', 'D') : text + "#";
        }

        return text.AsSpan().IndexOfAny('.', 'E') >= 0 ? text : text + "!";
    }

    private static string Shorten(double number, int digits)
    {
        var text = number.ToString("G" + digits.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
        return text.StartsWith("0.", StringComparison.Ordinal) ? text[1..] : text;
    }

    private static string? DecodeC64(ReadOnlySpan<byte> data)
    {
        var output = new StringBuilder(data.Length * 2);
        var position = 0;
        var previousNumber = -1;
        var lowercase = data.IndexOf((byte)0x0E) >= 0 || data.IndexOf("(14)"u8) >= 0; // passage en minuscules
        while (position + 5 <= data.Length)
        {
            var link = BinaryPrimitives.ReadUInt16LittleEndian(data[position..]);
            if (link == 0)
            {
                break;
            }

            var number = BinaryPrimitives.ReadUInt16LittleEndian(data[(position + 2)..]);
            var length = data[(position + 4)..].IndexOf((byte)0);
            // Une ligne tient dans 256 octets et donne l'adresse de la suivante.
            if (number <= previousNumber || number > 63_999 || length is < 0 or > 255 || link != C64Start + position + 5 + length)
            {
                // Un lanceur « 10 SYS 2064 » est parfois suivi de code machine sans marque de fin.
                break;
            }

            AppendC64Line(output, number, data.Slice(position + 4, length), lowercase);
            previousNumber = number;
            position += 5 + length;
        }

        return previousNumber < 0 ? null : output.ToString();
    }

    private static void AppendC64Line(StringBuilder output, int number, ReadOnlySpan<byte> code, bool lowercase)
    {
        var writer = new LineWriter(output, number);
        var inString = false;
        var inData = false;
        var inRemark = false;
        foreach (var b in code)
        {
            if (b == '"')
            {
                inString = !inString;
                writer.Text('"');
            }
            else if (inString || inRemark || (inData && b != ':') || b < 0x80)
            {
                inData &= inString || b != ':';
                if (inString)
                {
                    writer.Raw(Petscii(b, lowercase));
                }
                else if (inRemark)
                {
                    writer.Raw(b < 0x80 ? Petscii(b, lowercase) : ".");
                }
                else
                {
                    writer.Text(b is >= 0x20 and < 0x5F ? (char)b : ' ');
                }
            }
            else
            {
                inData = b == 0x83;
                inRemark = b == 0x8F;
                writer.Word(b == 0xFF ? "π" : b - 0x80 < C64.Length ? C64[b - 0x80] : Code(b));
            }
        }

        output.Append('\n');
    }

    private static string Petscii(byte b, bool lowercase) => b switch
    {
        0x05 => "{white}",
        0x11 => "{down}",
        0x12 => "{rvson}",
        0x13 => "{home}",
        0x14 => "{del}",
        0x1C => "{red}",
        0x1D => "{right}",
        0x1E => "{green}",
        0x1F => "{blue}",
        0x90 => "{black}",
        0x91 => "{up}",
        0x92 => "{rvsoff}",
        0x93 => "{clear}",
        0x9D => "{left}",
        0x9E => "{yellow}",
        0x5C => "£",
        0x5E => "↑",
        0x5F => "←",
        0xA0 => " ",
        >= 0x41 and <= 0x5A => ((char)(lowercase ? b + 32 : b)).ToString(),
        >= 0x61 and <= 0x7A when lowercase => ((char)(b - 32)).ToString(),
        >= 0xC1 and <= 0xDA when lowercase => ((char)(b - 0x80)).ToString(),
        >= 0x20 and <= 0x5D => ((char)b).ToString(),
        _ => Code(b),
    };

    private static string Code(byte b) => "{$" + b.ToString("x2", CultureInfo.InvariantCulture) + "}";

    private static string Keyword(string[] table, byte code) =>
        code >= 0x80 && code - 0x80 < table.Length && table[code - 0x80] != "?" ? table[code - 0x80] : Code(code);

    private static char DosChar(byte b) => b < 0x20 ? b == 0x09 ? '\t' : ' ' : DosText.ToChar(b);

    /// <summary>Écrit une ligne de listing en séparant les mots-clés collés (« FORI=1TO10 » devient « FOR I=1 TO 10 »).</summary>
    private ref struct LineWriter
    {
        private readonly StringBuilder _output;
        private readonly int _start;
        private bool _afterKeyword;

        public LineWriter(StringBuilder output, int number)
        {
            _output = output;
            output.Append(number.ToString(CultureInfo.InvariantCulture)).Append(' ');
            _start = output.Length;
        }

        public void Word(string word)
        {
            var alphanumeric = char.IsAsciiLetterOrDigit(word[0]) || word[0] is '&' or '.';
            var keyword = word.Length > 1 && char.IsAsciiLetterUpper(word[0]);
            if (_output.Length > _start && alphanumeric)
            {
                var last = _output[^1];
                if (_afterKeyword || (keyword && (char.IsAsciiLetterOrDigit(last) || last is '$' or '%' or '!' or '#' or ')' or '"' or '.')))
                {
                    Space();
                }
            }

            _output.Append(word);
            _afterKeyword = keyword && word is not ("FN" or "USR") && char.IsAsciiLetterUpper(word[^1]);
        }

        public void Text(char c)
        {
            if (_afterKeyword && char.IsAsciiLetterOrDigit(c))
            {
                Space();
            }

            _afterKeyword = false;
            _output.Append(c);
        }

        public void Raw(string text)
        {
            _afterKeyword = false;
            _output.Append(text);
        }

        public void Rest(ReadOnlySpan<byte> text)
        {
            _afterKeyword = false;
            foreach (var b in text)
            {
                _output.Append(DosChar(b));
            }
        }

        private readonly void Space()
        {
            if (_output[^1] != ' ')
            {
                _output.Append(' ');
            }
        }
    }
}
