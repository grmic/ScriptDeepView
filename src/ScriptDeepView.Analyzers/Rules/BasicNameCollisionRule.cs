using System.Text.RegularExpressions;
using ScriptDeepView.Core.Analysis;
using ScriptDeepView.Core.Model;
using ScriptDeepView.Core.Vintage;

namespace ScriptDeepView.Analyzers.Rules;

/// <summary>
/// BASIC du Commodore 64 et du MSX : seuls les deux premiers caractères d'un nom de variable comptent. VIES et VITESSE y désignent donc la
/// même variable, sans aucun message d'erreur.
/// </summary>
public sealed partial class BasicNameCollisionRule : IRule
{
    public BasicNameCollisionRule(RuleDescriptor descriptor)
    {
        Descriptor = descriptor;
        Fingerprint = string.Join('\u001f', descriptor.Id, descriptor.Severity, Name().ToString(), Keyword().ToString(), 1);
    }

    public RuleDescriptor Descriptor { get; }

    public string Fingerprint { get; }

    public IEnumerable<Finding> Analyze(ScriptSource source, ICollection<SkippedCheck>? skipped = null)
    {
        if (BasicDialects.Detect(source.Content, source.Dialect).Dialect is not (BasicDialect.Commodore64 or BasicDialect.Msx or BasicDialect.Msx2))
        {
            yield break;
        }

        // Clé : deux caractères, type et tableau ou non (A, A$ et A( sont trois variables distinctes).
        var first = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var reported = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in BasicListing.Read(source))
        {
            foreach (Match match in Name().Matches(line.Code))
            {
                var name = match.Groups["name"].Value;

                // « FORI », « TOTAL » : un mot-clé collé ou contenu dans le nom, que la machine lirait autrement.
                if (Keyword().IsMatch(name))
                {
                    continue;
                }

                var key = (name.Length > 2 ? name[..2] : name) + match.Groups["type"].Value + (match.Groups["array"].Success ? "(" : string.Empty);
                if (!first.TryGetValue(key, out var other))
                {
                    first.Add(key, name);
                }
                else if (!other.Equals(name, StringComparison.OrdinalIgnoreCase) && reported.Add(key + "|" + name))
                {
                    yield return new Finding(Descriptor.Id, Descriptor.Category, Descriptor.Severity, line.Index + 1, match.Index + 1, $"{other} / {name} : {SnippetFormatter.Format(source.Lines[line.Index], null)}");
                }
            }
        }
    }

    [GeneratedRegex(@"(?<![A-Z0-9&.$])(?<name>[A-Z][A-Z0-9]*)(?<type>[$%!#]?)\s*(?<array>\()?", RegexOptions.IgnoreCase)]
    private static partial Regex Name();

    [GeneratedRegex(@"END|FOR|NEXT|DATA|INPUT|DIM|READ|LET|GO|RUN|IF|RESTORE|RETURN|REM|STOP|PRINT|CL[SR]|CLEAR|LIST|NEW|ON|WAIT|DEF|POKE|CONT|LOAD|SAVE|OUT|WIDTH|ELSE|TRO|SWAP|ERASE|ERR|RESUME|LINE|OPEN|FIELD|GET|PUT|CLOSE|MERGE|FILES|SET|CIRCLE|COLOR|DRAW|PAINT|BEEP|PLAY|PSET|SOUND|SCREEN|VPOKE|SPRITE|VDP|BASE|CALL|TIME|KEY|MAX|MOTOR|NAME|KILL|COPY|CMD|LOCATE|TO|THEN|TAB|STEP|USR|FN|SPC|NOT|USING|INSTR|STRING|VARPTR|CSRLIN|ATTR|OFF|INKEY|POINT|AND|OR|XOR|MOD|EQV|IMP|LEFT|RIGHT|MID|SGN|INT|ABS|SQR|RND|SIN|LOG|EXP|COS|TAN|ATN|FRE|INP|POS|LEN|STR|VAL|ASC|CHR|PEEK|SPACE|OCT|HEX|BIN|FIX|STICK|PDL|PAD|EOF|LOC|LOF|SYS|VERIFY|INTERVAL|TRON|DSK", RegexOptions.IgnoreCase)]
    private static partial Regex Keyword();
}
