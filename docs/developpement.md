# Développement

## Prérequis

- SDK .NET 10 (`global.json` accepte toute version 10.0.1xx ou plus récente du même niveau) ;
- aucun autre outil : SQLite est embarqué via `Microsoft.Data.Sqlite`.

## Compiler et tester

```bash
dotnet build                  # avertissements bloquants, analyseurs de sécurité, audit NuGet
dotnet test                   # xUnit v3 via Microsoft.Testing.Platform
dotnet test -- --filter-class "ScriptDeepView.Tests.SecurityTests"
```

`global.json` active le lanceur de tests Microsoft.Testing.Platform (obligatoire avec xUnit v3 et le SDK .NET 10).

## Organisation des tests

| Fichier | Couverture |
|---|---|
| `DetectionTests.cs` | Shebang, extensions, heuristiques, versions |
| `RuleTests.cs` | Un exemple positif **par règle** (vérifié automatiquement), exemples négatifs, version de l'ensemble de règles |
| `RuleLoaderTests.cs` | Chargement YAML, règles personnelles, désactivation, erreurs de schéma, garde-fous `Security_*` |
| `SecretsTests.cs` | Détection des secrets, faux positifs connus, masquage |
| `DiscoveryTests.cs` | Profondeur globale et par dossier, exclusions, doublons, fichiers sans extension, taille |
| `ArchiveTests.cs` | zip, tar.gz, gzip seul, imbrication, et garde-fous `Security_*` |
| `ScanServiceTests.cs` | Pipeline complet avec SQLite : réutilisation par hash, `--force`, archives, annulation, suppression, rapport |
| `ChatTests.cs` | Discussions : contenu envoyé et taille, hors sujet, conservation, effacement, script modifié |
| `DatabaseFileTests.cs` | Sauvegarde, chiffrement, bases refusées, chargement, déplacement, écran Fichier |
| `ModelFolderTests.cs` | Dossier des modèles : choix, déplacement, échec, disque absent |
| `UpdateTests.cs` | Versions, choix du fichier, empreinte, hôtes autorisés |
| `SecurityTests.cs` | ReDoS, masquage des secrets, séquences de terminal, injection HTML/SQL, liens symboliques, non-exécution |
| `LocalizationTests.cs` | Complétude fr/en, paramètres, choix de langue, `--depth-for` |

## Ajouter une règle

1. Dans le fichier `rules/<langage>.yaml` concerné, ajouter une entrée avec un **nouvel** identifiant :
   ```yaml
     - id: SDV-PY-013
       category: security
       severity: high
       languages: [Python]
       pattern: '\bjsonpickle\.decode\s*\('
       title:
         fr: 'Désérialisation jsonpickle non sûre'
         en: 'Unsafe jsonpickle deserialisation'
       fix:
         fr: 'Utiliser json.loads sur des données de confiance.'
         en: 'Use json.loads on trusted data.'
   ```
   Toutes les propriétés sont décrites dans [regles-yaml.md](regles-yaml.md). Pour une logique qui ne s'exprime pas par un motif, implémenter `IRule` en C#, l'enregistrer dans `RuleLoader.BuiltIns` et la déclarer avec `type: builtin`.
2. Ajouter un exemple positif dans `RuleTests.Positives` (sinon `Every_rule_has_a_positive_sample` échoue) et, si possible, un exemple négatif.
3. Mettre à jour [regles.md](regles.md).

La version de l'ensemble de règles change automatiquement : les scans suivants réanalysent les fichiers.

## Ajouter un langage

1. `ScriptLanguage` (énumération), `LanguageCatalog` (extensions, interpréteurs), éventuellement un signal dans `LanguageDetector` et des indices dans `VersionDetector`.
2. Syntaxe des commentaires dans `Analyzers/CommentSyntax.cs`.
3. Libellé `Enum.ScriptLanguage.<Nom>` si le nom doit être traduit, fichier `rules/<langage>.yaml` et tests.

## Publier

```bash
# Ligne de commande
dotnet publish src/ScriptDeepView.Cli -c Release -r osx-arm64 --self-contained -o dist/osx-arm64

# Application de bureau : ScriptDeepView.app pour macOS, ou un dossier pour Windows et Linux
build/macos-app.sh
dotnet publish src/ScriptDeepView.Desktop -c Release -r win-x64 --self-contained -o dist/desktop-win-x64
```

Identifiants d'exécution courants : `win-x64`, `win-arm64`, `osx-arm64`, `linux-x64`, `linux-arm64`.

## Conventions

- Code et commentaires en français, identifiants en anglais.
- Pas de texte d'interface en dur : tout passe par `Strings` (CLI, rapports, règles) ou `Loc` (application de bureau, `UiStrings.resx`).
- Aucun accès console ou interface dans `Core`, `Analyzers`, `Storage`, `Application`.

## Publier une release

1. Sur GitHub : **Releases › Draft a new release**, créer un tag de la forme `v0.4.0` (ou `v0.5.0-beta.1`) sur `main`, puis **Publish release**.
2. Le workflow [`release.yml`](../.github/workflows/release.yml) compile `sdv` et l'application de bureau, avec le numéro de version du tag.
3. Les fichiers apparaissent sur la page de la release :

| Système | Ligne de commande | Application de bureau |
|---|---|---|
| Windows x64 | `sdv-<version>-win-x64.zip` | `ScriptDeepView-<version>-win-x64.zip` |
| macOS Apple Silicon | `sdv-<version>-osx-arm64.tar.gz` | `ScriptDeepView-<version>-osx-arm64.zip` |
| Linux x64 | `sdv-<version>-linux-x64.tar.gz` | `ScriptDeepView-<version>-linux-x64.tar.gz` |

`SHA256SUMS.txt` contient les sommes de contrôle. .NET, le moteur IA (llama.cpp) et, sous Windows, le runtime Visual C++ sont inclus : rien d'autre à installer. Seul le modèle d'IA se télécharge à part, depuis l'écran « IA locale » ou avec `sdv ai download`. Le workflow vérifie que le moteur se charge sur chaque système (`sdv ai status`), sous Windows dans un conteneur sans Visual C++.

- Le tag doit pointer sur un commit qui contient `release.yml`, sinon rien ne se déclenche. Un simple brouillon ne déclenche rien non plus.
- En cas d'échec, relancer le workflow depuis l'onglet **Actions** : les fichiers déjà joints sont remplacés.
- Les fichiers ne sont pas signés avec un certificat payant. Windows SmartScreen et macOS Gatekeeper avertissent donc à la première ouverture. Sur macOS, autoriser l'application dans **Réglages Système › Confidentialité et sécurité › Ouvrir quand même**.
