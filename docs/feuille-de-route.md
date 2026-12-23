# Feuille de route

## Étape 1 : socle (terminée)

- Solution .NET 10 modulaire, multiplateforme (Windows, macOS Apple Silicon, Linux).
- Découverte parallèle avec profondeur globale ou par dossier, exclusions, taille maximale.
- Détection de 19 langages et estimation de leur version.
- 117 règles statiques en YAML : sécurité, secrets, bugs, performance ; règles personnelles et d'équipe.
- Exploration optionnelle des archives avec garde-fous.
- Stockage SQLite (EF Core), historique, réutilisation par hash.
- CLI `sdv` (scan, history, show, delete, rules), export JSON, codes de sortie pour la CI.
- Localisation français / anglais.
- Tests fonctionnels et de sécurité, analyseurs de sécurité .NET, audit des dépendances, CI et CodeQL.

## Étape 2 : IA locale (terminée)

- Fournisseurs `ILlmProvider` : **moteur intégré** (LLamaSharp, GGUF, Metal sur Apple Silicon), **Ollama** (`/api/chat`, schéma JSON), **LM Studio** et serveurs compatibles OpenAI.
- Détection du matériel (mémoire, Apple Silicon, GPU NVIDIA) et recommandation d'un modèle Qwen3.5 (2B, 4B, 9B ou 27B) ; téléchargement confirmé par l'utilisateur et vérifié par SHA-256.
- Description de chaque script, risque global, constats complémentaires, avis sur les constats statiques ; prompts localisés ; réponses validées.
- Réutilisation des analyses IA par hash (table `AiAnalyses`) ; `sdv ai analyze` pour un scan existant.
- Apprentissage des langages à partir des corrections de l'utilisateur (`sdv lang …`), identification par l'IA des scripts non reconnus.
- Sécurité : adresses locales seulement par défaut, secrets masqués avant l'envoi, protection contre l'injection de consignes, réponses bornées.

## Étape 3 : interface graphique et rapports (terminée)

- Application de bureau **Avalonia 12** (MVVM, CommunityToolkit.Mvvm) pour Windows, macOS Apple Silicon et Linux, en français et en anglais ([détails](interface-graphique.md)).
- Écrans : choix des emplacements avec leur profondeur (et glisser-déposer), options de scan et archives, avancement et annulation, constats filtrables avec détail, extrait du script et description par l'IA, historique et comparaison de deux scans, activation des règles et dossiers de règles, choix du fournisseur et du modèle d'IA avec recommandation et téléchargement, correction des langages non reconnus.
- Rapports **HTML** autonome sans script et **SARIF 2.1.0** ([détails](rapports.md)) ; `sdv scan|show --html|--sarif` et `sdv diff`.
- Logique partagée dans `ScriptDeepView.Application` (préparation de l'IA, réglages, rapports, comparaison, aperçu) pour la future interface web.
- Tests des vues-modèles, rendu réel des écrans (Avalonia Headless), tests de sécurité des rapports, des réglages et de l'aperçu.

## 0.5.0 : gestion des résultats (terminée)

- Statut (positif, faux positif) et commentaire sur chaque constat, conservés d'un scan à l'autre ; faux positifs masqués.
- Sélection de scripts : analyse avec ou sans IA, export, effacement.
- Vitesse de l'IA en tokens par seconde, enregistrée et comparée par modèle et par matériel.

## 0.5.1 : longs scripts (terminée)

- Contexte du modèle réglable, avec la longueur lue et la mémoire estimée.
- Analyse des longs scripts par parties, au choix de l'utilisateur.

## 0.6.0 : discussion avec l'IA (terminée)

- Discussion avec le modèle local sur un script ou un constat, avec tolérance réglable aux questions hors sujet.
- Conservation des discussions au choix de l'utilisateur, par script ; relecture, export et effacement.

## 0.7.0 : fichier et mise à jour (terminée)

- Écran **Fichier** : sauvegarde (chiffrée au choix), chargement contrôlé, déplacement et choix de l'emplacement de la base.
- Sauvegarde automatique avant une mise à jour de la base ou un chargement.
- **Aide › Rechercher une mise à jour**, avec téléchargement vérifié.

## 0.8.0 : par où commencer, comment corriger (terminée)

- Score de risque par script, les plus risqués en tête.
- Correction proposée par l'IA locale, avant et après côte à côte, contrôlée par les règles ; le fichier n'est jamais modifié.
- Règles ignorées dans un fichier ou un dossier, avec un motif (`sdv ignore`).
- Sur Mac, conseil d'utiliser Ollama quand il est plus rapide.

## 0.9.0 : dossier des modèles (terminée)

- Choix du dossier des modèles du moteur intégré, avec déplacement des modèles déjà téléchargés.
- **Aide › Quitter ScriptDeepView**.

## 0.10.0 : faux positifs et signatures (terminée)

- L'IA s'appuie sur vos avis (« positif », « faux positif ») pour juger les constats semblables.
- Contrôle de la signature des scripts PowerShell, sur les trois systèmes ; un script modifié après sa signature est signalé.

## 0.11.0 : C#, C, C++ et Rust (terminée)

- Reconnaissance, version estimée et 68 règles pour le C#, le C, le C++ et le Rust.
- Dossiers de compilation (`bin`, `obj`, `target`) ignorés à côté d'un projet.
- **Résultats** : un message explique un tableau vide et renvoie aux scripts ; le compteur sépare les constats des règles et ceux de l'IA.

## 0.12.0 : vieux langages (terminée)

- BASIC (GW-BASIC, MSX, MSX2, Commodore 64, AmigaBASIC, QBasic), Pascal, assembleurs x86, Z80 et 68000, Logo : reconnaissance, dialecte et 64 règles.
- Programmes GW-BASIC, MSX et Commodore 64 binaires décodés en listing.
- Consigne propre aux programmes d'époque pour l'IA locale.

## Plus tard

- Export des corrections de langage fréquentes en règles de détection YAML.

- **Interface web** (ASP.NET Core / Blazor) réutilisant `ScanService` : à cadrer (authentification, emplacements autorisés côté serveur, multi-utilisateur).
