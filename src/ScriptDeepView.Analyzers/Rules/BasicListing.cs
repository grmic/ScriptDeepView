using System.Text.RegularExpressions;
using ScriptDeepView.Core.Model;

namespace ScriptDeepView.Analyzers.Rules;

/// <summary>Ligne d'un listing BASIC numéroté.</summary>
/// <param name="Index">Position dans le fichier (0 : première ligne).</param>
/// <param name="Number">Numéro BASIC.</param>
/// <param name="Code">Ligne dont les chaînes, les DATA et les remarques sont remplacées par des espaces : les colonnes sont conservées.</param>
internal sealed record BasicLine(int Index, int Number, string Code);

/// <summary>Lecture d'un listing BASIC numéroté, pour les règles qui suivent le programme d'une ligne à l'autre.</summary>
internal static partial class BasicListing
{
    /// <summary>Lignes numérotées ; liste vide si le programme n'est pas entièrement numéroté (QBasic, AmigaBASIC).</summary>
    public static IReadOnlyList<BasicLine> Read(ScriptSource source)
    {
        var lines = new List<BasicLine>();
        for (var i = 0; i < source.Lines.Count; i++)
        {
            var text = source.Lines[i];
            if (string.IsNullOrWhiteSpace(text))
            {
                continue;
            }

            var match = LineNumber().Match(text);
            if (!match.Success || !int.TryParse(match.Groups[1].ValueSpan, out var number))
            {
                return [];
            }

            lines.Add(new BasicLine(i, number, Blank(text)));
        }

        return lines;
    }

    private static string Blank(string line)
    {
        var chars = line.ToCharArray();
        for (var i = 0; i < chars.Length; i++)
        {
            if (chars[i] == '"')
            {
                for (i++; i < chars.Length && chars[i] != '"'; i++)
                {
                    chars[i] = ' ';
                }
            }
            else if (chars[i] == '\'' || StartsWith(line, i, "REM"))
            {
                Array.Fill(chars, ' ', i, chars.Length - i);
                break;
            }
            else if (StartsWith(line, i, "DATA"))
            {
                for (i += 4; i < chars.Length && chars[i] != ':'; i++)
                {
                    chars[i] = ' ';
                }
            }
        }

        return new string(chars);
    }

    /// <summary>Mot-clé en début d'instruction (« DATA » dans « UPDATA$ » n'en est pas un).</summary>
    private static bool StartsWith(string line, int index, string keyword)
    {
        if (string.Compare(line, index, keyword, 0, keyword.Length, StringComparison.OrdinalIgnoreCase) != 0)
        {
            return false;
        }

        var before = line.AsSpan(0, index).TrimEnd();
        return before.IsEmpty || before[^1] is ':' || char.IsAsciiDigit(before[^1]) || before.EndsWith("THEN", StringComparison.OrdinalIgnoreCase) || before.EndsWith("ELSE", StringComparison.OrdinalIgnoreCase);
    }

    [GeneratedRegex(@"^\s*(\d{1,5})(?!\d)")]
    private static partial Regex LineNumber();
}
