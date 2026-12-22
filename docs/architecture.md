# Architecture

## Vue d'ensemble

```text
                 ┌────────────────────────── Interfaces ───────────────────────────┐
                 │  ScriptDeepView.Cli (sdv)   │ ScriptDeepView.Desktop │  Web (futur) │
                 └──────────────┬──────────────────────────────────────────────────┘
                                │ ScanRequest / IProgress<ScanProgress> / ScanSummary
                 ┌──────────────▼──────────────┐
                 │  ScriptDeepView.Application │  ScanService, rapports, AiSetup, réglages
                 └──┬────────────┬─────────┬───┘
                    │            │         │
   ┌────────────────▼───┐ ┌──────▼──────┐ ┌▼──────────────────────┐ ┌────────────────────┐
   │ ScriptDeepView.Core│ │ .Analyzers  │ │ ScriptDeepView.Storage│ │ ScriptDeepView.AI  │
   │ découverte,        │ │ règles      │ │ EF Core + SQLite      │ │ ILlmProvider       │
   │ détection, archives│ │ statiques   │ │ migrations            │ │ Ollama, LM Studio, │
   │ localisation       │ │             │ │                       │ │                    │
   └────────────────────┘ └─────────────┘ └───────────────────────┘ └────────────────────┘
```

Les dépendances vont toujours vers `Core`. `Application` assemble le tout ; les interfaces ne connaissent que `Application` (et, pour l'affichage, les modèles de rapport).

## Projets

| Projet | Rôle | Dépendances externes |
|---|---|---|
| `ScriptDeepView.Core` | Modèle (`ScriptLanguage`, `Finding`, `Severity`…), `ScriptDiscovery`, `LanguageDetector`, `VersionDetector`, `ArchiveExplorer`, `TextDecoder`, `FileHasher`, `Strings` (localisation) | Microsoft.Extensions.FileSystemGlobbing, SharpCompress |
| `ScriptDeepView.Analyzers` | `RuleLoader` (YAML), `StaticAnalyzer`, `RegexRule`, `MissingPatternRule`, règles C# (`builtin`), `SecretMasker`, `HighEntropy` | YamlDotNet |
| `ScriptDeepView.AI` | `ILlmProvider` et fournisseurs `OllamaProvider`, `OpenAiCompatibleProvider` (LM Studio), `EndpointPolicy`, `HardwareProbe`, `ModelAdvisor`, `ModelCatalog`, `ModelDownloader`, prompts (`ScriptPromptBuilder`), validation (`AiResponseParser`), `SecretRedactor`, `AiLanguageIdentifier` | — |
| `ScriptDeepView.AI.Embedded` | `EmbeddedLlmProvider` : llama.cpp, gabarit de discussion du modèle, grammaire JSON | LLamaSharp, LLamaSharp.Backend.Cpu (CPU + Metal), LLamaSharp.Backend.Vulkan |
| `ScriptDeepView.Storage` | `ScriptDeepViewDbContext`, entités, migrations, `ScanStore` | Microsoft.EntityFrameworkCore.Sqlite |
| `ScriptDeepView.Application` | `ScanService` (orchestration), `AiEnricher` / `AiEnrichmentService` (IA pendant ou après un scan), `AiSetup` (choix du fournisseur et du modèle), `LlmProviderFactory`, `LanguageLearning`, `ScriptPreview`, `AppSettings` (réglages des interfaces graphiques), rapports : `ScanReportBuilder` (JSON), `HtmlReportWriter`, `SarifReportWriter`, `ReportExporter`, `ScanComparison`, `RiskScore`, `RuleExclusions` ; discussion et correction : `ScriptChatEngine`, `FixVerifier` | — |
| `ScriptDeepView.Cli` | Commandes `scan`, `history`, `show`, `diff`, `delete`, `rules`, `ignore`, `ai`, `lang` | System.CommandLine |
| `ScriptDeepView.Desktop` | Application de bureau : vues XAML, vues-modèles MVVM, boîtes de dialogue, textes `UiStrings.resx` ([détails](interface-graphique.md)) | Avalonia 12, Avalonia.Controls.DataGrid, CommunityToolkit.Mvvm |

Les versions des paquets sont centralisées dans `Directory.Packages.props` ; les options de compilation communes (avertissements bloquants, analyseurs de sécurité, audit NuGet) dans `Directory.Build.props`.

## Déroulement d'un scan

1. **Découverte** (`ScriptDiscovery`) : chaque racine est parcourue dans sa propre tâche ; les fichiers candidats (extension connue, fichier sans extension, archive si l'option est active) sont publiés dans un `Channel` borné. Les doublons dus à des racines imbriquées sont éliminés.
2. **Lots de 64 fichiers**, traités en parallèle (`Parallel.ForEachAsync`, un fil par cœur par défaut) :
   1. lecture du contenu (ou exploration de l'archive), calcul du **SHA-256**, décodage du texte (les fichiers binaires sont écartés), détection du langage ;
   2. une requête SQLite récupère les contenus **déjà analysés avec la même version des règles** ;
   3. analyse statique des seuls contenus nouveaux, estimation de la version du langage ;
   4. écriture du lot dans SQLite par un seul écrivain ;
   5. avec `--ai`, envoi des contenus nouveaux au modèle, un à la fois, et enregistrement dans `AiAnalyses`.

   La détection du langage consulte aussi les corrections de l'utilisateur (`LearnedLanguages`) ; un script non reconnu est soumis à l'IA si elle est active, sinon enregistré comme inconnu.
3. **Bilan** : le scan est marqué `Completed`, `Cancelled` ou `Failed`, avec ses compteurs.

Le parallélisme est limité aux étapes sans état (lecture, analyse) : le contexte EF Core n'est utilisé que par un fil à la fois.

## Indépendance vis-à-vis de l'interface

`ScanService.RunAsync(ScanRequest, ScanStore, IProgress<ScanProgress>?, CancellationToken)` ne fait aucune entrée/sortie console et ne lit aucune configuration globale. Une interface :

- construit une `ScanRequest` (emplacements avec leur profondeur, filtres, options d'archives) ;
- reçoit l'avancement via `IProgress<ScanProgress>` ;
- peut annuler via le `CancellationToken` ;
- relit les résultats depuis `ScanStore` ou `ScanReportBuilder`.

Une interface web pourra donc héberger `ScanService` dans un service ASP.NET Core (tâche de fond par scan, avancement poussé par SignalR) sans modifier le cœur. Points à prévoir pour ce cas : restreindre les emplacements scannables côté serveur, authentification, et une base par utilisateur ou par instance.

## Choix techniques

- **Règles décrites en YAML** (dossier `rules/`, intégré à l'assembly) et dossiers de règles personnelles : ajout ou désactivation sans recompiler. La logique qui ne s'exprime pas par un motif reste en C# et est référencée par `type: builtin`.
- **Masquage centralisé des secrets** : `StaticAnalyzer` passe chaque extrait, quelle que soit la règle, au `SecretMasker` (motifs `secret: true` et entropie), puis le tronque.
- **Règles par expressions régulières, ligne à ligne** : rapides, sans dépendance aux interpréteurs, applicables à 19 langages. Limite : pas d'analyse de flux de données ; l'IA locale complète (description, second avis, constats supplémentaires).
- **Version de l'ensemble de règles** : empreinte SHA-256 des identifiants, gravités et motifs. Toute modification d'une règle change cette version et provoque une réanalyse.
- **SharpCompress** pour les archives : formats multiples (dont 7z et rar) en lecture seule, sans extraction sur disque.
- **System.CommandLine 2** pour la CLI : aide et validation générées, textes localisés.
