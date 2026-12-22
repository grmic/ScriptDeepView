using System.Text.RegularExpressions;
using ScriptDeepView.Core.Model;

namespace ScriptDeepView.Core.Detection;

/// <summary>
/// Estime la version minimale d'un langage requise par un script : déclarations explicites
/// (<c>#Requires -Version</c>, <c>use v5.36</c>, shebang <c>python3.11</c>) puis fonctionnalités de syntaxe.
/// </summary>
public sealed partial class VersionDetector
{
    /// <summary>Fonctionnalité de syntaxe indiquant une version minimale. <paramref name="Rank"/> ordonne les versions.</summary>
    private sealed record Feature(Regex Pattern, string Version, int Rank, string Evidence);

    private static readonly Dictionary<ScriptLanguage, Feature[]> Features = new()
    {
        [ScriptLanguage.PowerShell] =
        [
            new(PsClass(), "5.0+", 50, "class"),
            new(PsUsingNamespace(), "5.0+", 50, "using namespace"),
            new(PsParallel(), "7.0+", 70, "ForEach-Object -Parallel"),
            new(PsTernary(), "7.0+", 70, "?:/??/?."),
            new(PsPipelineChain(), "7.0+", 70, "&& / ||"),
            new(PsCleanBlock(), "7.3+", 73, "clean { }"),
        ],
        [ScriptLanguage.Python] =
        [
            new(Py2Print(), "2.x", 20, "print \"...\""),
            new(PyFString(), "3.6+", 36, "f-string"),
            new(PyWalrus(), "3.8+", 38, ":="),
            new(PyMatch(), "3.10+", 310, "match/case"),
            new(PyExceptStar(), "3.11+", 311, "except*"),
            new(PyTypeParams(), "3.12+", 312, "def f[T]() / type X ="),
        ],
        [ScriptLanguage.Bash] =
        [
            new(BashAssoc(), "4.0+", 40, "declare -A"),
            new(BashMapfile(), "4.0+", 40, "mapfile/readarray"),
            new(BashCaseMod(), "4.0+", 40, "${var,,} / ${var^^}"),
            new(BashNameref(), "4.3+", 43, "declare -n"),
            new(BashTransform(), "4.4+", 44, "${var@Q}"),
            new(BashEpoch(), "5.0+", 50, "$EPOCHSECONDS"),
        ],
        [ScriptLanguage.Zsh] = [],
        [ScriptLanguage.JavaScript] =
        [
            new(JsEs2015(), "ES2015+", 2015, "let/const/=>/class"),
            new(JsEs2017(), "ES2017+", 2017, "async/await"),
            new(JsEs2018(), "ES2018+", 2018, "...spread d'objet / for await"),
            new(JsEs2020(), "ES2020+", 2020, "?. / ??"),
            new(JsEs2021(), "ES2021+", 2021, "??= / ||= / &&="),
            new(JsEs2022(), "ES2022+", 2022, "#privé / static { } / .at()"),
        ],
        [ScriptLanguage.Php] =
        [
            new(PhpShortArray(), "5.4+", 54, "[ ] tableau court"),
            new(PhpTypedReturn(), "7.0+", 70, "type de retour"),
            new(PhpArrow(), "7.4+", 74, "fn() =>"),
            new(PhpMatch(), "8.0+", 80, "match()"),
            new(PhpEnum(), "8.1+", 81, "enum"),
            new(PhpReadonlyClass(), "8.2+", 82, "readonly class"),
        ],
        [ScriptLanguage.Lua] =
        [
            new(LuaGoto(), "5.2+", 52, "goto"),
            new(LuaIntDiv(), "5.3+", 53, "// ou opérateurs binaires"),
            new(LuaAttrib(), "5.4+", 54, "<const>/<close>"),
        ],
        [ScriptLanguage.AutoIt] =
        [
            new(AutoItNull(), "3.3.10+", 3310, "Null"),
            new(AutoItMaps(), "3.3.16+", 3316, "Map ($m[])"),
        ],
        [ScriptLanguage.AutoHotkey] =
        [
            new(AhkV1(), "1.1", 11, "commande, paramètres (syntaxe v1)"),
            new(AhkV2(), "2.0+", 20, "fonctions et expressions (syntaxe v2)"),
        ],
        [ScriptLanguage.Ruby] =
        [
            new(RubySafeNav(), "2.3+", 23, "&."),
            new(RubyPatternMatch(), "2.7+", 27, "case/in"),
            new(RubyEndless(), "3.0+", 30, "def m() = expr"),
        ],
    };

    /// <summary>Estime la version, ou renvoie <c>null</c> si rien ne permet de conclure.</summary>
    public LanguageVersion? Detect(ScriptLanguage language, string content)
    {
        var declared = DetectDeclared(language, content);
        if (declared is not null)
        {
            return declared;
        }

        if (!Features.TryGetValue(language, out var features) || features.Length == 0)
        {
            return language switch
            {
                ScriptLanguage.Batch => new LanguageVersion("cmd.exe", "batch"),
                ScriptLanguage.VBScript => new LanguageVersion("5.x", "WSH"),
                ScriptLanguage.Fish => new LanguageVersion("3.x", "fish"),
                _ => null,
            };
        }

        Feature? best = null;
        foreach (var feature in features)
        {
            if ((best is null || feature.Rank > best.Rank) && feature.Pattern.IsMatch(content))
            {
                best = feature;
            }
        }

        if (best is not null)
        {
            return new LanguageVersion(best.Version, best.Evidence);
        }

        return language switch
        {
            ScriptLanguage.JavaScript => new LanguageVersion("ES5", "aucune syntaxe ES2015+"),
            ScriptLanguage.PowerShell => new LanguageVersion("2.0+", "aucune syntaxe récente"),
            ScriptLanguage.AutoIt => new LanguageVersion("3.x", "AutoIt v3"),
            _ => null,
        };
    }

    private static LanguageVersion? DetectDeclared(ScriptLanguage language, string content)
    {
        var interpreter = Shebang.GetInterpreter(content);
        if (interpreter is not null)
        {
            var (name, version) = Shebang.SplitVersion(interpreter);
            if (language == ScriptLanguage.Python && name is "python2" or "python3" && version is not null)
            {
                return new LanguageVersion(version.Contains('.', StringComparison.Ordinal) ? version : version + ".x", "shebang");
            }
        }

        switch (language)
        {
            case ScriptLanguage.PowerShell:
                var ps = PsRequires().Match(content);
                if (ps.Success)
                {
                    return new LanguageVersion(ps.Groups[1].Value + "+", "#Requires -Version");
                }

                if (PsRequiresCore().IsMatch(content))
                {
                    return new LanguageVersion("6.0+ (Core)", "#Requires -PSEdition Core");
                }

                break;
            case ScriptLanguage.AutoHotkey:
                var ahk = AhkRequires().Match(content);
                if (ahk.Success)
                {
                    return new LanguageVersion(ahk.Groups[1].Value + "+", "#Requires AutoHotkey");
                }

                break;
            case ScriptLanguage.Tcl:
                var tcl = TclRequire().Match(content);
                if (tcl.Success)
                {
                    return new LanguageVersion(tcl.Groups[1].Value + "+", "package require Tcl");
                }

                break;
            case ScriptLanguage.Perl:
                var pl = PerlUse().Match(content);
                if (pl.Success)
                {
                    return new LanguageVersion(NormalizePerl(pl.Groups[1].Value) + "+", "use VERSION");
                }

                break;
            case ScriptLanguage.Php:
                if (PhpStrictTypes().IsMatch(content) && !PhpTypedReturn().IsMatch(content))
                {
                    return new LanguageVersion("7.0+", "declare(strict_types=1)");
                }

                break;
        }

        return null;
    }

    /// <summary>Convertit 5.010 en 5.10 ; laisse v5.36 en 5.36.</summary>
    private static string NormalizePerl(string raw)
    {
        raw = raw.TrimStart('v');
        var parts = raw.Split('.');
        if (parts.Length == 2 && parts[1].Length == 3 && int.TryParse(parts[1], out var minor))
        {
            return $"{parts[0]}.{minor}";
        }

        return raw;
    }

    [GeneratedRegex(@"^\s*#Requires\s+-Version\s+(\d+(\.\d+)?)", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex PsRequires();

    [GeneratedRegex(@"^\s*#Requires\s+-PSEdition\s+Core", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex PsRequiresCore();

    [GeneratedRegex(@"^\s*class\s+\w+(\s*:\s*\w+)?\s*\{", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex PsClass();

    [GeneratedRegex(@"^\s*using\s+namespace\s", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex PsUsingNamespace();

    [GeneratedRegex(@"\b(ForEach-Object|%)\s+-Parallel\b", RegexOptions.IgnoreCase)]
    private static partial Regex PsParallel();

    [GeneratedRegex(@"(\$\w+\s*\?\?=?\s|\$\{?\w+\}?\?\.\w|\)\s*\?\s*[^:\s].*\s:\s)")]
    private static partial Regex PsTernary();

    [GeneratedRegex(@"^\s*[A-Za-z][\w-]*[^\n#]*\s(&&|\|\|)\s+[A-Za-z]", RegexOptions.Multiline)]
    private static partial Regex PsPipelineChain();

    [GeneratedRegex(@"^\s*clean\s*\{", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex PsCleanBlock();

    [GeneratedRegex(@"^\s*print\s+[""'\w]", RegexOptions.Multiline)]
    private static partial Regex Py2Print();

    [GeneratedRegex(@"\b[fF][rR]?(""|')[^""'\n]*\{[^}\n]+\}")]
    private static partial Regex PyFString();

    [GeneratedRegex(@"\(\s*\w+\s*:=")]
    private static partial Regex PyWalrus();

    [GeneratedRegex(@"^\s*match\s+[^\n=]+:\s*\n\s+case\s", RegexOptions.Multiline)]
    private static partial Regex PyMatch();

    [GeneratedRegex(@"^\s*except\*\s", RegexOptions.Multiline)]
    private static partial Regex PyExceptStar();

    [GeneratedRegex(@"(^\s*def\s+\w+\[\w+(,\s*\w+)*\]\s*\(|^\s*type\s+\w+\s*=)", RegexOptions.Multiline)]
    private static partial Regex PyTypeParams();

    [GeneratedRegex(@"^\s*(declare|local|typeset)\s+-[a-zA-Z]*A", RegexOptions.Multiline)]
    private static partial Regex BashAssoc();

    [GeneratedRegex(@"^\s*(mapfile|readarray)\b", RegexOptions.Multiline)]
    private static partial Regex BashMapfile();

    [GeneratedRegex(@"\$\{\w+(,,|\^\^|,|\^)\}")]
    private static partial Regex BashCaseMod();

    [GeneratedRegex(@"^\s*(declare|local)\s+-[a-zA-Z]*n\s", RegexOptions.Multiline)]
    private static partial Regex BashNameref();

    [GeneratedRegex(@"\$\{\w+@[QEPAaUuLK]\}")]
    private static partial Regex BashTransform();

    [GeneratedRegex(@"\$\{?(EPOCHSECONDS|EPOCHREALTIME)\b")]
    private static partial Regex BashEpoch();

    [GeneratedRegex(@"(^|[;{}\s])(let|const)\s+[\w\[{]|=>|^\s*class\s+\w+", RegexOptions.Multiline)]
    private static partial Regex JsEs2015();

    [GeneratedRegex(@"\basync\s+(function\b|\(|\w+\s*=>)|\bawait\s")]
    private static partial Regex JsEs2017();

    [GeneratedRegex(@"\{\s*\.\.\.\w+|\bfor\s+await\s*\(")]
    private static partial Regex JsEs2018();

    [GeneratedRegex(@"\w\?\.[\w\[(]|\s\?\?\s")]
    private static partial Regex JsEs2020();

    [GeneratedRegex(@"(\?\?|\|\||&&)=")]
    private static partial Regex JsEs2021();

    [GeneratedRegex(@"(^\s*#\w+\s*[=;(]|this\.#\w|^\s*static\s*\{|\.at\(-?\d+\))", RegexOptions.Multiline)]
    private static partial Regex JsEs2022();

    [GeneratedRegex(@"=\s*\[\s*['""\d\]]")]
    private static partial Regex PhpShortArray();

    [GeneratedRegex(@"function\s+\w*\s*\([^)]*\)\s*:\s*\??\w+")]
    private static partial Regex PhpTypedReturn();

    [GeneratedRegex(@"\bfn\s*\([^)]*\)\s*=>")]
    private static partial Regex PhpArrow();

    [GeneratedRegex(@"\bmatch\s*\([^)]*\)\s*\{")]
    private static partial Regex PhpMatch();

    [GeneratedRegex(@"(^|[;{}\s])enum\s+\w+(\s*:\s*\w+)?\s*\{", RegexOptions.Multiline)]
    private static partial Regex PhpEnum();

    [GeneratedRegex(@"\breadonly\s+(final\s+)?class\b")]
    private static partial Regex PhpReadonlyClass();

    [GeneratedRegex(@"declare\s*\(\s*strict_types\s*=\s*1\s*\)")]
    private static partial Regex PhpStrictTypes();

    [GeneratedRegex(@"(^|\s)goto\s+\w+|::\w+::")]
    private static partial Regex LuaGoto();

    [GeneratedRegex(@"\w\s*//\s*\w|\w\s*(<<|>>)\s*\w")]
    private static partial Regex LuaIntDiv();

    [GeneratedRegex(@"\blocal\s+\w+\s*<(const|close)>")]
    private static partial Regex LuaAttrib();

    [GeneratedRegex(@"\w&\.\w")]
    private static partial Regex RubySafeNav();

    [GeneratedRegex(@"^\s*case\s+.+\n\s*in\s", RegexOptions.Multiline)]
    private static partial Regex RubyPatternMatch();

    [GeneratedRegex(@"^\s*def\s+\w+(\([^)]*\))?\s*=\s*\S", RegexOptions.Multiline)]
    private static partial Regex RubyEndless();

    [GeneratedRegex(@"(?<![\w$@])Null\b(?!\s*\()", RegexOptions.IgnoreCase)]
    private static partial Regex AutoItNull();

    [GeneratedRegex(@"^\s*(Local|Global|Dim)\s+\$\w+\[\]\s*(;|$)", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex AutoItMaps();

    [GeneratedRegex(@"^\s*(MsgBox|Run|Send|Sleep|FileAppend|IfWinExist|SetTimer),\s", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex AhkV1();

    [GeneratedRegex(@"^\s*(MsgBox|Run|Send|FileAppend|SetTimer)\(|=>\s|\bclass\s+\w+\s+extends\b", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex AhkV2();

    [GeneratedRegex(@"^\s*#Requires\s+AutoHotkey\s+v?(\d+(\.\d+)*)", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex AhkRequires();

    [GeneratedRegex(@"^\s*package\s+require\s+Tcl\s+(\d+(\.\d+)?)", RegexOptions.Multiline)]
    private static partial Regex TclRequire();

    [GeneratedRegex(@"^\s*use\s+(v?5(\.\d+){1,2})\s*;", RegexOptions.Multiline)]
    private static partial Regex PerlUse();
}
