using System.Text.RegularExpressions;
using ScriptDeepView.Core.Model;

namespace ScriptDeepView.Core.Vintage;

/// <summary>
/// Numéros d'un listing BASIC (10, 20, 30…). Ils servent d'adresses au programme (GOTO 120) : ce sont eux que l'on montre au modèle,
/// alors que l'application compte les lignes du fichier.
/// </summary>
public sealed partial class BasicLineNumbers
{
    private readonly int?[] _numbers;
    private readonly Dictionary<int, int> _lines = [];

    private BasicLineNumbers(int?[] numbers)
    {
        _numbers = numbers;
        for (var i = 0; i < numbers.Length; i++)
        {
            if (numbers[i] is { } number)
            {
                _lines.TryAdd(number, i + 1);
            }
        }
    }

    /// <summary><c>null</c> si le programme n'est pas du BASIC entièrement numéroté (QBasic, AmigaBASIC).</summary>
    public static BasicLineNumbers? Read(ScriptLanguage language, IReadOnlyList<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        if (language != ScriptLanguage.Basic)
        {
            return null;
        }

        var numbers = new int?[lines.Count];
        for (var i = 0; i < lines.Count; i++)
        {
            if (string.IsNullOrWhiteSpace(lines[i]))
            {
                continue;
            }

            var match = Number().Match(lines[i]);
            if (!match.Success)
            {
                return null;
            }

            numbers[i] = int.Parse(match.Groups[1].ValueSpan, System.Globalization.CultureInfo.InvariantCulture);
        }

        var result = new BasicLineNumbers(numbers);
        return result._lines.Count == 0 ? null : result;
    }

    /// <summary>Numéro BASIC d'une ligne du fichier (base 1) ; <c>null</c> si elle est vide ou n'existe pas.</summary>
    public int? NumberAt(int line) => line >= 1 && line <= _numbers.Length ? _numbers[line - 1] : null;

    /// <summary>Ligne du fichier (base 1) qui porte ce numéro ; 0 si aucune.</summary>
    public int LineOf(int number) => _lines.GetValueOrDefault(number);

    [GeneratedRegex(@"^\s*([0-9]{1,5})(?![0-9])")]
    private static partial Regex Number();
}
