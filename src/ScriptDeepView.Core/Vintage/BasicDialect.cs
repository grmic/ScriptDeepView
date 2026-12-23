using System.Text.RegularExpressions;
using ScriptDeepView.Core.Model;

namespace ScriptDeepView.Core.Vintage;

/// <summary>Dialectes de BASIC distingués par l'analyse.</summary>
public enum BasicDialect
{
    Unknown = 0,
    GwBasic,
    Msx,
    Msx2,
    Commodore64,
    Amiga,
    QuickBasic,
}

/// <summary>
/// Reconnaît le dialecte d'un listing BASIC d'après les instructions propres à chaque machine. Les dialectes de Microsoft se
/// ressemblent beaucoup : sans indice propre à une machine, le dialecte reste inconnu.
/// </summary>
public static partial class BasicDialects
{
    private static readonly (BasicDialect Dialect, Regex Pattern, int Weight)[] Signals =
    [
        (BasicDialect.Commodore64, C64Strong(), 4),
        (BasicDialect.Commodore64, C64Weak(), 2),
        (BasicDialect.Msx, MsxStrong(), 4),
        (BasicDialect.Msx, MsxWeak(), 1),
        (BasicDialect.GwBasic, GwStrong(), 3),
        (BasicDialect.GwBasic, GwWeak(), 1),
        (BasicDialect.Amiga, AmigaStrong(), 5),
        (BasicDialect.Amiga, AmigaWeak(), 1),
        (BasicDialect.QuickBasic, QuickBasicStrong(), 4),
    ];

    /// <summary>Dialecte du programme et instruction qui l'a révélé.</summary>
    /// <param name="content">Listing.</param>
    /// <param name="known">Dialecte déjà établi par le format du fichier binaire.</param>
    public static (BasicDialect Dialect, string Evidence) Detect(string content, BasicDialect known = BasicDialect.Unknown)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (known != BasicDialect.Unknown)
        {
            return known == BasicDialect.Msx && Msx2Only().Match(content) is { Success: true } m2
                ? (BasicDialect.Msx2, Evidence(m2))
                : (known, "format binaire");
        }

        var scores = new Dictionary<BasicDialect, (int Score, string Evidence)>();
        foreach (var (dialect, pattern, weight) in Signals)
        {
            // Une instruction répétée ne compte pas plus de trois fois.
            var count = 0;
            var match = pattern.Match(content);
            var first = match;
            for (; match.Success && count < 3; match = match.NextMatch())
            {
                count++;
            }

            if (count > 0)
            {
                var (score, evidence) = scores.GetValueOrDefault(dialect, (0, Evidence(first)));
                scores[dialect] = (score + (count * weight), evidence);
            }
        }

        if (scores.Count == 0)
        {
            return (BasicDialect.Unknown, string.Empty);
        }

        var ordered = scores.OrderByDescending(s => s.Value.Score).ToList();
        if (ordered[0].Value.Score < 2 || (ordered.Count > 1 && ordered[1].Value.Score == ordered[0].Value.Score))
        {
            return (BasicDialect.Unknown, string.Empty);
        }

        var best = ordered[0].Key;
        return best == BasicDialect.Msx && Msx2Only().Match(content) is { Success: true } msx2
            ? (BasicDialect.Msx2, Evidence(msx2))
            : (best, ordered[0].Value.Evidence);
    }

    public static LanguageVersion? ToVersion(string content, BasicDialect known)
    {
        var (dialect, evidence) = Detect(content, known);
        return Name(dialect) is { } name ? new LanguageVersion(name, evidence) : null;
    }

    public static string? Name(BasicDialect dialect) => dialect switch
    {
        BasicDialect.GwBasic => "GW-BASIC",
        BasicDialect.Msx => "MSX BASIC",
        BasicDialect.Msx2 => "MSX2 BASIC",
        BasicDialect.Commodore64 => "Commodore 64 BASIC V2",
        BasicDialect.Amiga => "AmigaBASIC",
        BasicDialect.QuickBasic => "QBasic / QuickBASIC",
        _ => null,
    };

    private static string Evidence(Match match)
    {
        var text = match.Value.Trim();
        return text.Length > 40 ? text[..40] : text;
    }

    // Registres du C64 (VIC 53248+, SID 54272+, CIA 56320+), couleurs, touches de contrôle et SYS avec une adresse décimale.
    [GeneratedRegex(@"\b(POKE|PEEK)\s*\(?\s*(5[3-6]\d{3}|646|650|657|788|789|808)\b|\{(clear|clr|home|rvson|rvs on|down|white)\}|\bCHR\$\(147\)|\bTI\$|\bVERIFY\b", RegexOptions.IgnoreCase)]
    private static partial Regex C64Strong();

    [GeneratedRegex(@"\bSYS\s*\(?\d{3,5}|\bGET\s*[A-Z]\w?\$|\bOPEN\s*\d+\s*,\s*\d+|\bRND\(-TI\)|\bCLR\b", RegexOptions.IgnoreCase)]
    private static partial Regex C64Weak();

    [GeneratedRegex(@"\bVPOKE\b|\bVPEEK\b|\bVDP\s*\(|\bSPRITE\s*\$|\bPUT\s*SPRITE\b|\bDEF\s*USR\s*\d?\s*=\s*&H[89A-F][0-9A-F]{3}|\bON\s*(SPRITE|INTERVAL|STRIG)\b|\b(SPRITE|INTERVAL)\s*ON\b|\bBASE\s*\(\d|\bCLEAR\s*\d+\s*,\s*&H[89A-F]|\bC(LOAD|SAVE)\b|\bMAXFILES\b|\b(COPY|SET)\s*(PAGE|SCREEN|ADJUST|BEEP|TITLE|PROMPT|PASSWORD)\b|\bCOLOR\s*(=|SPRITE)", RegexOptions.IgnoreCase)]
    private static partial Regex MsxStrong();

    [GeneratedRegex(@"\bPLAY\s*""[^""]*""\s*,|\bST(ICK|RIG)\s*\(\s*0\s*\)|\bTIME\s*=|\bPAD\s*\(|\bSOUND\s*(\d|1[0-3])\s*,|\bSCREEN\s*[1-3]\s*(:|,|$)|\bKEY\s*OFF|\bBIN\$|\bPOKE\s*&H[EF][0-9A-F]{3}", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex MsxWeak();

    /// <summary>Instructions apparues avec le MSX BASIC 2.0.</summary>
    [GeneratedRegex(@"\bSCREEN\s*([4-9]|1[0-2])\b|\bSET\s*(PAGE|ADJUST|BEEP|TITLE|PROMPT|PASSWORD|SCREEN|TIME|DATE|SCROLL|VIDEO)\b|\bGET\s*(DATE|TIME)\b|\bCOLOR\s*(=|SPRITE)|\bCOPY\s*\(|\b(VDP)\s*\((9|1\d|2[0-4])\)|\bCALL\s*MEMINI\b|_MEMINI\b|\bMEM:", RegexOptions.IgnoreCase)]
    private static partial Regex Msx2Only();

    [GeneratedRegex(@"\bDEF\s*SEG\b|\bSHELL\b|\bPCOPY\b|\bENVIRON\b|\b(CH|MK|RM)DIR\b|\bKEY\s*\(\d+\)\s*(ON|OFF|STOP)\b|\bON\s*KEY\s*\(|\bPMAP\b|\bSCREEN\s*[789]\b|\bWIDTH\s*(80|""LPT1)|\bOPEN\s*""COM\d:|\bPALETTE\b|\bSYSTEM\s*(:|$)|\bLOCK\s*#|\bDATE\$|\bTIME\$", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex GwStrong();

    [GeneratedRegex(@"\bWHILE\b|\bWEND\b|\bRANDOMIZE\b|\bLOCATE\s*\d+\s*,\s*\d+\s*,\s*[01]|\bCHR\$\((17[6-9]|1[89]\d|2[01]\d|22[0-3])\)|\bLPRINT\b|\bTIMER\b|\bVIEW\b|\bCHAIN\b|\bOPTION\s*BASE\b", RegexOptions.IgnoreCase)]
    private static partial Regex GwWeak();

    [GeneratedRegex(@"\bLIBRARY\s*""[\w.:/]+\.library""|\bLIBRARY\s*CLOSE\b|\bDECLARE\s+FUNCTION\s+\w+[&%!#$]?\s*(\([^)]*\))?\s*LIBRARY\b|\bWINDOW\s*(CLOSE|OUTPUT)\b|\bWINDOW\s+\d+\s*,\s*""[^""]*""\s*,|\bMENU\s+(\d+\s*,|RESET|ON|OFF|STOP)|\bON\s+(MENU|MOUSE|COLLISION|BREAK)\b|\bOBJECT\.\w+|\bSAY\s+(TRANSLATE\$|"")|\bTRANSLATE\$|\bMOUSE\s*\(|\bSCREEN\s+\d+\s*,\s*\d{3}\s*,\s*\d{3}\s*,", RegexOptions.IgnoreCase)]
    private static partial Regex AmigaStrong();

    [GeneratedRegex(@"^\s*SUB\s+[\w.]+\s*(\([^)]*\))?\s*STATIC\b|\bPOKE[WL]\b|\bPEEK[WL]\b|\bWAVE\s+\d|\bAREAFILL\b|\bLOCATE\s+\d+\s*,\s*\d+\s*:", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex AmigaWeak();

    [GeneratedRegex(@"^\s*DECLARE\s+(SUB|FUNCTION)\s+(?!.*\bLIBRARY\b)|\bSELECT\s+CASE\b|^\s*TYPE\s+\w+\s*$|\b(DIM|REDIM|COMMON)\s+SHARED\b|\$(DYNAMIC|STATIC|INCLUDE)\b|^\s*DO\s*(WHILE\b|UNTIL\b|$)|^\s*END\s+(FUNCTION|TYPE)\b|\bDEF\s+SEG\s*=\s*VARSEG", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex QuickBasicStrong();
}
