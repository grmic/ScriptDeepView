using System.Text.RegularExpressions;
using ScriptDeepView.Core.Model;
using ScriptDeepView.Core.Vintage;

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
        [ScriptLanguage.CSharp] =
        [
            new(CsAsync(), "5.0+", 50, "async/await"),
            new(CsInterpolation(), "6.0+", 60, "$\"…\" / ?. / nameof"),
            new(CsPattern(), "7.0+", 70, "out var / is Type x"),
            new(CsUsingVar(), "8.0+", 80, "using var / ??= / #nullable / switch { }"),
            new(CsRecord(), "9.0+", 90, "record / init / is not null / new()"),
            new(CsFileScopedNamespace(), "10.0+", 100, "namespace X; / global using"),
            new(CsRawString(), "11.0+", 110, "\"\"\" / required"),
            new(CsPrimaryConstructor(), "12.0+", 120, "class X(…) / = […]"),
            new(CsParamsSpan(), "13.0+", 130, "params ReadOnlySpan / \\e"),
            new(CsExtensionBlock(), "14.0+", 140, "extension(…) / #:package"),
            new(CsUnion(), "15.0+", 150, "union X(…)"),
        ],
        [ScriptLanguage.C] =
        [
            new(C99(), "C99+", 1999, "for (int …) / stdint.h / stdbool.h / inline"),
            new(C11(), "C11+", 2011, "_Generic / _Static_assert / _Atomic"),
            new(C23(), "C23+", 2023, "nullptr / constexpr / [[…]] / #embed"),
        ],
        [ScriptLanguage.Cpp] =
        [
            new(Cpp11(), "C++11+", 2011, "auto / nullptr / lambda / override"),
            new(Cpp14(), "C++14+", 2014, "make_unique / decltype(auto) / [](auto …)"),
            new(Cpp17(), "C++17+", 2017, "if constexpr / auto [a, b] / std::optional"),
            new(Cpp20(), "C++20+", 2020, "concept / requires / co_await / <=>"),
            new(Cpp23(), "C++23+", 2023, "std::expected / std::print / if consteval"),
            new(Cpp26(), "C++26+", 2026, "contract_assert / std::meta"),
        ],
        [ScriptLanguage.Rust] =
        [
            new(RustDyn(), "1.27+", 1027, "dyn Trait"),
            new(RustAsync(), "1.39+", 1039, "async/.await"),
            new(RustConstGenerics(), "1.51+", 1051, "<const N: usize>"),
            new(RustInlineArgs(), "1.58+", 1058, "format!(\"{x}\")"),
            new(RustLetElse(), "1.65+", 1065, "let … else"),
            new(RustOnceLock(), "1.70+", 1070, "OnceLock / OnceCell"),
            new(RustLazyLock(), "1.80+", 1080, "LazyLock / LazyCell"),
            new(RustAsyncClosure(), "1.85+", 1085, "async |…|"),
            new(RustLetChain(), "1.88+", 1088, "if … && let"),
        ],
        [ScriptLanguage.Pascal] =
        [
            new(PascalStandard(), "Pascal standard", 10, "program x(input, output)"),
            new(TurboPascal3(), "Turbo Pascal 3", 30, "Graph.P / BDos / {$C-}"),
            new(TurboPascal4(), "Turbo Pascal 4+", 40, "uses Crt, Dos, Graph / unit"),
            new(TurboPascal55(), "Turbo Pascal 5.5+", 55, "object"),
            new(TurboPascal6(), "Turbo Pascal 6+", 60, "asm … end / Turbo Vision"),
            new(TurboPascal7(), "Turbo Pascal 7", 70, "PChar / {$X+} / inherited"),
            new(DelphiPascal(), "Delphi / Object Pascal", 100, "SysUtils / class / try"),
            new(FreePascal(), "Free Pascal", 110, "{$mode} / FPC"),
        ],
        [ScriptLanguage.Logo] =
        [
            new(LogoFrench(), "Logo (français)", 10, "POUR … FIN"),
            new(LogoUcb(), "UCBLogo", 20, "localmake / ifelse / .macro"),
            new(LogoMsw(), "MSWLogo / FMSLogo", 30, "windowcreate / buttoncreate"),
        ],
    };

    /// <summary>Estime la version, ou renvoie <c>null</c> si rien ne permet de conclure.</summary>
    /// <param name="language">Langage.</param>
    /// <param name="content">Texte du script.</param>
    /// <param name="dialect">Dialecte établi par le format du fichier (BASIC binaire).</param>
    public LanguageVersion? Detect(ScriptLanguage language, string content, BasicDialect dialect = BasicDialect.Unknown)
    {
        switch (language)
        {
            // Pour ces langages, la « version » est le dialecte ou la famille de processeur.
            case ScriptLanguage.Basic:
                return BasicDialects.ToVersion(content, dialect);
            case ScriptLanguage.AsmX86 or ScriptLanguage.AsmZ80 or ScriptLanguage.Asm68000:
                return AssemblyDialects.ToVersion(language, content);
        }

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
            ScriptLanguage.Cpp => new LanguageVersion("C++98+", "aucune syntaxe C++11+"),
            ScriptLanguage.C => new LanguageVersion("C89+", "aucune syntaxe C99+"),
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
            case ScriptLanguage.Rust:
                // Script cargo : l'en-tête entre « --- » contient le manifeste.
                var edition = RustEdition().Match(content);
                if (edition.Success)
                {
                    return new LanguageVersion($"édition {edition.Groups["year"].Value}", "edition = \"…\"");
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

    [GeneratedRegex(@"\basync\s+(static\s+)?(Task|ValueTask|void|IAsyncEnumerable)\b|\bawait\s+\w")]
    private static partial Regex CsAsync();

    [GeneratedRegex(@"\$@?""|@\$""|\w\?\.\w|\bnameof\s*\(")]
    private static partial Regex CsInterpolation();

    [GeneratedRegex(@"\bout\s+var\s|\bis\s+[A-Z]\w*(<[^>\n]*>)?\s+[a-z]\w*\b(?<!\s(and|or))")]
    private static partial Regex CsPattern();

    [GeneratedRegex(@"^\s*(await\s+)?using\s+(var|[A-Z]\w*)\s+\w+\s*=|\?\?=|^\s*#nullable\b|\bswitch\s*\r?\n?\s*\{\s*[^{}\n]*=>", RegexOptions.Multiline)]
    private static partial Regex CsUsingVar();

    [GeneratedRegex(@"\brecord\s+[A-Z]\w*|\bget;\s*init;|\bis\s+not\s|=\s*new\s*\([^)\n]*\)\s*;")]
    private static partial Regex CsRecord();

    [GeneratedRegex(@"^\s*(namespace\s+[\w.]+\s*;|global\s+using\s|(public\s+|internal\s+|readonly\s+)*record\s+struct\b)", RegexOptions.Multiline)]
    private static partial Regex CsFileScopedNamespace();

    [GeneratedRegex(@"(?<!@\$?"")(?<!"")""""""(?!"")\s*\r?\n|\b(public|internal)\s+required\s+\w")]
    private static partial Regex CsRawString();

    [GeneratedRegex(@"^\s*((public|internal|private|protected|static|sealed|abstract|partial|file)\s+)*(class|struct)\s+\w+(<[^>\n]*>)?\s*\(|[\w>\]?]\s+\w+\s*=\s*\[(\]|\.\.|""|\d)", RegexOptions.Multiline)]
    private static partial Regex CsPrimaryConstructor();

    [GeneratedRegex(@"\bparams\s+(ReadOnlySpan|Span|IEnumerable|List|IReadOnlyList)<|""[^""\\\n]*\\e\[")]
    private static partial Regex CsParamsSpan();

    [GeneratedRegex(@"^\s*extension\s*(<[^>\n]*>)?\s*\(|^#:(package|sdk|property|project)\s", RegexOptions.Multiline)]
    private static partial Regex CsExtensionBlock();

    [GeneratedRegex(@"^\s*((public|internal|private|partial|file)\s+)*union\s+[A-Z]\w*(<[^>\n]*>)?\s*\(", RegexOptions.Multiline)]
    private static partial Regex CsUnion();

    [GeneratedRegex(@"\bfor\s*\(\s*(unsigned\s+)?(int|size_t|long|char|u?int\d+_t)\s+\w+\s*=|#\s*include\s*<(stdint|stdbool|inttypes|complex|tgmath)\.h>|^\s*(static\s+)?inline\s|\brestrict\b|\{\s*\.\w+\s*=", RegexOptions.Multiline)]
    private static partial Regex C99();

    [GeneratedRegex(@"\b(_Generic|_Static_assert|_Atomic|_Noreturn|_Alignas|_Alignof|_Thread_local)\b|#\s*include\s*<(stdatomic|threads|stdalign|stdnoreturn|uchar)\.h>")]
    private static partial Regex C11();

    [GeneratedRegex(@"\bnullptr\b|^\s*(static\s+)?constexpr\s|\[\[(nodiscard|maybe_unused|deprecated|fallthrough|noreturn|unsequenced|reproducible)\b|^\s*#\s*(embed|elifdef|elifndef)\b|#\s*include\s*<stdbit\.h>", RegexOptions.Multiline)]
    private static partial Regex C23();

    [GeneratedRegex(@"\bauto\s*[&*]*\s+?\w+\s*[=:{]|\bnullptr\b|\[[&=\w,\s]*\]\s*(\([^)\n]*\)\s*)?(mutable\s*)?(->\s*[\w:]+\s*)?\{|\)\s*(const\s*)?(noexcept\s*)?override\b|\bconstexpr\b|=\s*(default|delete)\s*;|\benum\s+class\b|\bstatic_assert\s*\(|\bstd::(unique_ptr|shared_ptr|move|thread|mutex|array|unordered_map|function)\b")]
    private static partial Regex Cpp11();

    [GeneratedRegex(@"\bmake_unique\b|\bdecltype\s*\(\s*auto\s*\)|\[[&=\w,\s]*\]\s*\([^)\n]*\bauto\b|\[\[deprecated\b|\b\d+'\d{3}\b")]
    private static partial Regex Cpp14();

    [GeneratedRegex(@"\bif\s+constexpr\b|\bauto\s*[&]{0,2}\s*\[\s*\w+\s*(,\s*\w+\s*)*\]|\bstd::(optional|variant|any|string_view|filesystem|byte|scoped_lock|nullopt)\b|\[\[(nodiscard|maybe_unused|fallthrough)\b|\bnamespace\s+\w+::\w|\binline\s+constexpr\b")]
    private static partial Regex Cpp17();

    [GeneratedRegex(@"^\s*concept\s+\w+\s*=|\brequires\s*[({]|\brequires\s+[\w:]+<|\bco_(await|yield|return)\b|<=>|\bstd::(span|format|jthread|ranges|source_location|bit_cast|numbers|views)\b|\b(consteval|constinit)\b|^\s*(export\s+)?(import|module)\s+[\w.:]+\s*;|\[\[(un)?likely\]\]", RegexOptions.Multiline)]
    private static partial Regex Cpp20();

    [GeneratedRegex(@"\bstd::(expected|unexpected|print|println|mdspan|generator|flat_map|to_underlying|unreachable|stacktrace)\b|\bif\s+!?\s*consteval\b|\(\s*this\s+(const\s+)?(auto|\w+)\s*&|^\s*import\s+std(\.compat)?\s*;", RegexOptions.Multiline)]
    private static partial Regex Cpp23();

    [GeneratedRegex(@"\bcontract_assert\s*\(|\bstd::(meta::|inplace_vector|simd\b)")]
    private static partial Regex Cpp26();

    [GeneratedRegex(@"[<&(]\s*(mut\s+)?dyn\s+\w")]
    private static partial Regex RustDyn();

    [GeneratedRegex(@"\basync\s+(fn|move|\{)|\.await\b")]
    private static partial Regex RustAsync();

    [GeneratedRegex(@"<[^>\n]*\bconst\s+[A-Z]\w*\s*:\s*\w+")]
    private static partial Regex RustConstGenerics();

    [GeneratedRegex(@"\b(e?print(ln)?|format|write(ln)?|panic|bail|anyhow)!\s*\([^""\n]*""[^""\n]*(?<!\{)\{[a-z_]\w*(:[^}\n]*)?\}")]
    private static partial Regex RustInlineArgs();

    [GeneratedRegex(@"^\s*let\s+[^;={}\n]+=[^;{}\n]+\belse\s*\{", RegexOptions.Multiline)]
    private static partial Regex RustLetElse();

    [GeneratedRegex(@"\bstd::(sync::OnceLock|cell::OnceCell)\b|\bOnceLock<")]
    private static partial Regex RustOnceLock();

    [GeneratedRegex(@"\bLazyLock\b|\bLazyCell\b")]
    private static partial Regex RustLazyLock();

    [GeneratedRegex(@"\basync\s+(move\s+)?\|")]
    private static partial Regex RustAsyncClosure();

    [GeneratedRegex(@"\b(if|while)\s[^{};\n]*&&\s*let\s")]
    private static partial Regex RustLetChain();

    [GeneratedRegex(@"\A(#![^\[\n][^\n]*\n)?\s*---\w*[ \t]*\r?\n(?:(?!---)[^\n]*\n)*?\s*edition\s*=\s*""(?<year>20\d\d)""")]
    private static partial Regex RustEdition();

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

    [GeneratedRegex(@"^\s*program\s+\w+\s*\(\s*input\b", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex PascalStandard();

    [GeneratedRegex(@"\{\$I\s+Graph\.P\}|\bBDos\s*\(|\{\$C-\}|\bLst\s*,|\bMsDos\s*\(\s*\w+\s*\)", RegexOptions.IgnoreCase)]
    private static partial Regex TurboPascal3();

    [GeneratedRegex(@"^\s*uses\s+[^;]*\b(Crt|Dos|Graph|Printer|Overlay|Turbo3)\b|^\s*unit\s+\w+\s*;", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex TurboPascal4();

    [GeneratedRegex(@"=\s*object\b", RegexOptions.IgnoreCase)]
    private static partial Regex TurboPascal55();

    [GeneratedRegex(@"^\s*asm\s*$|\bbegin\s+asm\b|^\s*uses\s+[^;]*\b(Objects|Drivers|Views|Menus|Dialogs|App)\b", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex TurboPascal6();

    [GeneratedRegex(@"\bPChar\b|\{\$X\+\}|\binherited\s+\w|\bBreak\s*;", RegexOptions.IgnoreCase)]
    private static partial Regex TurboPascal7();

    [GeneratedRegex(@"^\s*uses\s+[^;]*\b(SysUtils|Classes|Windows|Forms|System\.\w+|Vcl\.\w+)\b|=\s*class\b|^\s*try\s*$|\bAnsiString\b|\bResult\s*:=|\braise\s+\w+\.Create", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex DelphiPascal();

    [GeneratedRegex(@"\{\$(mode|modeswitch|codepage)\b|\{\$ifn?def\s+FPC|\bgeneric\s+\w+\s*<|^#!.*instantfpc", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex FreePascal();

    [GeneratedRegex(@"^\s*pour\s+\w+|\b(repete|répète|avance|recule|donne\s+"")", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex LogoFrench();

    [GeneratedRegex(@"^\s*\.?(macro|defmacro)\b|\b(localmake|ifelse|setitem|readlist|foreach|bk?reset|penerase)\b", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex LogoUcb();

    [GeneratedRegex(@"\b(window|button|static|listbox|dialog)create\b|\bsetpensize\s+\[|\bperspective\b", RegexOptions.IgnoreCase)]
    private static partial Regex LogoMsw();
}
