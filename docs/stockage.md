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
```

| Table | Colonnes principales |
|---|---|
| `Scans` | `Id`, `StartedAtUtc`, `CompletedAtUtc`, `Status` (Running/Completed/Cancelled/Failed), `Roots`, `ToolVersion`, `RulesetVersion`, `ArchivesScanned`, `FileCount`, `ReusedCount`, `FindingCount`, `ErrorCount`, `AiProvider`, `AiModel`, `AiAnalyzedCount` |
| `ScriptFiles` | `Id`, `ScanId`, `Path`, `InArchive`, `SizeBytes`, `LastWriteTimeUtc`, `Sha256`, `Language`, `LanguageVersion`, `LanguageVersionEvidence`, `DetectionConfidence`, `DetectionMethod`, `LineCount`, `Reused` |
| `Findings` | `Id`, `ScriptFileId`, `RuleId`, `Category`, `Severity`, `Line`, `Column`, `Snippet` |
| `AiAnalyses` | `Id`, `Sha256`, `Provider`, `Model`, `Culture`, `PromptVersion`, `CreatedAtUtc`, `Summary`, `Risk`, `FindingsJson` (constats et avis de l'IA), `Truncated`, `PromptTokens`, `CompletionTokens`, `DurationMs` |
| `LanguageCorrections` | `Id`, `Sha256`, `Path`, `Extension`, `Interpreter`, `Language`, `Features`, `Sample` (secrets masqués), `CreatedAtUtc` ([détails](apprentissage-langages.md)) |

Les énumérations sont stockées en texte (`'High'`, `'PowerShell'`) pour rester lisibles en SQL. Les dates sont en UTC. Les textes des règles ne sont **pas** stockés : seul l'identifiant l'est, et le titre est traduit à l'affichage, ce qui permet de changer de langue sans réanalyser.

La suppression d'un scan supprime ses fichiers et constats (cascade).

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
