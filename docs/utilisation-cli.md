# Utilisation de la ligne de commande

L'exécutable s'appelle `sdv` (`sdv.exe` sous Windows). Depuis les sources : `dotnet run --project src/ScriptDeepView.Cli -- <commande>`.

## Options communes

| Option | Effet |
|---|---|
| `-l`, `--lang <fr\|en>` | Langue de l'interface. Sans option : variable `SDV_LANG`, sinon français. |
| `--db <fichier>` | Base SQLite. Par défaut, celle choisie dans l'écran **Fichier** de l'application, sinon : `%LOCALAPPDATA%\ScriptDeepView\scans.db` (Windows), `~/.local/share/ScriptDeepView/scans.db` (Linux), `~/Library/Application Support/ScriptDeepView/scans.db` (macOS). |
| `-r`, `--rules <chemin>` | Dossier ou fichier de règles YAML supplémentaire (répétable). Le dossier de règles personnelles est chargé automatiquement ([format](regles-yaml.md)). |
| `--disable-rule <id>` | Désactive une règle (répétable), ex. `--disable-rule SDV-JS-006`. |
| `--no-user-rules` | Ne charge pas le dossier de règles personnelles. |
| `-h`, `--help` | Aide de la commande. |

## `sdv scan <chemins>...`

Scanne un ou plusieurs dossiers ou fichiers et enregistre le résultat.

| Option | Défaut | Effet |
|---|---|---|
| `-d`, `--depth <N>` | illimitée | Profondeur maximale : `0` = le dossier seul, `1` = plus ses sous-dossiers directs, etc. |
| `--depth-for <chemin=N>` | — | Profondeur propre à un emplacement (répétable). Un chemin cité seulement ici est ajouté aux emplacements. |
| `-a`, `--archives` | non | Explore aussi les archives (voir [archives](archives.md)). |
| `--archive-depth <N>` | 4 | Profondeur maximale d'archives imbriquées ; un `.tar.gz` compte pour 2 (gzip puis tar). |
| `-x`, `--exclude <glob>` | — | Fichiers à ignorer, motif relatif à l'emplacement : `**/tests/**`, `*.min.js`… (répétable). |
| `--exclude-dir <nom>` | — | Nom de dossier à ignorer, à toute profondeur (répétable). |
| `--no-default-excludes` | — | Parcourt aussi `.git`, `.svn`, `.hg`, `node_modules`, `__pycache__`, `.venv`, `venv`, `.tox`, `.idea`, `.vs`, `CMakeFiles` et les [dossiers de compilation](detection-langages.md#projets-compilés-c-c-c-rust) .NET et Rust. |
| `--max-size <Mo>` | 5 | Taille maximale d'un script. |
| `--no-extensionless` | — | Ignore les fichiers sans extension (sinon détectés par shebang ou par contenu). |
| `-f`, `--force` | — | Réanalyse même les contenus déjà connus. |
| `--json <fichier>` | — | Exporte le rapport en JSON. |
| `--html <fichier>` | — | Exporte le rapport en HTML : un seul fichier, styles intégrés, aucun script ([rapports](rapports.md)). |
| `--sarif <fichier>` | — | Exporte le rapport en SARIF 2.1.0 (GitHub code scanning, Azure DevOps, VS Code…). |
| `--sarif-base <dossier>` | — | Racine du dépôt : chemins relatifs dans le SARIF, comme l'attend GitHub. |
| `--include-false-positives` | — | Inclut les constats marqués « faux positif » et ceux des règles ignorées (masqués par défaut, jamais pris en compte par `--fail-on`). |
| `-s`, `--min-severity <niveau>` | Info | Gravité minimale affichée/exportée : `Info`, `Low`, `Medium`, `High`, `Critical`. |
| `--fail-on <niveau>` | — | Code de sortie 1 si un constat atteint ce niveau. |
| `-p`, `--parallel <N>` | nb de cœurs | Fichiers analysés en parallèle. |
| `-q`, `--quiet` | — | Pas d'affichage du rapport. |
| `--ai` et `--ai-…` | — | Analyse par IA locale ; voir [IA locale](ia-locale.md#options). |

Exemples :

```bash
# Dossier personnel, deux niveaux de sous-dossiers seulement
sdv scan ~ --depth 2

# /opt sans limite, mais /home limité au premier niveau
sdv scan /opt --depth-for /home=1

# Windows : scripts et archives d'un partage, en anglais
sdv scan "\\serveur\deploiement" "C:\Scripts" --archives --lang en

# Intégration continue : échoue si un constat Élevé ou Critique est trouvé
sdv scan ./scripts --quiet --fail-on High --json sdv-report.json
```

## `sdv history`

Liste les derniers scans : identifiant, date, statut, nombre de fichiers, fichiers repris sans réanalyse, constats, emplacements. `-n`, `--limit <N>` (défaut 20).

## `sdv show <id>`

Réaffiche le rapport d'un scan enregistré. Options : `--json <fichier>`, `--html <fichier>`, `--sarif <fichier>`, `--sarif-base <dossier>`, `--include-false-positives`, `-s`, `--min-severity`. Avec un export, le rapport n'est pas affiché dans la console.

## `sdv diff <ancien> <récent>`

Compare deux scans : constats nouveaux, corrigés et inchangés, fichiers ajoutés, supprimés et modifiés. Un constat reste « le même » si des lignes ont été ajoutées au-dessus (il est identifié par le fichier, la règle et l'extrait de code). Code de sortie 1 s'il y a au moins un nouveau constat, ce qui permet de bloquer une régression en intégration continue.

```bash
sdv diff 12 15
```

## `sdv delete <id>`

Supprime un scan, ses fichiers et ses constats.

## `sdv rules`

Liste les règles (identifiant, gravité, famille, titre, langages, fichier d'origine des règles personnelles) et la version de l'ensemble de règles. `--language <Langage>` filtre sur un langage, par exemple `--language PowerShell`.

`sdv rules --validate <fichier|dossier>` vérifie des règles YAML sans rien scanner (code de sortie 2 et liste des erreurs si invalides).

## `sdv ai status`

Matériel détecté, modèle recommandé et raison du choix, fournisseurs disponibles et leurs modèles, catalogue (★ = recommandé).

## `sdv ai download [modèle]`

Télécharge un modèle du catalogue pour le moteur intégré (par défaut : le modèle recommandé). Affiche la taille, la source et la destination, puis demande confirmation (`-y`, `--yes` pour ne pas demander). Le fichier est vérifié par SHA-256.

## `sdv ai analyze <id>`

Ajoute l'analyse IA à un scan enregistré. Accepte les options `--ai-…` de `scan`. Les fichiers sont relus et comparés à leur hash ; un fichier modifié depuis est ignoré.

## `sdv ignore …`

Ignore une règle dans un fichier, un dossier (sous-dossiers compris) ou une archive. L'application et la ligne de commande partagent la même liste ([détails](stockage.md#règles-ignorées)).

| Commande | Effet |
|---|---|
| `sdv ignore add <règle> <chemin> --reason "…"` | Ignore la règle à cet endroit ; le motif est obligatoire. |
| `sdv ignore list` | Règles ignorées et leur motif. |
| `sdv ignore remove <id>` | Applique de nouveau la règle. |

```bash
sdv ignore add SDV-SH-001 ./tests --reason "Dossier de tests, jamais exécuté en production"
```

## `sdv lang …`

| Commande | Effet |
|---|---|
| `sdv lang unknown [--scan <id>]` | Scripts non reconnus du dernier scan (ou du scan indiqué). |
| `sdv lang set <fichier> <langage>` | Enregistre le langage d'un fichier ; appliqué aux scans suivants ([détails](apprentissage-langages.md)). |
| `sdv lang list` | Corrections enregistrées. |
| `sdv lang remove <id>` | Retire une correction. |

## Codes de sortie

| Code | Signification |
|---|---|
| 0 | Succès |
| 1 | Au moins un constat atteint le niveau `--fail-on` (`scan`), ou au moins un nouveau constat (`diff`) |
| 2 | Erreur : option invalide, emplacement introuvable, scan inexistant, fichier de règles invalide, échec du scan |
| 3 | Scan annulé (Ctrl+C) ; les fichiers déjà analysés restent enregistrés |

## Format JSON

```json
{
  "scanId": 8,
  "startedAtUtc": "2026-12-21T17:19:31.82Z",
  "status": "Completed",
  "roots": ["/srv/scripts"],
  "toolVersion": "0.1.0",
  "rulesetVersion": "c9ec48d2e533e17a",
  "totals": { "files": 1, "reused": 0, "findings": 6, "bySeverity": { "Critical": 1 }, "byLanguage": { "Bash": 1 } },
  "files": [{
    "path": "/srv/scripts/b.sh",
    "language": "Bash", "languageVersion": "4.0+", "languageVersionEvidence": "declare -A",
    "detectionConfidence": 0.95, "sha256": "…", "sizeBytes": 185, "lines": 9, "reused": false,
    "riskScore": 82, "riskLevel": "Critical",
    "findings": [{
      "ruleId": "SDV-SH-001", "category": "Security", "severity": "Critical", "line": 3, "column": 1,
      "title": "Script distant exécuté directement (curl | sh)",
      "fix": "Télécharger dans un fichier, vérifier le hash ou la signature, puis exécuter.",
      "snippet": "curl -fsSL https://example.org/install.sh | sudo bash"
    }]
  }]
}
```

Avec l'IA, chaque fichier analysé porte en plus un objet `ai`, et le rapport les champs `aiProvider` et `aiModel` :

```json
"ai": {
  "summary": "Sauvegarde le dossier personnel dans une archive datée…",
  "risk": "High", "truncated": false,
  "findings": [{ "category": "Bug", "severity": "Medium", "line": 9, "title": "…", "explanation": "…", "fix": "…" }],
  "reviews": [{ "ruleId": "SDV-SH-004", "line": 4, "verdict": "Confirmed", "explanation": "…" }]
}
```

Les identifiants, familles et gravités sont stables (anglais) ; `title` et `fix` suivent la langue choisie. Les caractères `<`, `>`, `&`, `'` et `+` sont échappés (`\u003C`…) pour que le JSON puisse être inclus sans risque dans une page HTML.

Pour une entrée d'archive, `path` a la forme `archive.zip!/dossier/script.ps1` (et `a.zip!/b.tgz!/…` en cas d'imbrication).
