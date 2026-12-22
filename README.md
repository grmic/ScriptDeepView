# ScriptDeepView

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

PowerShell, Bash, sh, zsh, Python, JavaScript, TypeScript, Batch (cmd), VBScript, Perl, Ruby, PHP, Lua, AppleScript, AutoIt, AutoHotkey, fish, csh/tcsh, Tcl, Awk, sed, Groovy et R.
La détection combine le shebang, l'extension et, pour les fichiers sans extension, des heuristiques sur le contenu ([détails](docs/detection-langages.md)).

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
| 117 règles statiques | Sécurité, bugs et performance, avec gravité, ligne, extrait et correction proposée ([catalogue](docs/regles.md)). |
| Règles en YAML | Un fichier par langage dans [`rules/`](rules), plus vos propres dossiers de règles, validés au chargement ([format](docs/regles-yaml.md)). |
| Secrets | Mots de passe, jetons GitHub, GitLab, Slack, OpenAI, Anthropic, Stripe, Google, AWS ou Azure, chaînes de connexion, identifiants dans les URL, JWT, clés privées, chaînes à forte entropie. Les valeurs sont masquées dans la base, la console et les rapports. |
| IA locale (optionnel) | Description de chaque script, risque global, constats complémentaires, avis sur chaque constat statique. Moteur intégré, Ollama ou LM Studio ; modèle recommandé selon la mémoire et le GPU ; rien ne quitte la machine ; secrets masqués avant l'envoi ([détails](docs/ia-locale.md)). |
| Discussion avec l'IA | Questions au modèle local sur un script ou un constat, dans l'application de bureau ; tolérance réglable aux questions hors sujet ; discussions conservées seulement si vous le choisissez ([détails](docs/ia-locale.md#discuter-dun-script)). |
| Apprentissage des langages | `sdv lang set <fichier> <langage>` : la correction s'applique ensuite au même contenu, à la même extension ou au même interpréteur, et aux contenus proches ([détails](docs/apprentissage-langages.md)). |
| SQLite | Scans, fichiers, constats, analyses IA et corrections de langage ; réutilisation par hash SHA-256 ([détails](docs/stockage.md)). |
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
- [Écrire des règles en YAML](docs/regles-yaml.md)
- [Archives](docs/archives.md)
- [Stockage SQLite](docs/stockage.md)
- [Analyse par IA locale](docs/ia-locale.md)
- [Apprentissage des langages](docs/apprentissage-langages.md)
- [Sécurité et tests de sécurité](docs/securite.md)
- [Localisation](docs/localisation.md)
- [Développement : compiler, tester, ajouter une règle](docs/developpement.md)
- [Feuille de route](docs/feuille-de-route.md)
