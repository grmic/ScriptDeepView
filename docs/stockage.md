# Stockage SQLite

## Emplacement

Par défaut, `scans.db` dans le dossier de données locales de l'utilisateur, sous `ScriptDeepView/` :

| Système | Chemin |
|---|---|
| Windows | `%LOCALAPPDATA%\ScriptDeepView\scans.db` |
| macOS | `~/Library/Application Support/ScriptDeepView/scans.db` |
| Linux | `~/.local/share/ScriptDeepView/scans.db` |

Option `--db <fichier>` pour en utiliser une autre. La base est créée et mise à jour automatiquement (migrations EF Core) à l'ouverture ; elle est en mode WAL.

## Schéma

```text
Scans 1───* ScriptFiles 1───* Findings          AiAnalyses (indexée par Sha256)
                                                 LanguageCorrections (indexée par Sha256)
                                                 FindingAnnotations (indexée par Key)
                                                 AiBenchmarks
ChatConversations 1───* ChatMessages             ChatKeptScripts (clé : Path)
```

| Table | Colonnes principales |
|---|---|
| `Scans` | `Id`, `StartedAtUtc`, `CompletedAtUtc`, `Status` (Running/Completed/Cancelled/Failed), `Roots`, `ToolVersion`, `RulesetVersion`, `ArchivesScanned`, `FileCount`, `ReusedCount`, `FindingCount`, `ErrorCount`, `AiProvider`, `AiModel`, `AiAnalyzedCount` |
| `ScriptFiles` | `Id`, `ScanId`, `Path`, `InArchive`, `SizeBytes`, `LastWriteTimeUtc`, `Sha256`, `Language`, `LanguageVersion`, `LanguageVersionEvidence`, `DetectionConfidence`, `DetectionMethod`, `LineCount`, `Reused` |
| `Findings` | `Id`, `ScriptFileId`, `RuleId`, `Category`, `Severity`, `Line`, `Column`, `Snippet` |
| `AiAnalyses` | `Id`, `Sha256`, `Provider`, `Model`, `Culture`, `PromptVersion`, `CreatedAtUtc`, `Summary`, `Risk`, `FindingsJson` (constats et avis de l'IA), `Truncated` (lu en partie), `ContextLength`, `Parts`, `PromptTokens`, `CompletionTokens`, `DurationMs` |
| `LanguageCorrections` | `Id`, `Sha256`, `Path`, `Extension`, `Interpreter`, `Language`, `Features`, `Sample` (secrets masqués), `CreatedAtUtc` ([détails](apprentissage-langages.md)) |
| `FindingAnnotations` | `Id`, `Key`, `Path`, `RuleId`, `Status` (ToReview/Positive/FalsePositive), `Comment`, `UpdatedAtUtc` |
| `AiBenchmarks` | `Id`, `CreatedAtUtc`, `ScanId`, `Provider`, `Model`, `Device`, `ToolVersion`, `Scripts`, `PromptTokens`, `CompletionTokens`, `GenerationMs`, `TotalMs`, `TokensPerSecond` |
| `ChatConversations` | `Id`, `Path`, `Sha256` (script au début de la discussion), `Title`, `CreatedAtUtc`, `UpdatedAtUtc` |
| `ChatMessages` | `Id`, `ConversationId`, `CreatedAtUtc`, `Question` (secrets masqués), `Answer`, `Refused` (hors sujet), `Model` |
| `ChatKeptScripts` | `Path` : scripts dont l'utilisateur conserve les discussions |

Les énumérations sont stockées en texte (`'High'`, `'PowerShell'`) pour rester lisibles en SQL. Les dates sont en UTC. Les textes des règles ne sont **pas** stockés : seul l'identifiant l'est, et le titre est traduit à l'affichage, ce qui permet de changer de langue sans réanalyser.

La suppression d'un scan supprime ses fichiers et constats (cascade). « Tout effacer » supprime tous les scans et les analyses de l'IA, puis compacte le fichier (`VACUUM`) ; les statuts, commentaires, discussions, langages appris et mesures de vitesse sont conservés. Aucun effacement ne touche aux scripts eux-mêmes.

## Statuts et commentaires

Un avis n'est pas rattaché à un scan mais à une clé : empreinte du chemin, de la règle et de l'extrait de code. Il est donc retrouvé au scan suivant, même si des lignes ont été ajoutées ailleurs, et disparaît si le code concerné change.

Quand l'extrait ne suffit pas à identifier le code (secret masqué, ligne tronquée, même extrait présent plusieurs fois, constat proposé par l'IA), la clé inclut l'empreinte du fichier : l'avis ne vaut que tant que le fichier entier est inchangé. Un faux positif ne peut donc pas masquer un autre code que celui qui a été vérifié.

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
- `--force` réanalyse tout.

L'analyse IA, coûteuse, est réutilisée de la même façon (clé : hash + fournisseur + modèle + langue + version du prompt). Les scripts non reconnus sont enregistrés avec `Language = 'Unknown'` et sans constat ; des résultats repris ne le sont que si le langage n'a pas changé (une correction peut l'avoir modifié).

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
