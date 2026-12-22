using ScriptDeepView.Core.Detection;
using ScriptDeepView.Core.Model;

namespace ScriptDeepView.Tests;

public class LanguageDetectorTests
{
    private readonly LanguageDetector _detector = new();

    [Theory]
    [InlineData("x.ps1", "Write-Host hi", ScriptLanguage.PowerShell)]
    [InlineData("x.psm1", "", ScriptLanguage.PowerShell)]
    [InlineData("x.py", "print(1)", ScriptLanguage.Python)]
    [InlineData("x.sh", "echo hi", ScriptLanguage.Sh)]
    [InlineData("x.bash", "echo hi", ScriptLanguage.Bash)]
    [InlineData("x.CMD", "echo hi", ScriptLanguage.Batch)]
    [InlineData("x.vbs", "MsgBox 1", ScriptLanguage.VBScript)]
    [InlineData("x.mjs", "export {}", ScriptLanguage.JavaScript)]
    [InlineData("x.ts", "let a: number", ScriptLanguage.TypeScript)]
    [InlineData("x.applescript", "", ScriptLanguage.AppleScript)]
    [InlineData("AlphaBlend.au3", "#include <GUIConstantsEx.au3>", ScriptLanguage.AutoIt)]
    [InlineData("x.AU3", "", ScriptLanguage.AutoIt)]
    [InlineData("x.ahk", "", ScriptLanguage.AutoHotkey)]
    [InlineData("x.ah2", "", ScriptLanguage.AutoHotkey)]
    [InlineData("x.fish", "", ScriptLanguage.Fish)]
    [InlineData("x.tcsh", "", ScriptLanguage.Csh)]
    [InlineData("x.tcl", "", ScriptLanguage.Tcl)]
    [InlineData("x.awk", "", ScriptLanguage.Awk)]
    [InlineData("x.sed", "", ScriptLanguage.Sed)]
    [InlineData("build.groovy", "", ScriptLanguage.Groovy)]
    [InlineData("analyse.R", "", ScriptLanguage.R)]
    public void Detects_by_extension(string path, string content, ScriptLanguage expected)
    {
        var result = _detector.Detect(path, content);
        Assert.Equal(expected, result.Language);
        Assert.Equal(DetectionMethod.Extension, result.Method);
    }

    [Theory]
    [InlineData("#!/bin/bash\necho", ScriptLanguage.Bash)]
    [InlineData("#!/usr/bin/env python3\nprint(1)", ScriptLanguage.Python)]
    [InlineData("#!/usr/bin/env -S python3.12 -u\nprint(1)", ScriptLanguage.Python)]
    [InlineData("#!/usr/local/bin/pwsh\nWrite-Host", ScriptLanguage.PowerShell)]
    [InlineData("#!/usr/bin/env node\n", ScriptLanguage.JavaScript)]
    [InlineData("#!/bin/zsh\n", ScriptLanguage.Zsh)]
    [InlineData("#!/usr/bin/perl -w\n", ScriptLanguage.Perl)]
    [InlineData("#!/usr/bin/osascript\n", ScriptLanguage.AppleScript)]
    [InlineData("#!/usr/bin/env fish\n", ScriptLanguage.Fish)]
    [InlineData("#!/bin/tcsh -f\n", ScriptLanguage.Csh)]
    [InlineData("#!/usr/bin/tclsh\n", ScriptLanguage.Tcl)]
    [InlineData("#!/usr/bin/awk -f\n", ScriptLanguage.Awk)]
    [InlineData("#!/usr/bin/env gawk -f\n", ScriptLanguage.Awk)]
    [InlineData("#!/bin/sed -f\n", ScriptLanguage.Sed)]
    [InlineData("#!/usr/bin/env groovy\n", ScriptLanguage.Groovy)]
    [InlineData("#!/usr/bin/env Rscript\n", ScriptLanguage.R)]
    public void Shebang_wins_over_extension(string content, ScriptLanguage expected)
    {
        var result = _detector.Detect("/tmp/script.sh", content);
        Assert.Equal(expected, result.Language);
        Assert.Equal(DetectionMethod.Shebang, result.Method);
    }

    [Fact]
    public void Detects_batch_from_content()
    {
        var result = _detector.Detect("install", "@echo off\r\nsetlocal\r\nif exist foo goto :end\r\n:end\r\n");
        Assert.Equal(ScriptLanguage.Batch, result.Language);
        Assert.Equal(DetectionMethod.Content, result.Method);
    }

    [Fact]
    public void Detects_python_from_content()
    {
        const string code = "import os\nfrom sys import argv\n\ndef main():\n    pass\n\nif __name__ == '__main__':\n    main()\n";
        Assert.Equal(ScriptLanguage.Python, _detector.Detect("tool", code).Language);
    }

    [Fact]
    public void Detects_autoit_from_content()
    {
        const string code = "#include <GUIConstantsEx.au3>\r\nLocal $hGUI = GUICreate(\"Test\")\r\nGUISetState(@SW_SHOW)\r\nWhile 1\r\n    If GUIGetMsg() = $GUI_EVENT_CLOSE Then ExitLoop\r\nWEnd\r\n";
        Assert.Equal(ScriptLanguage.AutoIt, _detector.Detect("tool", code).Language);
    }

    [Fact]
    public void Text_file_with_shebang_is_detected_but_not_from_content()
    {
        Assert.Equal(ScriptLanguage.Bash, _detector.Detect("payload.txt", "#!/bin/bash\nLED SETUP\n").Language);
        Assert.Equal(ScriptLanguage.Unknown, _detector.Detect("notes.txt", "import os\nfrom sys import argv\n\ndef main():\n    pass\n").Language);
    }

    [Fact]
    public void Plain_text_is_unknown()
    {
        Assert.Equal(ScriptLanguage.Unknown, _detector.Detect("README", "Ceci est un simple texte.\nRien d'autre.").Language);
    }
}

public class VersionDetectorTests
{
    private readonly VersionDetector _detector = new();

    [Theory]
    [InlineData(ScriptLanguage.PowerShell, "#Requires -Version 5.1\nGet-Item", "5.1+")]
    [InlineData(ScriptLanguage.PowerShell, "1..3 | ForEach-Object -Parallel { $_ }", "7.0+")]
    [InlineData(ScriptLanguage.PowerShell, "class Foo { }", "5.0+")]
    [InlineData(ScriptLanguage.PowerShell, "Get-Item .", "2.0+")]
    [InlineData(ScriptLanguage.Python, "#!/usr/bin/env python3.11\nprint(1)", "3.11")]
    [InlineData(ScriptLanguage.Python, "print \"hello\"", "2.x")]
    [InlineData(ScriptLanguage.Python, "x = f\"{a}\"", "3.6+")]
    [InlineData(ScriptLanguage.Python, "if (n := len(a)) > 3: pass", "3.8+")]
    [InlineData(ScriptLanguage.Python, "match cmd:\n    case 1:\n        pass", "3.10+")]
    [InlineData(ScriptLanguage.Python, "def first[T](xs: list[T]) -> T: ...", "3.12+")]
    [InlineData(ScriptLanguage.Bash, "declare -A map", "4.0+")]
    [InlineData(ScriptLanguage.Bash, "echo ${name@Q}", "4.4+")]
    [InlineData(ScriptLanguage.JavaScript, "var a = 1;", "ES5")]
    [InlineData(ScriptLanguage.JavaScript, "const a = () => 1;", "ES2015+")]
    [InlineData(ScriptLanguage.JavaScript, "const v = a?.b ?? 2;", "ES2020+")]
    [InlineData(ScriptLanguage.Php, "<?php $r = match($x) { 1 => 'a' };", "8.0+")]
    [InlineData(ScriptLanguage.Php, "<?php enum Suit { case Hearts; }", "8.1+")]
    [InlineData(ScriptLanguage.Perl, "use 5.010;\nsay 1;", "5.10+")]
    [InlineData(ScriptLanguage.Perl, "use v5.36;", "5.36+")]
    [InlineData(ScriptLanguage.Lua, "local x <const> = 1", "5.4+")]
    [InlineData(ScriptLanguage.Ruby, "user&.name", "2.3+")]
    [InlineData(ScriptLanguage.AutoIt, "MsgBox(0, \"a\", \"b\")", "3.x")]
    [InlineData(ScriptLanguage.AutoIt, "Local $v = Null", "3.3.10+")]
    [InlineData(ScriptLanguage.AutoIt, "Local $m[]", "3.3.16+")]
    [InlineData(ScriptLanguage.AutoHotkey, "#Requires AutoHotkey v2.0\nMsgBox(\"a\")", "2.0+")]
    [InlineData(ScriptLanguage.AutoHotkey, "MsgBox, hello", "1.1")]
    [InlineData(ScriptLanguage.Tcl, "package require Tcl 8.6\nputs hi", "8.6+")]
    [InlineData(ScriptLanguage.Fish, "echo hi", "3.x")]
    public void Estimates_minimum_version(ScriptLanguage language, string code, string expected)
    {
        Assert.Equal(expected, _detector.Detect(language, code)?.Version);
    }
}

public class ShebangTests
{
    [Theory]
    [InlineData("#!/usr/bin/env python3\n", "python3")]
    [InlineData("#! /bin/sh -e\n", "sh")]
    [InlineData("#!/usr/bin/env -S VAR=1 node --flag\n", "node")]
    [InlineData("#!C:\\Python\\python.exe\r\n", "python")]
    [InlineData("echo\n", null)]
    public void Extracts_interpreter(string content, string? expected) =>
        Assert.Equal(expected, Shebang.GetInterpreter(content));

    [Theory]
    [InlineData("python3.11", "python3", "3.11")]
    [InlineData("python3", "python3", "3")]
    [InlineData("bash", "bash", null)]
    public void Splits_version(string interpreter, string name, string? version)
    {
        var (n, v) = Shebang.SplitVersion(interpreter);
        Assert.Equal(name, n);
        Assert.Equal(version, v);
    }
}
