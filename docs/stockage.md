# Stockage SQLite

## Emplacement

Par défaut, `scans.db` dans le dossier de données locales de l'utilisateur, sous `ScriptDeepView/` :

| Système | Chemin |
|---|---|
| Windows | `%LOCALAPPDATA%\ScriptDeepView\scans.db` |
| macOS | `~/Library/Application Support/ScriptDeepView/scans.db` |
| Linux | `~/.local/share/ScriptDeepView/scans.db` |

Un autre emplacement se choisit dans l'écran **Fichier** de l'application (réglage `database.path` de `settings.json`) ; la commande `sdv` le suit. L'option `--db <fichier>` reste prioritaire. Si le dossier choisi est absent (disque débranché), l'ouverture est refusée au lieu de créer une base vide. La base est créée et mise à jour automatiquement (migrations EF Core) à l'ouverture ; elle est en mode WAL.

## Sauvegarde et chargement

Une sauvegarde est faite avec la fonction de copie de SQLite : elle est cohérente même si la base est ouverte, et tient en un seul fichier. Ne copiez pas `scans.db` à la main pendant l'utilisation : les dernières écritures sont dans `scans.db-wal`.

**Sauvegardes automatiques** : dans le dossier `backups`, à côté de la base, avant chaque mise à jour de sa structure (`…-update.db`) et avant chaque chargement (`…-load.db`). Les 5 dernières de chaque sorte sont gardées. Elles ne sont pas chiffrées, comme la base elle-même, et ne suivent pas la base quand elle est déplacée.

**Chiffrement** (`.sdvbak`) : clé dérivée du mot de passe par PBKDF2-HMAC-SHA256 (600 000 itérations, sel aléatoire), contenu en AES-256-GCM par blocs de 1 Mio. En-tête, ordre des blocs et fin de fichier sont authentifiés : tout changement est détecté. La copie en clair intermédiaire reste à côté de la base, puis est supprimée.

**Contrôles avant chargement**, sur une copie :

1. signature SQLite et taille (4 Go au plus) ;
2. structure identique à celle que créent les migrations de ScriptDeepView, à la même version : ni déclencheur, ni vue, ni table ou colonne inconnue ; une base plus récente que l'application est refusée ;
3. intégrité du fichier (`integrity_check`) et des liens entre tables ;
4. valeurs lisibles : types, énumérations, dates, taille des textes.

Une base plus ancienne est mise à niveau sur la copie, avant l'échange. Ces contrôles ne détectent pas de **faux résultats** dans une base bien formée : ne chargez que des bases de confiance.

## Schéma

```text
Scans 1───* ScriptFiles 1───* Findings          AiAnalyses (indexée par Sha256)
                                                 LanguageCorrections (indexée par Sha256)
                                                 FindingAnnotations (indexée par Key)
                                                 RuleExclusions (indexée par RuleId et Path)
                                                 AiBenchmarks
ChatConversations 1───* ChatMessages             ChatKeptScripts (clé : Path)
```

| Table | Colonnes principales |
|---|---|
| `Scans` | `Id`, `StartedAtUtc`, `CompletedAtUtc`, `Status` (Running/Completed/Cancelled/Failed), `Roots`, `ToolVersion`, `RulesetVersion`, `ArchivesScanned`, `FileCount`, `ReusedCount`, `FindingCount`, `ErrorCount`, `AiProvider`, `AiModel`, `AiAnalyzedCount` |
| `ScriptFiles` | `Id`, `ScanId`, `Path`, `InArchive`, `SizeBytes`, `LastWriteTimeUtc`, `Sha256`, `Language`, `LanguageVersion`, `LanguageVersionEvidence`, `DetectionConfidence`, `DetectionMethod`, `LineCount`, `Reused`, `Incomplete`, `Signature`, `SignatureSigner`, `SignatureIssuer`, `SignatureThumbprint`, `SignatureTimestampUtc` ([détails](signatures.md)) |
| `Findings` | `Id`, `ScriptFileId`, `RuleId`, `Category`, `Severity`, `Line`, `Column`, `Snippet` |
| `AiAnalyses` | `Id`, `Sha256`, `Provider`, `Model`, `Culture`, `PromptVersion`, `CreatedAtUtc`, `Summary`, `Risk`, `FindingsJson` (constats et avis de l'IA), `Truncated` (lu en partie), `ContextLength`, `Parts`, `ExampleCount`, `ExamplesKey` (avis donnés en exemple), `PromptTokens`, `CompletionTokens`, `DurationMs` |
| `LanguageCorrections` | `Id`, `Sha256`, `Path`, `Extension`, `Interpreter`, `Language`, `Features`, `Sample` (secrets masqués), `CreatedAtUtc` ([détails](apprentissage-langages.md)) |
| `FindingAnnotations` | `Id`, `Key`, `Path`, `RuleId`, `Status` (ToReview/Positive/FalsePositive), `Comment`, `Example` (code concerné, secrets masqués), `Language`, `UpdatedAtUtc` |
| `RuleExclusions` | `Id`, `RuleId`, `Path` (fichier, dossier ou archive), `IsFolder`, `Reason`, `CreatedAtUtc` |
| `AiBenchmarks` | `Id`, `CreatedAtUtc`, `ScanId`, `Provider`, `Model`, `Device`, `ToolVersion`, `Scripts`, `PromptTokens`, `CompletionTokens`, `GenerationMs`, `TotalMs`, `TokensPerSecond` |
| `ChatConversations` | `Id`, `Path`, `Sha256` (script au début de la discussion), `Title`, `CreatedAtUtc`, `UpdatedAtUtc` |
| `ChatMessages` | `Id`, `ConversationId`, `CreatedAtUtc`, `Question` (secrets masqués), `Answer`, `Refused` (hors sujet), `Model` |
| `ChatKeptScripts` | `Path` : scripts dont l'utilisateur conserve les discussions |

Les énumérations sont stockées en texte (`'High'`, `'PowerShell'`) pour rester lisibles en SQL. Les dates sont en UTC. Les textes des règles ne sont **pas** stockés : seul l'identifiant l'est, et le titre est traduit à l'affichage, ce qui permet de changer de langue sans réanalyser.

La suppression d'un scan supprime ses fichiers et constats (cascade). « Tout effacer » supprime tous les scans et les analyses de l'IA, puis compacte le fichier (`VACUUM`) ; les statuts, commentaires, règles ignorées, discussions, langages appris et mesures de vitesse sont conservés. Aucun effacement ne touche aux scripts eux-mêmes.

## Statuts et commentaires

Un avis n'est pas rattaché à un scan mais à une clé : empreinte du chemin, de la règle et de l'extrait de code. Il est donc retrouvé au scan suivant, même si des lignes ont été ajoutées ailleurs, et disparaît si le code concerné change.

Quand l'extrait ne suffit pas à identifier le code (secret masqué, ligne tronquée, même extrait présent plusieurs fois, constat proposé par l'IA), la clé inclut l'empreinte du fichier : l'avis ne vaut que tant que le fichier entier est inchangé. Un faux positif ne peut donc pas masquer un autre code que celui qui a été vérifié.

L'avis garde aussi le code concerné, pour servir d'[exemple à l'IA](ia-locale.md#apprendre-de-vos-avis). « Tout effacer » ne le supprime pas ; remettre le constat à « À vérifier » sans commentaire, si.

## Règles ignorées

Une exclusion vaut pour une règle et un fichier, ou un dossier avec tout ce qu'il contient. Elle est appliquée à l'affichage et dans les rapports, pas pendant l'analyse : les constats restent en base, et retirer l'exclusion les fait réapparaître aussitôt. Contrairement à un faux positif, elle couvre aussi les constats futurs de cette règle à cet endroit, même si le code change : réservez-la aux dossiers dont vous maîtrisez le contenu. Un fichier déplacé n'est plus couvert.

## Discussions

Une discussion est rattachée au chemin du script, pas à un scan. Elle n'est enregistrée que si « Conserver les discussions de ce script » est coché. Elle s'efface depuis sa fenêtre, ou avec toutes les autres depuis l'écran **Paramètres** (la base est alors compactée).

## Vitesse de l'IA

Chaque scan qui envoie au moins un script au modèle ajoute une ligne à `AiBenchmarks` ; les analyses reprises ne comptent pas. La vitesse est le nombre de jetons générés divisé par le temps de génération : sans le chargement du modèle ni la lecture du script pour le moteur intégré et Ollama. LM Studio ne donne que la durée totale, qui sert alors de base.

## Réutilisation par hash

Chaque contenu est identifié par son **SHA-256**. Avant d'analyser un lot, ScriptDeepView cherche, pour chaque hash, le dernier fichier analysé (non repris) dont le scan utilisait la **même version de l'ensemble de règles**. S'il existe, ses constats sont recopiés et le fichier est marqué `Reused = 1`.

Conséquences :

- un fichier inchangé n'est pas réanalysé d'un scan à l'autre ;
- une copie identique ailleurs (autre dossier, dans une archive) non plus ;
- toute modification d'une règle change `RulesetVersion` et force une réanalyse ;
- un fichier dont un contrôle a été abandonné (`Incomplete = 1`, message « Contrôle incomplet ») n'est jamais repris : il est réanalysé au scan suivant ;
- `--force` réanalyse tout.

L'analyse IA, coûteuse, est réutilisée de la même façon (clé : hash + fournisseur + modèle + langue + version du prompt). Elle est refaite si vos [avis sur des constats semblables](ia-locale.md#apprendre-de-vos-avis) ont changé. Les scripts non reconnus sont enregistrés avec `Language = 'Unknown'` et sans constat ; des résultats repris ne le sont que si le langage n'a pas changé (une correction peut l'avoir modifié).

## Requêtes utiles

```sql
-- Constats critiques du dernier scan
SELECT f.Path, x.RuleId, x.Line, x.Snippet
FROM Findings x JOIN ScriptFiles f ON f.Id = x.ScriptFileId
WHERE f.ScanId = (SELECT MAX(Id) FROM Scans) AND x.Severity = 'Critical';

-- Nouveaux fichiers entre deux scans (3 et 4)
SELECT Path FROM ScriptFiles WHERE ScanId = 4
EXCEPT SELECT Path FROM ScriptFiles WHERE ScanId = 3;

-- Fichiers modifiés entre deux scans
SELECT b.Path FROM ScriptFiles a JOIN ScriptFiles b ON a.Path = b.Path
WHERE a.ScanId = 3 AND b.ScanId = 4 AND a.Sha256 <> b.Sha256;

-- Description IA des scripts du dernier scan
SELECT f.Path, a.Risk, a.Summary
FROM ScriptFiles f JOIN Scans s ON s.Id = f.ScanId
JOIN AiAnalyses a ON a.Sha256 = f.Sha256 AND a.Provider = s.AiProvider AND a.Model = s.AiModel
WHERE f.ScanId = (SELECT MAX(Id) FROM Scans);

-- Répartition des langages
SELECT Language, COUNT(*) FROM ScriptFiles WHERE ScanId = 4 GROUP BY Language ORDER BY 2 DESC;
```

## Migrations

Les migrations sont dans `src/ScriptDeepView.Storage/Migrations`. Après une modification des entités :

```bash
dotnet tool restore
dotnet ef migrations add NomDeLaMigration --project src/ScriptDeepView.Storage --output-dir Migrations
```
