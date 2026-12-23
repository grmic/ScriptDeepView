# Apprentissage des langages

Quand ScriptDeepView ne reconnaît pas le langage d'un script (ou se trompe), vous pouvez lui indiquer la bonne réponse. Il s'en souvient et l'applique aux scans suivants. Il n'y a **pas de réentraînement de modèle** : c'est un apprentissage par l'exemple, simple, explicable et réversible.

## Utilisation

```bash
sdv scan ~/outils
#  …
#  2 script(s) non reconnu(s) : voir « sdv lang unknown », puis « sdv lang set » pour indiquer leur langage.

sdv lang unknown                 # scripts non reconnus du dernier scan (--scan <id> pour un autre)
sdv lang set ~/outils/deploy Ruby
#  Enregistré : /home/alice/outils/deploy → Ruby.
#  Appliqué aussi, aux prochains scans, par : interpréteur frob, contenus proches.

sdv lang list                    # corrections enregistrées
sdv lang remove 3                # retirer une correction
```

Langages acceptés : PowerShell, Bash, Sh, Zsh, Fish, Csh, Python, JavaScript, TypeScript, Batch, VBScript, Perl, Ruby, Php, Lua, AppleScript, AutoIt, AutoHotkey, Tcl, Awk, Sed, Groovy, R, CSharp, C, Cpp, Rust, Basic, Pascal, AsmX86, AsmZ80, Asm68000, Logo.

Un **script non reconnu** est un fichier texte qui commence par un shebang (`#!…`) dont l'interpréteur est inconnu et dont le contenu ne ressemble à aucun langage. Les autres fichiers texte sans extension (README, LICENSE…) restent ignorés. `sdv lang set` accepte cependant n'importe quel fichier texte, par exemple un script mal reconnu.

## Ce qui est enregistré

Dans la table `LanguageCorrections` de la base : le hash SHA-256, le chemin, l'extension, l'interpréteur du shebang (sans version), les 200 mots les plus caractéristiques du contenu (hors chaînes de caractères) et les 1 500 premiers caractères, **secrets masqués**.

## Comment les corrections sont utilisées

À chaque scan, après la détection intégrée (shebang, extension, contenu) :

1. **Même contenu** (même hash) : la correction s'applique toujours, même si la détection intégrée avait répondu autre chose.
2. **Même extension**, puis **même interpréteur** : appliqué si toutes les corrections concernées donnent le même langage. Une extension apprise est aussi ajoutée à la découverte (un fichier `.psx` corrigé en PowerShell fait examiner tous les `.psx`).
3. **Contenu proche** : indice de Jaccard d'au moins 0,45 entre les mots caractéristiques.

Les règles 2 et 3 ne contredisent jamais une extension ou un shebang connus : corriger un `.py` particulier ne change pas tous les `.py`. Le fichier est marqué `DetectionMethod = Learned`, et l'analyse statique utilise les règles du langage appris.

## Avec l'IA

Avec `--ai`, un script encore non reconnu est soumis au modèle avec les **trois corrections les plus proches** comme exemples. Le modèle doit répondre Unknown si le shebang nomme un interpréteur étranger aux langages proposés. Une réponse n'est retenue qu'avec une confiance d'au moins 0,75 (`DetectionMethod = Ai`), et le fichier reste listé par `sdv lang unknown` comme **à confirmer**.

Les réponses de l'IA ne sont **jamais enregistrées comme exemples** : seul l'utilisateur enseigne, pour qu'une erreur du modèle ne se renforce pas d'elle-même. Pour valider une réponse de l'IA, utilisez `sdv lang set`.

## Évolutions prévues

- Exporter les corrections fréquentes (extension, interpréteur) en règles de détection YAML, partageables entre machines.
- Corriger depuis l'interface graphique (étape 3).
