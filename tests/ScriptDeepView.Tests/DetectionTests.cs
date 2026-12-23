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
    [InlineData("Program.cs", "", ScriptLanguage.CSharp)]
    [InlineData("outil.csx", "", ScriptLanguage.CSharp)]
    [InlineData("main.c", "", ScriptLanguage.C)]
    [InlineData("api.h", "#ifdef __cplusplus\nextern \"C\" {\n#endif\nint run(void);\n", ScriptLanguage.C)]
    [InlineData("main.cpp", "", ScriptLanguage.Cpp)]
    [InlineData("api.hpp", "", ScriptLanguage.Cpp)]
    [InlineData("jeu.bas", "10 PRINT", ScriptLanguage.Basic)]
    [InlineData("jeu.pas", "", ScriptLanguage.Pascal)]
    [InlineData("jeu.dpr", "", ScriptLanguage.Pascal)]
    [InlineData("jeu.z80", "", ScriptLanguage.AsmZ80)]
    [InlineData("jeu.68k", "", ScriptLanguage.Asm68000)]
    [InlineData("dessin.lgo", "", ScriptLanguage.Logo)]
    [InlineData("main.rs", "#![allow(dead_code)]\nfn main() {}", ScriptLanguage.Rust)]
    public void Detects_by_extension(string path, string content, ScriptLanguage expected)
    {
        var result = _detector.Detect(path, content);
        Assert.Equal(expected, result.Language);
        Assert.Equal(DetectionMethod.Extension, result.Method);
    }

    [Theory]
    [InlineData("a.h", "class Foo {\npublic:\n  int x;\n};", ScriptLanguage.Cpp)]
    [InlineData("a.h", "#include <vector>\n", ScriptLanguage.Cpp)]
    [InlineData("a.h", "#ifdef __cplusplus\ntemplate <class T> T f(T);\n#endif\nint run(void);\n", ScriptLanguage.C)]
    [InlineData("a.h", "@interface Foo : NSObject\n@end", ScriptLanguage.Unknown)]
    [InlineData("a.h", "#import <Foundation/Foundation.h>\nstd::string x;", ScriptLanguage.Unknown)]
    [InlineData("vector", "#include <bits/stl.h>\n#ifndef V\n#define V\nnamespace std {\ntemplate <class T>\nclass vector {};\n}", ScriptLanguage.Cpp)]
    public void Tells_c_cpp_and_objective_c_apart(string path, string content, ScriptLanguage expected) =>
        Assert.Equal(expected, _detector.Detect(path, content).Language);

    [Theory]
    [InlineData("using System;\nnamespace A;\npublic static class P { }", ScriptLanguage.CSharp)]
    [InlineData("#include <stdio.h>\nint main(void) { return 0; }", ScriptLanguage.C)]
    [InlineData("use std::fs;\nfn main() { println!(\"x\"); }", ScriptLanguage.Rust)]
    public void Detects_compiled_languages_from_content(string content, ScriptLanguage expected) =>
        Assert.Equal(expected, _detector.Detect("source", content).Language);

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
    [InlineData("#!/usr/bin/env dotnet\n", ScriptLanguage.CSharp)]
    [InlineData("#!/usr/bin/env dotnet-script\n", ScriptLanguage.CSharp)]
    [InlineData("#!/usr/bin/tcc -run\n", ScriptLanguage.C)]
    [InlineData("#!/usr/bin/env -S cargo +nightly -Zscript\n", ScriptLanguage.Rust)]
    [InlineData("#!/usr/bin/env rust-script\n", ScriptLanguage.Rust)]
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
    [InlineData(ScriptLanguage.CSharp, "var s = $\"{a}\";", "6.0+")]
    [InlineData(ScriptLanguage.CSharp, "using var f = File.OpenRead(p);", "8.0+")]
    [InlineData(ScriptLanguage.CSharp, "namespace App;\npublic class A { }", "10.0+")]
    [InlineData(ScriptLanguage.CSharp, "public class A(int x) { }", "12.0+")]
    [InlineData(ScriptLanguage.CSharp, "#:package Humanizer@2.14.1\nConsole.WriteLine(1);", "14.0+")]
    [InlineData(ScriptLanguage.CSharp, "public union Pet(Cat, Dog);", "15.0+")]
    [InlineData(ScriptLanguage.C, "int main() { return 0; }", "C89+")]
    [InlineData(ScriptLanguage.C, "for (int i = 0; i < n; i++) f(i);", "C99+")]
    [InlineData(ScriptLanguage.C, "_Static_assert(sizeof(int) == 4, \"int\");", "C11+")]
    [InlineData(ScriptLanguage.C, "char *p = nullptr;", "C23+")]
    [InlineData(ScriptLanguage.Cpp, "int main() { return 0; }", "C++98+")]
    [InlineData(ScriptLanguage.Cpp, "auto p = f();", "C++11+")]
    [InlineData(ScriptLanguage.Cpp, "auto [a, b] = f();", "C++17+")]
    [InlineData(ScriptLanguage.Cpp, "template <typename T> requires std::integral<T>\nT f(T x);", "C++20+")]
    [InlineData(ScriptLanguage.Cpp, "std::println(\"x\");", "C++23+")]
    [InlineData(ScriptLanguage.Rust, "async fn run() {}", "1.39+")]
    [InlineData(ScriptLanguage.Rust, "let Some(x) = y else { return };", "1.65+")]
    [InlineData(ScriptLanguage.Rust, "if a && let Some(x) = y { }", "1.88+")]
    [InlineData(ScriptLanguage.Rust, "#!/usr/bin/env cargo\n---\n[package]\nedition = \"2024\"\n---\nfn main() {}", "édition 2024")]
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
