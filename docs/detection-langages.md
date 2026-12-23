# Détection des langages et des versions

## Langage

`LanguageDetector` applique trois indices, du plus fiable au moins fiable. Le premier qui conclut l'emporte.

| Ordre | Indice | Confiance | Exemple |
|---|---|---|---|
| 1 | **Shebang** | 0,95 | `#!/usr/bin/env python3`, `#!/bin/bash`, `#!/usr/bin/env -S node --flag` |
| 2 | **Extension** | 0,90 | `.ps1`, `.sh`, `.py`… |
| 3 | **Contenu** (fichiers sans extension connue) | 0,40 à 0,80 | `@echo off`, `param(`, `if __name__ == "__main__"`, `<?php`… |

Le shebang passe avant l'extension : un fichier `deploy.sh` commençant par `#!/bin/bash` est classé Bash (et non sh POSIX). Les numéros de version d'interpréteur sont reconnus (`python3.12`, `pwsh`, `.exe` sous Windows).

Les **corrections de l'utilisateur** (`sdv lang set`) s'ajoutent à ces indices : même contenu, même extension ou interpréteur, contenu proche ; avec `--ai`, l'IA propose un langage pour les scripts encore non reconnus ([détails](apprentissage-langages.md)).

L'heuristique de contenu attribue un score à chaque langage d'après des marqueurs caractéristiques (16 premiers Ko seulement) ; en dessous d'un seuil, le fichier est classé **Inconnu** et n'est pas analysé. Les fichiers binaires (octet nul dans les 8 premiers Ko) sont écartés avant détection.

Les fichiers à extension générique `.txt`, `.text`, `.run` et `.payload` sont examinés comme les fichiers sans extension, mais retenus **uniquement s'ils commencent par un shebang** connu (par exemple le `payload.txt` d'une clé d'attaque USB qui commence par `#!/bin/bash`). L'heuristique de contenu ne s'applique pas à eux, pour éviter de prendre un simple texte pour un script. `--no-extensionless` les exclut aussi.

### Extensions reconnues

| Langage | Extensions | Interpréteurs (shebang) |
|---|---|---|
| PowerShell | `.ps1` `.psm1` `.psd1` | `pwsh`, `powershell` |
| Bash | `.bash` `.command` | `bash` |
| sh (POSIX) | `.sh` | `sh`, `dash`, `ash`, `ksh` |
| zsh | `.zsh` | `zsh` |
| Python | `.py` `.pyw` | `python`, `python2`, `python3` |
| JavaScript | `.js` `.mjs` `.cjs` | `node`, `nodejs`, `bun` |
| TypeScript | `.ts` `.mts` `.cts` | `deno`, `ts-node` |
| Batch | `.bat` `.cmd` | — |
| VBScript | `.vbs` `.vbe` | — |
| Perl | `.pl` `.pm` | `perl` |
| Ruby | `.rb` | `ruby` |
| PHP | `.php` | `php` |
| Lua | `.lua` | `lua` |
| AppleScript | `.applescript` `.scpt` | `osascript` |
| AutoIt | `.au3` | — |
| AutoHotkey | `.ahk` `.ah2` | — |
| fish | `.fish` | `fish` |
| csh / tcsh | `.csh` `.tcsh` | `csh`, `tcsh` |
| Tcl | `.tcl` `.tk` | `tclsh`, `wish` |
| Awk | `.awk` `.gawk` | `awk`, `gawk`, `mawk`, `nawk` |
| sed | `.sed` | `sed`, `gsed` |
| Groovy | `.groovy` `.gvy` `.gsh` | `groovy` |
| R | `.R` `.r` | `Rscript` |
| C# | `.cs` `.csx` | `dotnet`, `dotnet-script`, `csi` |
| C | `.c` `.h` | `tcc` |
| C++ | `.cpp` `.cc` `.cxx` `.c++` `.hpp` `.hh` `.hxx` `.h++` `.ipp` `.tpp`, `.h` | — |
| Rust | `.rs` | `cargo`, `rust-script` |
| BASIC | `.bas`, `.prg` (Commodore 64), `.asc` (listing MSX) | `bwbasic` |
| Pascal | `.pas` `.pp` `.dpr` `.lpr` `.dpk` `.inc` | `instantfpc` |
| Assembleur x86 | `.asm` `.s` `.nasm` `.inc` | — |
| Assembleur Z80 | `.z80` `.a80`, `.asm` `.s` `.inc` | — |
| Assembleur 68000 | `.68k` `.m68k` `.x68` `.a68`, `.asm` `.s` `.inc` | — |
| Logo | `.logo` `.lgo` `.lg` | `ucblogo`, `logo` |

Un fichier `.h` est classé C++ s'il en contient la syntaxe (`class`, `namespace`, `template`, `std::`…), sinon C. Un en-tête C avec `extern "C"` reste du C. L'Objective-C n'est pas pris en charge : un `.h` qui en contient n'est pas analysé.

Le contenu départage aussi les extensions des vieux langages ([détails](#vieux-langages)).

La table est dans `src/ScriptDeepView.Core/Detection/LanguageCatalog.cs`.

## Encodage

UTF-8 (avec ou sans BOM), UTF-16 LE/BE (avec BOM) ; à défaut, repli en Latin-1 pour les anciens scripts Windows. Le hash est calculé sur les octets bruts.

## Version

`VersionDetector` estime la **version minimale** requise. Il regarde d'abord les déclarations explicites, puis la syntaxe la plus récente utilisée. Le résultat est accompagné de l'indice (`evidence`) qui l'a déterminé.

| Langage | Déclarations explicites | Exemples d'indices de syntaxe |
|---|---|---|
| PowerShell | `#Requires -Version 5.1`, `#Requires -PSEdition Core` | `class` → 5.0+, `ForEach-Object -Parallel`, `??`, `?.`, `&&` → 7.0+, `clean {}` → 7.3+ ; sinon 2.0+ |
| Python | shebang `python3.11` | `print "x"` → 2.x, f-strings → 3.6+, `:=` → 3.8+, `match`/`case` → 3.10+, `except*` → 3.11+, `def f[T]()` / `type X =` → 3.12+ |
| Bash | — | `declare -A`, `mapfile`, `${v,,}` → 4.0+, `declare -n` → 4.3+, `${v@Q}` → 4.4+, `$EPOCHSECONDS` → 5.0+ |
| JavaScript | — | `let`/`const`/`=>` → ES2015, `async`/`await` → ES2017, `?.`/`??` → ES2020, `??=` → ES2021, `#privé`/`.at()` → ES2022 ; sinon ES5 |
| PHP | `declare(strict_types=1)` → 7.0+ | `fn() =>` → 7.4+, `match()` → 8.0+, `enum` → 8.1+, `readonly class` → 8.2+ |
| Perl | `use 5.010;`, `use v5.36;` | — |
| Lua | — | `goto` → 5.2+, `//` → 5.3+, `<const>` → 5.4+ |
| Ruby | — | `&.` → 2.3+, `case`/`in` → 2.7+, `def m() = …` → 3.0+ |
| AutoIt | — | `Null` → 3.3.10+, maps `Local $m[]` → 3.3.16+ ; sinon 3.x |
| AutoHotkey | `#Requires AutoHotkey v2.0` | syntaxe `Commande, paramètres` → 1.1, fonctions `MsgBox(…)`, `=>`, `class … extends` → 2.0+ |
| Tcl | `package require Tcl 8.6` | — |
| fish | — | 3.x |
| C# | — | `$"…"` → 6.0+, `using var` → 8.0+, `record` → 9.0+, `namespace X;` → 10.0+, `"""` → 11.0+, `class X(…)` → 12.0+, `#:package` → 14.0+, `union X(…)` → 15.0+ |
| C | — | `for (int …)`, `stdint.h` → C99+, `_Generic`, `_Atomic` → C11+, `nullptr`, `[[nodiscard]]` → C23+ ; sinon C89+ |
| C++ | — | `auto`, `nullptr`, lambdas → C++11+, `make_unique` → C++14+, `if constexpr`, `auto [a, b]` → C++17+, `concept`, `co_await` → C++20+, `std::expected`, `std::print` → C++23+ ; sinon C++98+ |
| Rust | `edition = "2024"` dans l'en-tête d'un script cargo | `async` → 1.39+, `format!("{x}")` → 1.58+, `let … else` → 1.65+, `LazyLock` → 1.80+, `if … && let` → 1.88+ |
| Batch / VBScript | — | `cmd.exe` / WSH `5.x` |

Ces estimations sont heuristiques : une syntaxe récente présente dans une chaîne de caractères peut relever la version estimée. L'IA locale reçoit cette estimation et peut la nuancer dans sa description.

Le fichier de projet (`.csproj`, `Cargo.toml`) n'est pas lu : la version vient seulement du code.

## Projets compilés (C#, C, C++, Rust)

- Chaque fichier est analysé séparément, ligne par ligne, sans compilation : les règles ne suivent pas une valeur d'un fichier à l'autre. Elles complètent les outils du langage (analyseurs .NET, `clang-tidy`, `cargo clippy`), sans les remplacer.
- Les dossiers `bin` et `obj` placés à côté d'un projet `.csproj`, `.fsproj` ou `.vbproj`, `target` à côté d'un `Cargo.toml`, et `CMakeFiles` sont ignorés. Un dossier `bin` ordinaire reste parcouru. `--no-default-excludes`, ou la case correspondante de l'application, les réintègre.
- Pour écarter le code généré qui reste, ajouter un motif : `--exclude "**/*.Designer.cs"`.
- Avec l'IA locale, un gros projet peut demander beaucoup de temps : commencer par un sous-dossier.

## Vieux langages

Pour le BASIC, le Pascal, les assembleurs et le Logo, la colonne « version » indique le **dialecte** ou la **famille de processeur**.

| Langage | Variantes reconnues | Indices |
|---|---|---|
| BASIC | GW-BASIC, MSX BASIC, MSX2 BASIC, Commodore 64 BASIC V2, AmigaBASIC, QBasic / QuickBASIC | Instructions propres à une machine : `DEF SEG`, `VPOKE`, `SET PAGE`, `POKE 53280`, `LIBRARY "graphics.library"`, `SELECT CASE`… |
| Pascal | Pascal standard, Turbo Pascal 3 à 7, Delphi / Object Pascal, Free Pascal | Unités (`Crt`, `Graph`, `SysUtils`), `object`, `class`, `{$mode}` |
| Assembleur x86 | 8086 (16 bits), 80386 (32 bits), x86-64 | Registres `ax`, `eax`, `rax` ; syntaxes Intel (MASM, TASM, NASM) et AT&T |
| Assembleur Z80 | Z80, Z80 (MSX), Z80 (CP/M), Z180 / R800, Game Boy | Appels du BIOS MSX, `org 100h`, `ldh` |
| Assembleur 68000 | 68000, 68000 (Amiga), 68010+, 68020+ | `_LVO…`, `$dff…`, `movec`, `bfextu` |
| Logo | Logo français (`POUR … FIN`), UCBLogo, MSWLogo / FMSLogo | — |

Un listing sans instruction propre à une machine (`10 PRINT "BONJOUR"`) reste « BASIC », sans dialecte : les BASIC de Microsoft se ressemblent trop pour conclure.

### BASIC enregistrés sous forme binaire

Par défaut, ces machines n'enregistrent pas le texte du programme, mais des codes. ScriptDeepView les décode en un listing, qui sert à l'analyse, à l'aperçu et à l'IA. Le fichier n'est jamais modifié, et rien n'est exécuté.

| Format | Lu | Remarque |
|---|---|---|
| GW-BASIC / BASICA | oui | Y compris les programmes enregistrés avec la protection `SAVE "…",P`. |
| MSX BASIC (1 et 2) | oui | |
| Commodore 64 (`.prg`) | oui | Chargement en 0801h. Les codes de couleur et de curseur apparaissent en clair (`{clear}`, `{white}`). Si du code machine suit le BASIC, seul le BASIC est lu. |
| AmigaBASIC, QuickBASIC 4.x | non | Signalé dans les remarques du scan : réenregistrer en texte avec `SAVE "nom",A`. |

La structure du fichier est vérifiée ligne par ligne avant de l'accepter, car le premier octet ne suffit pas. Un `.bas` illisible est toujours signalé ; un `.prg` qui ne contient que du code machine est ignoré.

Les accents des textes MS-DOS (page de codes 437) et la marque de fin de fichier Ctrl-Z sont reconnus.

### Extensions partagées

| Extension | Départage |
|---|---|
| `.bas` | Un module Visual Basic ou VBA (`Attribute VB_Name`, `Option Explicit`…) n'est pas du BASIC d'époque : il n'est pas analysé. |
| `.asm`, `.s`, `.inc` | Le processeur est déduit des instructions et des registres. Les autres processeurs (6502, ARM, MIPS, RISC-V…) ne sont pas analysés. |
| `.pp` | Pascal ou Puppet. |
| `.prg`, `.asc` | Retenus seulement si le contenu est un programme BASIC (`.prg` sert aussi à FoxPro, `.asc` aux clés PGP). |

Les images de disquettes et de cassettes (`.d64`, `.dsk`, `.adf`, `.cas`) ne sont pas ouvertes : en extraire d'abord les fichiers.
