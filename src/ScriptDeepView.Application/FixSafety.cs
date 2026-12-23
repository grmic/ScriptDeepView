using System.Text.RegularExpressions;
using ScriptDeepView.AI.Analysis;
using ScriptDeepView.Core.Model;

namespace ScriptDeepView.Application;

/// <summary>
/// Défauts fréquents des corrections du modèle que les règles statiques ne voient pas : module non importé, fichier téléchargé puis
/// exécuté sans vérification. Repérage par motifs, sans rien exécuter : il peut manquer un cas, il ne prouve jamais qu'un code est sûr.
/// </summary>
internal static class FixSafety
{
    // Pas de retour en arrière : durée linéaire, même sur un code hostile.
    private const RegexOptions Options = RegexOptions.NonBacktracking | RegexOptions.CultureInvariant;

    /// <summary>Règles « télécharger puis exécuter » dont la correction doit comporter une vérification.</summary>
    private static readonly HashSet<string> DownloadRules = new(StringComparer.Ordinal) { "SDV-SH-001", "SDV-PS-002" };

    /// <summary>Modules Python courants dans une correction. Tous dans la bibliothèque standard.</summary>
    private static readonly string[] PythonModules =
    [
        "ast", "contextlib", "hashlib", "hmac", "html", "json", "logging", "os", "pathlib", "re", "secrets", "shlex", "shutil", "sqlite3",
        "ssl", "subprocess", "sys", "tempfile", "time", "urllib",
    ];

    private static readonly Regex ShellDownload = new(@"\b(curl|wget)\b", Options);

    private static readonly Regex ShellRun = new(
        @"(^|[\s;&|(])(/\S*/)?((ba|z|da|k|t?c|fi)?sh|source)\s|(^|[;&|])\s*\.\s|\bchmod\s+\S*(x|[1357])|(^|[;&|]|\bsudo\s|\bexec\s)\s*[""']?(\.{0,2}/|\$\{?\w+\}?[""']?(\s|$))",
        Options);

    private static readonly Regex ShellCheck = new(@"\b(sha\d*sum|shasum|b2sum|gpg2?|gpgv|cosign|minisign|openssl)\b", Options);

    /// <summary>Nom de variable écrit sans « $ » à la place de l'empreinte : "EMPREINTE  $fichier". Le contrôle échouerait toujours.</summary>
    private static readonly Regex ShellLiteralDigest = new(@"[""'][A-Za-z_]\w*\s+\*?\$\{?\w", Options);

    // Une vérification qui échoue doit empêcher la suite.
    private static readonly Regex ShellStops = new(@"\|\||&&|\bif\b", Options);

    private static readonly Regex ShellErrexit = new(@"^\s*set\s+(-\w+\s+)*(-\w*e|-o\s+errexit)", Options | RegexOptions.Multiline);

    private static readonly Regex PowerShellDownload = new(
        @"\b(Invoke-WebRequest|iwr|Invoke-RestMethod|irm|curl|wget|DownloadFile|DownloadString|DownloadData|Start-BitsTransfer)\b",
        Options | RegexOptions.IgnoreCase);

    private static readonly Regex PowerShellRun = new(
        @"(^|[;&|{])\s*[&.]\s*[""'$.\\(]|(^|[;|{])\s*\.\\|\b(Start-Process|Invoke-Expression|iex|powershell|pwsh|Invoke-Command|msiexec)\b",
        Options | RegexOptions.IgnoreCase);

    private static readonly Regex PowerShellCheck = new(@"\b(Get-FileHash|Get-AuthenticodeSignature)\b", Options | RegexOptions.IgnoreCase);

    private static readonly Regex PowerShellStops = new(@"\bif\b", Options | RegexOptions.IgnoreCase);

    private static readonly Regex Digest = new(@"\b[0-9a-fA-F]{64}\b", Options);

    /// <summary>Vérification d'empreinte sûre, à donner en exemple au modèle ; <c>null</c> si la règle n'en a pas besoin.</summary>
    /// <remarks>Une empreinte laissée vide bloque aussi l'exécution.</remarks>
    public static string? Example(string ruleId) => ruleId == "SDV-SH-001"
        ? """
          EXPECTED_SHA256=""
          tmp_file=$(mktemp)
          curl -fsSL "URL" -o "$tmp_file" || exit 1
          if [ "$(sha256sum "$tmp_file" | cut -d' ' -f1)" != "$EXPECTED_SHA256" ]; then
            echo "SHA-256 incorrect: $tmp_file" >&2
            rm -f "$tmp_file"
            exit 1
          fi
          bash "$tmp_file"
          rm -f "$tmp_file"
          """.ReplaceLineEndings("\n")
        : null;

    /// <summary>Le code téléchargé est exécuté sans vérification bloquante, ou avec une empreinte que le modèle a inventée.</summary>
    /// <param name="content">Script d'origine.</param>
    /// <param name="code">Passage corrigé.</param>
    public static bool RunsUnverifiedDownload(string content, string code, ScriptLanguage language, string ruleId)
    {
        if (!DownloadRules.Contains(ruleId))
        {
            return false;
        }

        var powerShell = language == ScriptLanguage.PowerShell;
        var (download, run, check) = powerShell ? (PowerShellDownload, PowerShellRun, PowerShellCheck) : (ShellDownload, ShellRun, ShellCheck);
        var lines = FixPromptBuilder.SplitLines(code).Where(l => !l.TrimStart().StartsWith('#')).ToArray();
        var from = Array.FindIndex(lines, l => download.IsMatch(l));
        if (from < 0)
        {
            return false;
        }

        // La ligne du téléchargement peut aussi exécuter (curl … && bash …) ; une ligne de vérification peut le faire ensuite (sha256sum -c && bash …).
        var first = Array.FindIndex(lines, from, l => run.IsMatch(l));
        if (first < 0)
        {
            return false;
        }

        if (Digest.Matches(code).Any(m => !content.Contains(m.Value, StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        var until = lines[from..(first + 1)];
        return powerShell
            ? !(until.Any(l => check.IsMatch(l)) && until.Any(l => PowerShellStops.IsMatch(l)))
            : !until.Any(l => check.IsMatch(l) && !ShellLiteralDigest.IsMatch(l) && (ShellStops.IsMatch(l) || ShellErrexit.IsMatch(content) || ShellErrexit.IsMatch(code)));
    }

    /// <summary>Modules que le code corrigé utilise sans que le script les importe, alors que l'original ne les utilisait pas.</summary>
    public static IReadOnlyList<string> MissingImports(string before, string after, ScriptLanguage language)
    {
        if (language != ScriptLanguage.Python)
        {
            return [];
        }

        return [.. PythonModules.Where(m => Uses(after, m) && !Uses(before, m) && !Defines(after, m))];

        static bool Uses(string text, string module) => Regex.IsMatch(text, $@"^([^#]*[^\w.#])?{module}\.\w", Options | RegexOptions.Multiline);

        // import a, module | import module.x | from paquet import module | … as module | module = …
        static bool Defines(string text, string module) => Regex.IsMatch(
            text,
            $@"^\s*import\s+([^#\n]*,\s*)?{module}(\.\w+)*\s*(,|;|#|$)|^\s*from\s[^#\n]*\simport\s[^#\n]*\b{module}\b|\sas\s+{module}\b|^\s*{module}\s*=",
            Options | RegexOptions.Multiline);
    }
}
