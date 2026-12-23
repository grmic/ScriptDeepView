# Rapports

Un scan enregistré peut être exporté dans trois formats, depuis l'application (écran **Résultats**, boutons **Exporter**) ou la ligne de commande (`sdv scan` ou `sdv show` avec `--json`, `--html`, `--sarif`). Les **secrets sont masqués** dans tous les formats : les extraits viennent de la base, où ils sont déjà masqués.

Dans l'application, **Sélection seulement** limite le rapport aux constats et aux scripts cochés ; le nombre de constats laissés de côté est indiqué. Les constats marqués « faux positif » et ceux des règles ignorées sont masqués, et leur nombre est indiqué ; pour les inclure, cochez **Afficher les constats écartés** ou ajoutez `--include-false-positives`. Le statut et le commentaire figurent dans les trois formats ; dans un fichier SARIF, un constat écarté mais inclus porte une entrée `suppressions`, avec le motif.

| Format | Usage | Contenu |
|---|---|---|
| HTML | Lecture, archivage, envoi par courriel | Synthèse par gravité et par langage, détail par fichier (les plus risqués d'abord), description et constats de l'IA |
| JSON | Traitement automatique, tableaux de bord | Toutes les données du rapport ([format](utilisation-cli.md#format-json)) |
| SARIF 2.1.0 | Outils de sécurité : GitHub code scanning, Azure DevOps, VS Code (SARIF Viewer), DefectDojo… | Règles, résultats avec niveau, ligne, extrait, empreinte stable |

## Score de risque

Chaque script reçoit un score de 0 à 100, pour savoir par où commencer. La gravité la plus haute fixe la tranche :

| Gravité la plus haute | Score |
|---|---|
| Critique | 75 à 100 |
| Élevée | 50 à 74 |
| Moyenne | 25 à 49 |
| Faible | 10 à 24 |
| Info | 1 à 9 |
| Aucun constat | 0 |

Les autres constats font monter le score dans sa tranche, sans en sortir : beaucoup de constats mineurs ne passent jamais devant un constat grave. Chaque cran de gravité en dessous compte quatre fois moins.

- Un constat marqué « positif » compte double.
- Les faux positifs et les règles ignorées ne comptent pas.
- Un constat de l'IA compte un cran de gravité en dessous tant que vous ne l'avez pas marqué « positif ».
- L'avis de l'IA sur une règle ne change pas le score : un script piégé ne peut pas le faire baisser.

Le score porte sur tous les constats du script, quels que soient les filtres du rapport. Il figure dans la console, le HTML, le JSON (`riskScore`, `riskLevel`) et le SARIF (propriété `scriptRiskScore`). C'est un ordre de priorité, pas une mesure de dangerosité : un score de 0 signifie qu'aucun constat n'a été retenu, pas que le script est sûr.

## Signature

Pour un script PowerShell, le HTML et le JSON (`signature`) indiquent l'état de la [signature](signatures.md) au moment du scan.

## HTML

Un seul fichier, sans ressource externe, lisible hors ligne, en mode clair ou sombre selon le système. Le rapport est conçu pour être ouvert sans risque même si les scripts analysés sont malveillants :

- tout texte issu des scripts (chemins, extraits, réponses de l'IA) est **encodé** ;
- le fichier ne contient **aucun script** et déclare une politique de sécurité (`Content-Security-Policy: default-src 'none'`) qui interdit scripts, formulaires et chargements externes ;
- les classes CSS ne prennent que des valeurs connues (jamais un texte du rapport).

Les tests de sécurité vérifient qu'un chemin ou un extrait contenant `<script>` ou `<img onerror=…>` reste du texte.

## SARIF

- `tool.driver.rules` : une entrée par règle citée, avec son titre, sa correction, son niveau par défaut et, pour la sécurité, une propriété `security-severity` (Critique 9,5 ; Élevée 8,0 ; Moyenne 5,5 ; Faible 3,0) utilisée par GitHub pour classer les alertes.
- Niveaux : Critique et Élevée → `error`, Moyenne → `warning`, Faible et Info → `note`.
- Chemins : URI `file://` absolues ; avec `--sarif-base <dossier>`, chemins **relatifs** à ce dossier (`uriBaseId: SRCROOT`), comme l'attend GitHub code scanning.
- Entrée d'archive (`outils.zip!/bin/setup.sh`) : la localisation pointe sur l'archive ; le chemin interne et la ligne sont donnés en propriétés (`archiveEntry`, `archiveEntryLine`).
- Constats de l'IA : règle `SDV-AI`, propriété `source: "ai"`.
- `partialFingerprints` : empreinte du fichier, de la règle et de l'extrait, pour suivre un même constat d'une analyse à l'autre.

Exemple pour GitHub Actions :

```yaml
- run: sdv scan . --sarif sdv.sarif --sarif-base . -q
- uses: github/codeql-action/upload-sarif@v3
  with:
    sarif_file: sdv.sarif
```

(GitHub code scanning nécessite GitHub Advanced Security pour un dépôt privé.)

## Comparaison de deux scans

`sdv diff <ancien> <récent>` ou l'écran **Historique** comparent deux scans. Un constat est identifié par le fichier, la règle et l'extrait de code (sans les espaces de début et de fin) : il reste le même si des lignes ont été ajoutées au-dessus ; les doublons sont comptés. Le résultat donne les constats nouveaux, corrigés et inchangés, et les fichiers ajoutés, supprimés ou modifiés (empreinte SHA-256 différente).
