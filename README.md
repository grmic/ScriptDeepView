# ScriptDeepView

**English** · [Français](#scriptdeepview-français)

ScriptDeepView finds every script in the locations you choose, then, for each one:

- identifies the **language** and estimates the minimum **version** it needs;
- analyses it from a **security** standpoint (dynamic execution, download-and-execute, disabled protections…);
- detects **secrets**: passwords, API keys and tokens, connection strings, private keys. Their values are masked everywhere;
- spots **buggy or inefficient code**;
- writes a **description of what it does** and gives a second opinion using a **local AI**: built-in engine (llama.cpp, Metal on Apple Silicon, Vulkan on NVIDIA or AMD graphics cards), Ollama or LM Studio, with a model recommended for your machine;
- **learns** the languages you specify for scripts it does not recognise.

Results are stored in a **SQLite** database, which keeps the scan history. A file whose content has not changed is not analysed again.

Written in C# / .NET 10, compatible with **Windows**, **macOS Apple Silicon** and **Linux**. The interface is available in French and English, and designed to support other languages.

> Status: **stage 3** complete: desktop application and HTML/SARIF reports, on top of the local AI (stage 2) and the foundation (discovery, detection, YAML rules, secrets, archives, SQLite, command line). See the [roadmap](docs/feuille-de-route.md).

> The detailed documentation in [`docs/`](docs) is currently in French only.

![Desktop application: Results screen (French interface)](docs/images/2-resultats.png)

## Supported languages

PowerShell, Bash, sh, zsh, Python, JavaScript, TypeScript, Batch (cmd), VBScript, Perl, Ruby, PHP, Lua, AppleScript, AutoIt, AutoHotkey, fish, csh/tcsh, Tcl, Awk, sed, Groovy, R, C#, C, C++ and Rust, plus vintage languages: BASIC (GW-BASIC, MSX, MSX2, Commodore 64, AmigaBASIC, QBasic), Pascal (Turbo Pascal, Free Pascal, Delphi), x86, Z80 and 68000 assembly, and Logo. GW-BASIC, MSX and Commodore 64 programs saved in binary form are decoded into a readable listing.
Detection combines the shebang, the extension and, for files without an extension, content heuristics ([details](docs/detection-langages.md)). Build folders (`bin`, `obj`, `target`) are skipped next to a .NET or Rust project.

## Quick start

Prerequisite: [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

The command line is in French by default: add `--lang en`, or set the `SDV_LANG=en` environment variable, to use it in English.

```bash
git clone https://github.com/grmic/ScriptDeepView.git
cd ScriptDeepView
dotnet build -c Release

# Scan a folder (unlimited depth)
dotnet run --project src/ScriptDeepView.Cli -c Release -- scan ~/scripts

# Limit the depth, look inside archives, show only serious findings
dotnet run --project src/ScriptDeepView.Cli -c Release -- scan /opt /srv/deploy --depth 2 --archives -s High

# With the local AI: show the hardware and the recommended model, install it, scan
dotnet run --project src/ScriptDeepView.Cli -c Release -- ai status
dotnet run --project src/ScriptDeepView.Cli -c Release -- ai download
dotnet run --project src/ScriptDeepView.Cli -c Release -- scan ~/scripts --ai

# Specify the language of an unrecognised script (remembered for later scans)
dotnet run --project src/ScriptDeepView.Cli -c Release -- lang set ~/tools/deploy Ruby

# History, and showing a past scan again
dotnet run --project src/ScriptDeepView.Cli -c Release -- history
dotnet run --project src/ScriptDeepView.Cli -c Release -- show 3 --json report.json
```

Desktop application ([guide](docs/interface-graphique.md)):

```bash
dotnet run --project src/ScriptDeepView.Desktop -c Release
# or, on macOS Apple Silicon, build ScriptDeepView.app into dist/macos:
build/macos-app.sh
```

Reports and comparison:

```bash
sdv show 3 --html report.html --sarif report.sarif
sdv diff 3 4
```

To build a self-contained `sdv` executable:

```bash
# Windows x64, macOS Apple Silicon, Linux x64
dotnet publish src/ScriptDeepView.Cli -c Release -r win-x64   --self-contained -o dist/win-x64
dotnet publish src/ScriptDeepView.Cli -c Release -r osx-arm64 --self-contained -o dist/osx-arm64
dotnet publish src/ScriptDeepView.Cli -c Release -r linux-x64 --self-contained -o dist/linux-x64
```

For each release published on GitHub, these executables and the desktop application are built and attached to the release automatically ([details](docs/developpement.md#publier-une-release)).

Sample output (with `--lang en`):

```text
/home/alice/scripts/install.sh
  Bash 4.0+ · 8 lines
  [Critical ] 3:1      SDV-SH-001   Remote script executed directly (curl | sh)
             curl -fsSL https://example.org/install.sh | sudo bash
             → Download to a file, verify hash or signature, then execute.
  [High     ] 4:1      SDV-SH-004   rm -r on a path built from a variable
             rm -rf "$TARGET/"
             → Guard with ${VAR:?} to fail if the variable is empty (otherwise / may be erased).
```

All commands and options: [docs/utilisation-cli.md](docs/utilisation-cli.md).

To add your own rules, drop a YAML file into your personal rules folder, or pass `--rules <folder>` ([format](docs/regles-yaml.md)).

## Main features

| Feature | Details |
|---|---|
| Parallel discovery | Several locations scanned in parallel, **configurable depth** globally (`--depth`) or per folder (`--depth-for`), exclusions by folder name or glob pattern, maximum file size. |
| Archives (optional) | zip, 7z, tar, tar.gz/tgz, bz2, xz, rar, jar, nupkg, whl… including nested ones, read **in memory** with safeguards against decompression bombs ([details](docs/archives.md)). |
| 250 static rules | Security, bugs and performance, with severity, line, excerpt and suggested fix ([catalogue](docs/regles.md)). |
| YAML rules | One file per language in [`rules/`](rules), plus your own rule folders, validated on load ([format](docs/regles-yaml.md)). |
| Secrets | Passwords, GitHub, GitLab, Slack, OpenAI, Anthropic, Stripe, Google, AWS or Azure tokens, connection strings, credentials in URLs, JWTs, private keys, high-entropy strings. Values are masked in the database, the console and the reports. |
| Local AI (optional) | Description of each script, overall risk, additional findings, opinion on each static finding. Built-in engine, Ollama or LM Studio; model recommended according to memory and GPU; models folder of your choice; nothing leaves the machine; secrets masked before being sent to the model ([details](docs/ia-locale.md)). |
| Risk score | Each script gets a score from 0 to 100, riskiest first, based on severity, findings and your review ([details](docs/rapports.md#score-de-risque)). |
| Suggested fixes | The local AI rewrites the passage of a finding; before and after side by side, checked by the static rules. Your file is never changed ([details](docs/ia-locale.md#correction-proposée)). |
| Learns from your reviews | Findings you mark as false positive (or confirm) become examples for the local AI, which then flags similar findings as doubtful. Nothing is hidden: you decide ([details](docs/ia-locale.md#apprendre-de-vos-avis)). |
| PowerShell signatures | Signed or not, by whom, and whether the script changed since; on Windows, macOS and Linux. A publisher this computer cannot verify is never shown as valid ([details](docs/signatures.md)). |
| Ignored rules | Ignore a rule in a file or folder, with a reason (`sdv ignore`, or from a finding); reversible without a new scan ([details](docs/stockage.md#règles-ignorées)). |
| Chat with the AI | Ask the local model about a script or a finding, in the desktop application; adjustable tolerance for off-topic questions; conversations kept only if you choose to ([details](docs/ia-locale.md#discuter-dun-script)). |
| Language learning | `sdv lang set <file> <language>`: the correction then applies to the same content, the same extension or the same interpreter, and to similar content ([details](docs/apprentissage-langages.md)). |
| SQLite | Scans, files, findings, AI analyses and language corrections; reuse based on SHA-256 hashes ([details](docs/stockage.md)). |
| Backup and restore | Whole database in one file, optionally **encrypted** with a password (AES-256-GCM); security checks before loading; move the database elsewhere ([details](docs/stockage.md#sauvegarde-et-chargement)). |
| Updates | **Help › Check for updates**: only on request, download verified by SHA-256 ([guide](docs/interface-graphique.md#menu-aide)). |
| Desktop application | Avalonia (Windows, macOS, Linux): locations and depths, options, progress, filterable findings, script excerpt, history and comparison, rules, AI, languages ([guide](docs/interface-graphique.md)). |
| Reports | Coloured console, JSON, self-contained script-free **HTML**, **SARIF 2.1.0** (GitHub code scanning…), comparison of two scans (`sdv diff`). Configurable exit code for continuous integration (`--fail-on`) ([details](docs/rapports.md)). |
| Multilingual | Texts in `.resx` files, French by default ([add a language](docs/localisation.md)). |

## Architecture

```text
src/
  ScriptDeepView.Core          Model, discovery, language/version detection, archives, localisation
  ScriptDeepView.Analyzers     Rule engine, YAML loading, secret masking
  ScriptDeepView.AI            Ollama / LM Studio providers, hardware, model recommendation and download, prompts
  ScriptDeepView.AI.Embedded   Built-in engine (LLamaSharp, GGUF models, Metal)
  ScriptDeepView.Storage       EF Core + SQLite, migrations
  ScriptDeepView.Application   Scan orchestration and reports, with no user interface dependency
  ScriptDeepView.Cli           "sdv" command line
  ScriptDeepView.Desktop       Desktop application (Avalonia, MVVM)
rules/                         Bundled rules (YAML, one file per language + secrets)
tests/
  ScriptDeepView.Tests         Unit, integration and security tests (xUnit v3)
```

The core does not depend on any user interface: the CLI, the desktop application (Avalonia) and a possible future **web interface** (ASP.NET Core / Blazor) all call the same `ScanService`. See [docs/architecture.md](docs/architecture.md).

## Security

ScriptDeepView treats the scripts it analyses as **hostile**: it never executes them, never modifies them, extracts nothing to disk and neutralises control sequences before display. The code is checked by the .NET security analysers (`All` mode, warnings treated as errors), the NuGet dependency audit, CodeQL and a dedicated set of security tests. See [docs/securite.md](docs/securite.md).

## Documentation

These pages are in French.

- [Architecture](docs/architecture.md)
- [Desktop application](docs/interface-graphique.md)
- [Using the command line](docs/utilisation-cli.md)
- [HTML, JSON and SARIF reports, comparison](docs/rapports.md)
- [Language and version detection](docs/detection-langages.md)
- [Rule catalogue](docs/regles.md)
- [PowerShell signatures](docs/signatures.md)
- [Writing YAML rules](docs/regles-yaml.md)
- [Archives](docs/archives.md)
- [SQLite storage](docs/stockage.md)
- [Local AI analysis](docs/ia-locale.md)
- [Language learning](docs/apprentissage-langages.md)
- [Security and security tests](docs/securite.md)
- [Localisation](docs/localisation.md)
- [Development: build, test, add a rule](docs/developpement.md)
- [Roadmap](docs/feuille-de-route.md)

---

# ScriptDeepView (français)

[English](#scriptdeepview) · **Français**

ScriptDeepView découvre tous les scripts présents dans les emplacements choisis, puis, pour chacun :

- identifie le **langage** et estime sa **version** minimale ;
- l'analyse du point de vue de la **sécurité** (exécution dynamique, téléchargement puis exécution, désactivation des protections…) ;
- détecte les **secrets** : mots de passe, clés et jetons d'API, chaînes de connexion, clés privées. Leurs valeurs sont masquées partout ;
- repère le **code bogué ou peu optimisé** ;
- rédige une **description de sa fonction** et donne un second avis grâce à une **IA locale** : moteur intégré (llama.cpp, Metal sur Apple Silicon, Vulkan sur carte NVIDIA ou AMD), Ollama ou LM Studio, avec un modèle recommandé selon la machine ;
- **apprend** les langages que vous lui indiquez pour les scripts qu'il ne reconnaît pas.

Les résultats sont enregistrés dans une base **SQLite** : historique des scans, et un fichier dont le contenu n'a pas changé n'est pas réanalysé.

Écrit en C# / .NET 10, compatible **Windows**, **macOS Apple Silicon** et **Linux**. Interface en français, prévue pour d'autres langues (l'anglais est déjà fourni).

> État : **étape 3** terminée : application de bureau et rapports HTML/SARIF, en plus de l'IA locale (étape 2) et du socle (découverte, détection, règles YAML, secrets, archives, SQLite, ligne de commande). Voir la [feuille de route](docs/feuille-de-route.md).

![Application de bureau : écran Résultats](docs/images/2-resultats.png)

## Langages reconnus

PowerShell, Bash, sh, zsh, Python, JavaScript, TypeScript, Batch (cmd), VBScript, Perl, Ruby, PHP, Lua, AppleScript, AutoIt, AutoHotkey, fish, csh/tcsh, Tcl, Awk, sed, Groovy, R, C#, C, C++ et Rust, ainsi que de vieux langages : BASIC (GW-BASIC, MSX, MSX2, Commodore 64, AmigaBASIC, QBasic), Pascal (Turbo Pascal, Free Pascal, Delphi), assembleurs x86, Z80 et 68000, et Logo. Les programmes GW-BASIC, MSX et Commodore 64 enregistrés sous forme binaire sont décodés en un listing lisible.
La détection combine le shebang, l'extension et, pour les fichiers sans extension, des heuristiques sur le contenu ([détails](docs/detection-langages.md)). Les dossiers de compilation (`bin`, `obj`, `target`) sont ignorés à côté d'un projet .NET ou Rust.

## Démarrage rapide

Prérequis : [SDK .NET 10](https://dotnet.microsoft.com/download/dotnet/10.0).

```bash
git clone https://github.com/grmic/ScriptDeepView.git
cd ScriptDeepView
dotnet build -c Release

# Scanner un dossier (profondeur illimitée)
dotnet run --project src/ScriptDeepView.Cli -c Release -- scan ~/scripts

# Limiter la profondeur, explorer les archives, n'afficher que les constats graves
dotnet run --project src/ScriptDeepView.Cli -c Release -- scan /opt /srv/deploy --depth 2 --archives -s High

# Avec l'IA locale : voir le matériel et le modèle recommandé, l'installer, scanner
dotnet run --project src/ScriptDeepView.Cli -c Release -- ai status
dotnet run --project src/ScriptDeepView.Cli -c Release -- ai download
dotnet run --project src/ScriptDeepView.Cli -c Release -- scan ~/scripts --ai

# Indiquer le langage d'un script non reconnu (appris pour les scans suivants)
dotnet run --project src/ScriptDeepView.Cli -c Release -- lang set ~/outils/deploy Ruby

# Historique et réaffichage d'un scan
dotnet run --project src/ScriptDeepView.Cli -c Release -- history
dotnet run --project src/ScriptDeepView.Cli -c Release -- show 3 --json rapport.json
```

Application de bureau ([guide](docs/interface-graphique.md)) :

```bash
dotnet run --project src/ScriptDeepView.Desktop -c Release
# ou, sur macOS Apple Silicon, construire ScriptDeepView.app dans dist/macos :
build/macos-app.sh
```

Rapports et comparaison :

```bash
sdv show 3 --html rapport.html --sarif rapport.sarif
sdv diff 3 4
```

Pour obtenir un exécutable autonome `sdv` :

```bash
# Windows x64, macOS Apple Silicon, Linux x64
dotnet publish src/ScriptDeepView.Cli -c Release -r win-x64   --self-contained -o dist/win-x64
dotnet publish src/ScriptDeepView.Cli -c Release -r osx-arm64 --self-contained -o dist/osx-arm64
dotnet publish src/ScriptDeepView.Cli -c Release -r linux-x64 --self-contained -o dist/linux-x64
```

À chaque release publiée sur GitHub, ces exécutables et l'application de bureau sont compilés et joints automatiquement à la release ([détails](docs/developpement.md#publier-une-release)).

Exemple de sortie :

```text
/home/alice/scripts/install.sh
  Bash 4.0+ · 8 lignes
  [Critique ] 3:1      SDV-SH-001   Script distant exécuté directement (curl | sh)
             curl -fsSL https://example.org/install.sh | sudo bash
             → Télécharger dans un fichier, vérifier le hash ou la signature, puis exécuter.
  [Élevée   ] 4:1      SDV-SH-004   rm -r sur un chemin construit à partir d'une variable
             rm -rf "$TARGET/"
             → Protéger avec ${VAR:?} pour échouer si la variable est vide (sinon risque d'effacer /).
```

Toutes les commandes et options : [docs/utilisation-cli.md](docs/utilisation-cli.md).

Ajouter vos propres règles : déposez un fichier YAML dans votre dossier de règles personnelles, ou passez `--rules <dossier>` ([format](docs/regles-yaml.md)).

## Principales fonctionnalités

| Fonction | Détail |
|---|---|
| Découverte parallèle | Plusieurs emplacements parcourus en parallèle, **profondeur réglable** globalement (`--depth`) ou par dossier (`--depth-for`), exclusions par nom de dossier ou motif glob, taille maximale. |
| Archives (optionnel) | zip, 7z, tar, tar.gz/tgz, bz2, xz, rar, jar, nupkg, whl… y compris imbriquées, lues **en mémoire** avec garde-fous contre les bombes de décompression ([détails](docs/archives.md)). |
| 250 règles statiques | Sécurité, bugs et performance, avec gravité, ligne, extrait et correction proposée ([catalogue](docs/regles.md)). |
| Règles en YAML | Un fichier par langage dans [`rules/`](rules), plus vos propres dossiers de règles, validés au chargement ([format](docs/regles-yaml.md)). |
| Secrets | Mots de passe, jetons GitHub, GitLab, Slack, OpenAI, Anthropic, Stripe, Google, AWS ou Azure, chaînes de connexion, identifiants dans les URL, JWT, clés privées, chaînes à forte entropie. Les valeurs sont masquées dans la base, la console et les rapports. |
| IA locale (optionnel) | Description de chaque script, risque global, constats complémentaires, avis sur chaque constat statique. Moteur intégré, Ollama ou LM Studio ; modèle recommandé selon la mémoire et le GPU ; dossier des modèles au choix ; rien ne quitte la machine ; secrets masqués avant l'envoi ([détails](docs/ia-locale.md)). |
| Score de risque | Chaque script reçoit un score de 0 à 100, les plus risqués en tête, selon la gravité, les constats et vos avis ([détails](docs/rapports.md#score-de-risque)). |
| Correction proposée | L'IA locale réécrit le passage d'un constat ; avant et après côte à côte, contrôlé par les règles statiques. Votre fichier n'est jamais modifié ([détails](docs/ia-locale.md#correction-proposée)). |
| Apprentissage de vos avis | Les constats marqués « faux positif » (ou confirmés) servent d'exemples à l'IA locale, qui signale ensuite les constats semblables comme douteux. Rien n'est masqué : vous tranchez ([détails](docs/ia-locale.md#apprendre-de-vos-avis)). |
| Signature PowerShell | Signé ou non, par qui, et si le script a changé depuis ; sur Windows, macOS et Linux. Un éditeur que l'ordinateur ne peut pas vérifier n'est jamais annoncé valide ([détails](docs/signatures.md)). |
| Règles ignorées | Ignorer une règle dans un fichier ou un dossier, avec un motif (`sdv ignore`, ou depuis un constat) ; réversible sans nouveau scan ([détails](docs/stockage.md#règles-ignorées)). |
| Discussion avec l'IA | Questions au modèle local sur un script ou un constat, dans l'application de bureau ; tolérance réglable aux questions hors sujet ; discussions conservées seulement si vous le choisissez ([détails](docs/ia-locale.md#discuter-dun-script)). |
| Apprentissage des langages | `sdv lang set <fichier> <langage>` : la correction s'applique ensuite au même contenu, à la même extension ou au même interpréteur, et aux contenus proches ([détails](docs/apprentissage-langages.md)). |
| SQLite | Scans, fichiers, constats, analyses IA et corrections de langage ; réutilisation par hash SHA-256 ([détails](docs/stockage.md)). |
| Sauvegarde et chargement | Toute la base dans un fichier, **chiffré** par mot de passe au choix (AES-256-GCM) ; contrôles de sécurité avant chargement ; déplacement de la base ([détails](docs/stockage.md#sauvegarde-et-chargement)). |
| Mises à jour | **Aide › Rechercher une mise à jour** : seulement à la demande, téléchargement vérifié par SHA-256 ([guide](docs/interface-graphique.md#menu-aide)). |
| Application de bureau | Avalonia (Windows, macOS, Linux) : emplacements et profondeurs, options, avancement, constats filtrables, extrait du script, historique et comparaison, règles, IA, langages ([guide](docs/interface-graphique.md)). |
| Rapports | Console colorée, JSON, **HTML** autonome sans script, **SARIF 2.1.0** (GitHub code scanning…), comparaison de deux scans (`sdv diff`). Code de sortie configurable pour l'intégration continue (`--fail-on`) ([détails](docs/rapports.md)). |
| Multilingue | Textes dans des fichiers `.resx`, français par défaut ([ajouter une langue](docs/localisation.md)). |

## Architecture

```text
src/
  ScriptDeepView.Core          Modèle, découverte, détection langage/version, archives, localisation
  ScriptDeepView.Analyzers     Moteur de règles, chargement YAML, masquage des secrets
  ScriptDeepView.AI            Fournisseurs Ollama / LM Studio, matériel, recommandation et téléchargement de modèles, prompts
  ScriptDeepView.AI.Embedded   Moteur intégré (LLamaSharp, modèles GGUF, Metal)
  ScriptDeepView.Storage       EF Core + SQLite, migrations
  ScriptDeepView.Application   Orchestration des scans et rapports, sans aucune dépendance d'interface
  ScriptDeepView.Cli           Ligne de commande « sdv »
  ScriptDeepView.Desktop       Application de bureau (Avalonia, MVVM)
rules/                         Règles livrées (YAML, un fichier par langage + secrets)
tests/
  ScriptDeepView.Tests         Tests unitaires, d'intégration et de sécurité (xUnit v3)
```

Le cœur ne dépend d'aucune interface : la CLI, l'application de bureau (Avalonia) et une éventuelle **interface web** (ASP.NET Core / Blazor) appellent le même `ScanService`. Voir [docs/architecture.md](docs/architecture.md).

## Sécurité

ScriptDeepView traite les scripts analysés comme **hostiles** : il ne les exécute jamais, ne les modifie jamais, n'extrait rien sur le disque et neutralise les séquences de contrôle avant affichage. Le code est vérifié par les analyseurs de sécurité .NET (mode `All`, avertissements bloquants), l'audit NuGet des dépendances, CodeQL et une série de tests de sécurité dédiés. Voir [docs/securite.md](docs/securite.md).

## Documentation

- [Architecture](docs/architecture.md)
- [Application de bureau](docs/interface-graphique.md)
- [Utilisation de la ligne de commande](docs/utilisation-cli.md)
- [Rapports HTML, JSON, SARIF et comparaison](docs/rapports.md)
- [Détection des langages et des versions](docs/detection-langages.md)
- [Catalogue des règles](docs/regles.md)
- [Signature des scripts PowerShell](docs/signatures.md)
- [Écrire des règles en YAML](docs/regles-yaml.md)
- [Archives](docs/archives.md)
- [Stockage SQLite](docs/stockage.md)
- [Analyse par IA locale](docs/ia-locale.md)
- [Apprentissage des langages](docs/apprentissage-langages.md)
- [Sécurité et tests de sécurité](docs/securite.md)
- [Localisation](docs/localisation.md)
- [Développement : compiler, tester, ajouter une règle](docs/developpement.md)
- [Feuille de route](docs/feuille-de-route.md)
