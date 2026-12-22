# Analyse des archives

Désactivée par défaut, elle s'active avec `--archives` (`ArchiveOptions.Enabled = true` côté code).

## Formats

zip, 7z, tar, gzip (`.gz`, `.tgz`), bzip2 (`.bz2`, `.tbz`, `.tbz2`), xz (`.xz`, `.txz`), rar, ainsi que les formats basés sur zip : `.jar`, `.nupkg`, `.whl`, `.vsix`.

Les archives imbriquées sont explorées (une archive dans une archive). Un `.tar.gz` compte pour deux niveaux : gzip, puis tar. Les entrées chiffrées sont signalées et ignorées (aucun mot de passe n'est demandé).

Un script trouvé dans une archive est désigné par un chemin virtuel : `C:\dépôt\outils.zip!/bin/install.ps1`, ou `paquet.zip!/vendor.tgz!/setup.sh`. Le hash, la détection du langage et les règles fonctionnent comme pour un fichier ordinaire ; un même script présent sur disque et dans une archive n'est analysé qu'une fois.

## Garde-fous

Une archive peut être conçue pour nuire à l'outil qui l'ouvre. ScriptDeepView applique les protections suivantes (`src/ScriptDeepView.Core/Archives/ArchiveOptions.cs`) :

| Risque | Protection | Valeur par défaut |
|---|---|---|
| Écriture hors du dossier cible (*path traversal*, « zip slip ») | **Aucune extraction sur disque** : tout est lu en mémoire. Les noms d'entrée sont normalisés pour l'affichage (`..`, `.`, racines et lettres de lecteur supprimés). | — |
| Bombe de décompression : taux | Lecture interrompue si le taux décompressé/compressé dépasse le seuil (au-delà de 1 Mo lu). | 200 |
| Bombe : volume total | Budget d'octets décompressés par archive de premier niveau, imbrications comprises. | 512 Mo |
| Taille annoncée falsifiée | La taille réellement lue est comptée ; l'en-tête n'est pas cru. | — |
| Archive imbriquée trop grosse | Limite de taille d'une archive interne chargée en mémoire. | 64 Mo |
| Script trop gros | Même limite que pour les fichiers (`--max-size`). | 5 Mo |
| Récursion (archive contenant elle-même, « quine ») | Profondeur maximale (`--archive-depth`). | 4 |
| Inondation d'entrées | Nombre maximal d'entrées par archive. | 10 000 |
| Liens symboliques dans l'archive | Ignorés. | — |
| Archive corrompue | Avertissement, le scan continue. | — |

Chaque limite atteinte produit un avertissement visible en fin de scan (« Taux de compression anormal (bombe possible) », etc.). Ces protections sont couvertes par les tests `Security_*` de `tests/ScriptDeepView.Tests/ArchiveTests.cs`.

## Mémoire

Chaque fil d'analyse traite une archive à la fois. Dans le pire cas, la mémoire utilisée par fil est de l'ordre du budget de décompression ; sur une machine modeste, réduisez le parallélisme (`--parallel 2`) lorsque vous scannez de grosses archives.
