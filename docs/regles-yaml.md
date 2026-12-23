# Écrire des règles en YAML

Les règles à motifs sont décrites dans des fichiers YAML, et non dans le code C#. On peut ainsi ajouter, ajuster ou désactiver une règle sans recompiler.

- **Règles livrées** : dossier [`rules/`](../rules) du dépôt, un fichier par langage (`powershell.yaml`, `shell.yaml`…) et `secrets.yaml`. Elles sont intégrées à l'exécutable à la compilation, ce qui les rend non modifiables après installation.
- **Règles personnelles** : tout fichier `.yaml` ou `.yml` placé dans le dossier ci-dessous est chargé automatiquement.

  | Système | Dossier |
  |---|---|
  | Windows | `%LOCALAPPDATA%\ScriptDeepView\rules` |
  | macOS | `~/Library/Application Support/ScriptDeepView/rules` |
  | Linux | `~/.local/share/ScriptDeepView/rules` |

- **Règles d'équipe ou d'entreprise** : `--rules <dossier|fichier>` (répétable), par exemple un dossier partagé.

Les règles complexes, qui demandent plus qu'une expression régulière, restent en C#. Elles sont quand même déclarées dans le YAML (`type: builtin`), avec leurs métadonnées et leurs textes.

## Exemple

```yaml
version: 1

# Règles livrées à désactiver (facultatif).
disable: [SDV-JS-006]

rules:
  - id: ACME-PS-001                 # PREFIXE-GROUPE-NNN, majuscules ; unique
    category: security              # security | bug | performance
    severity: high                  # info | low | medium | high | critical
    languages: [PowerShell]         # facultatif ; absent = tous les langages
    pattern: '\bInvoke-AcmeAdmin\b.*-Force'
    exclude-line: '-WhatIf'         # facultatif : ignore la ligne si ce motif y figure aussi
    title:
      fr: 'Commande d''administration Acme forcée'
      en: 'Forced Acme admin command'
    fix:
      fr: 'Retirer -Force et confirmer l''action.'
      en: 'Remove -Force and confirm the action.'
```

Vérifier un fichier sans rien scanner :

```bash
sdv rules --validate ./mes-regles/
```

## Propriétés

| Propriété | Obligatoire | Description |
|---|---|---|
| `id` | oui | Identifiant unique : 2 à 5 segments en majuscules et chiffres séparés par des tirets (`SDV-PY-001`, `ACME-SEC-12`). Une règle personnelle ne peut pas reprendre l'identifiant d'une règle livrée : désactivez l'originale (`disable`) et créez-en une autre. |
| `category` | oui | `security`, `bug` ou `performance`. |
| `severity` | oui | `info`, `low`, `medium`, `high` ou `critical`. |
| `languages` | non | Liste parmi `PowerShell`, `Bash`, `Sh`, `Zsh`, `Python`, `JavaScript`, `TypeScript`, `Batch`, `VBScript`, `Perl`, `Ruby`, `Php`, `Lua`, `AppleScript`, `AutoIt`, `AutoHotkey`, `Fish`, `Csh`, `Tcl`, `Awk`, `Sed`, `Groovy`, `R`, `CSharp`, `C`, `Cpp`, `Rust`, `Basic`, `Pascal`, `AsmX86`, `AsmZ80`, `Asm68000`, `Logo`. Absent = tous. |
| `type` | non | `regex` (défaut), `missing` ou `builtin`. |
| `pattern` | `regex`, `missing` | Expression régulière .NET. Pour `regex` : évaluée sur chaque ligne. Pour `missing` : la règle se déclenche si le motif est **absent** du fichier. |
| `ignore-case` | non | Ignore la casse (`false` par défaut ; on peut aussi écrire `(?i)` dans le motif). |
| `exclude-line` | non | Annule le constat si ce motif figure aussi sur la ligne. |
| `skip-if-file` | non | N'applique pas la règle si le fichier contient ce motif (ex. `set -e`). |
| `require-file` | non | N'applique la règle que si le fichier contient ce motif. |
| `include-comments` | non | Analyse aussi les lignes de commentaire (utile pour les secrets). |
| `once` | non | Un seul constat par fichier, même si le motif s'y répète (défaut qui concerne le programme entier). |
| `secret` | non | Le motif détecte un secret. La valeur capturée par le groupe `(?<secret>…)` est masquée, et le motif sert aussi à masquer les extraits de **toutes** les règles. |
| `min-lines` | `missing` | Nombre minimal de lignes non vides pour que la règle s'applique (défaut 5). |
| `implementation` | `builtin` | Nom de la logique C# : `powershell-array-append`, `powershell-signature`, `high-entropy-string`, `basic-missing-line`, `basic-name-collision`, `assembly-tail-call`, `logo-endless-recursion`. |
| `enabled` | non | `false` pour garder une règle dans le fichier sans l'appliquer. |
| `title` | oui | Texte du constat par langue (`fr`, `en`, `de`…). |
| `fix` | non | Correction proposée par langue. |

Au niveau du fichier : `version: 1` (obligatoire), `rules` (liste) et `disable` (liste d'identifiants à désactiver).

## Conseils pour les motifs

- Préférez les guillemets simples en YAML : seul `'` doit être doublé (`''`), les `\` restent tels quels.
- Les lignes de commentaire sont ignorées, sauf avec `include-comments: true`. Les commentaires de bloc (`<# #>`, `/* */`, `"""`) ne sont pas reconnus.
- Chaque évaluation est limitée à 250 ms et les lignes sont tronquées à 4 000 caractères. Le délai compte le temps écoulé : une évaluation interrompue est recommencée, car la machine a pu être seulement chargée. Après trois essais, la ligne est abandonnée et le scan affiche « Contrôle incomplet » avec la règle et la ligne ; après trois abandons, la règle s'arrête pour ce fichier. Évitez donc les quantificateurs imbriqués comme `(a+)+`.
- Ajoutez un exemple positif et, si possible, un exemple négatif dans `tests/ScriptDeepView.Tests/RuleTests.cs` pour les règles livrées.

## Langues

`title` et `fix` sont choisis dans la langue de l'interface. S'il manque une traduction, le français est utilisé, puis l'anglais. Pour une règle livrée, le français et l'anglais sont obligatoires (vérifié par les tests).

## Sécurité du chargement

Un fichier de règles peut venir d'un partage d'équipe : il est traité avec prudence.

| Protection | Détail |
|---|---|
| Schéma strict | Toute propriété inconnue, toute clé dupliquée, toute valeur hors liste est une erreur. Le scan ne démarre pas si un fichier est invalide. |
| Aucun type arbitraire | Le YAML est lu dans un modèle fixe ; les balises de type (`!System.Diagnostics.Process`) sont refusées. |
| Pas d'alias YAML | `&ancre` et `*alias` sont refusés, ce qui empêche l'expansion exponentielle (« billion laughs »). |
| Taille bornée | 1 Mo par fichier, 2 000 règles par fichier, 4 000 caractères par motif. |
| Expressions régulières | Compilées au chargement (erreur claire si invalides), délai maximal de 250 ms par évaluation, trois essais. |
| Pas d'exécution | Une règle ne peut que décrire un motif ; elle ne lance aucune commande et ne charge aucun code. |
| Traçabilité | La version de l'ensemble de règles (empreinte des motifs) est enregistrée avec chaque scan ; `sdv rules` indique le fichier d'origine des règles personnelles. |
