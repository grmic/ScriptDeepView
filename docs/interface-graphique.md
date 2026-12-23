# Application de bureau

L'application **ScriptDeepView** (Avalonia, Windows, macOS Apple Silicon, Linux) offre tout ce que fait la ligne de commande, avec des écrans en français (anglais disponible). Elle utilise la **même base SQLite** que `sdv` : un scan lancé d'un côté apparaît de l'autre.

## Lancer l'application

Depuis les sources :

```bash
dotnet run --project src/ScriptDeepView.Desktop -c Release
```

Exécutable autonome :

```bash
# macOS Apple Silicon : application ScriptDeepView.app dans dist/macos
build/macos-app.sh

# Windows x64 et Linux x64 : dossier avec l'exécutable ScriptDeepView(.exe)
dotnet publish src/ScriptDeepView.Desktop -c Release -r win-x64   --self-contained -o dist/desktop-win-x64
dotnet publish src/ScriptDeepView.Desktop -c Release -r linux-x64 --self-contained -o dist/desktop-linux-x64
```

L'application macOS n'est pas signée par un développeur Apple : elle est signée localement (« ad hoc ») par le script. Si macOS la bloque après un téléchargement, faites un clic droit puis **Ouvrir**.

## Écrans

### Scanner

![Écran Scanner](images/1-scanner.png)

- **Emplacements** : ajoutez des dossiers ou des fichiers (boutons, ou glisser-déposer sur la fenêtre). Chaque emplacement a sa **profondeur** : « Tous les sous-dossiers », ou une profondeur de 0 (le dossier seul), 1 (ses sous-dossiers directs), etc.
- **Options** : exploration des archives et profondeur d'imbrication, taille maximale, fichiers sans extension, dossiers ignorés par défaut (`.git`, `node_modules`…), dossiers et motifs supplémentaires à ignorer, réanalyse complète, analyse par l'IA locale.
- **Lancer le scan** : l'avancement s'affiche (fichiers, constats, fichiers repris sans réanalyse, script en cours). **Annuler** arrête le scan ; les fichiers déjà analysés restent enregistrés. À la fin, l'écran **Résultats** s'ouvre.

- **Terminal** : sous l'avancement, un terminal intégré affiche le déroulement du scan comme la ligne de commande : la commande `sdv scan` équivalente, chaque fichier analysé (et ceux décrits par l'IA), puis les constats par fichier et le bilan, en couleur selon la gravité. **Copier** place tout le texte dans le presse-papiers ; **Effacer** le vide. Les secrets y sont masqués comme partout ailleurs.

![Terminal intégré](images/8-terminal.png)

Les emplacements et les options sont mémorisés d'une session à l'autre.

### Résultats

![Écran Résultats](images/2-resultats.png)

- Synthèse du scan : nombre de fichiers et de constats des règles par gravité (ceux de l'IA sont comptés à part, au-dessus du tableau), fournisseur et modèle d'IA utilisés.
- **Filtres** : texte (chemin, règle, titre, extrait), gravité minimale, famille (sécurité, bug, performance), langage, constats proposés par l'IA, constats écartés (faux positifs et règles ignorées, masqués par défaut). Si aucun constat ne correspond, un message indique combien de scripts correspondent et **Afficher les scripts** ouvre leur onglet. Les colonnes se trient d'un clic.
- **Détail** du constat sélectionné : chemin complet, règle, extrait, correction proposée, avis de l'IA sur ce constat, **description de la fonction du script** par l'IA, et **extrait du fichier** autour de la ligne concernée (secrets masqués). Le fichier est relu sur le disque pour l'extrait : un avertissement s'affiche s'il a changé depuis le scan.
- **Statut et commentaire** : « À vérifier », « Positif » ou « Faux positif », avec un commentaire libre, enregistrés automatiquement. Ils sont conservés d'un scan à l'autre tant que le code concerné ne change pas ([détails](stockage.md#statuts-et-commentaires)). Un faux positif reste affiché jusqu'au prochain filtre, pour pouvoir le commenter.
- **Risque** : l'onglet **Scripts** donne à chaque script un score de 0 à 100 et met les plus risqués en tête ([calcul](rapports.md#score-de-risque)). Il suit vos avis immédiatement. **Voir ses constats** affiche ceux du script sélectionné.
- **Faux positif ? (IA)** : l'IA, qui s'appuie sur vos avis précédents, juge le constat douteux. Il reste affiché et compté : confirmez avec « Faux positif » ou « Positif » ([détails](ia-locale.md#apprendre-de-vos-avis)).
- **Signature** : pour un script PowerShell, l'onglet **Scripts** et le détail d'un constat indiquent s'il est signé, par qui, et si la signature tient toujours ([états possibles](signatures.md)).
- **Ignorer la règle…** : n'applique plus la règle du constat dans ce fichier, dans un de ses dossiers (sous-dossiers compris) ou dans une archive. Le motif est obligatoire. Rien n'est effacé : l'écran **Règles**, onglet **Règles ignorées**, permet de revenir en arrière sans nouveau scan. Un constat de l'IA ne vient pas d'une règle : marquez-le « faux positif ».
- **Proposer une correction…** ouvre la fenêtre de [correction](#correction-proposée).
- **Sélection** : cochez des constats un par un dans l'onglet **Constats**, ou des scripts entiers dans l'onglet **Scripts**, qui liste aussi ceux sans constat. **Analyser sans IA** ou **Analyser avec IA** réanalyse en entier les scripts concernés dans un nouveau scan ; le scan complet n'est pas modifié et un bouton permet d'y revenir.
- **Effacer** : les scripts cochés, ce scan ou tous les scans, après confirmation. Les fichiers de scripts ne sont jamais touchés.
- **En discuter…** (détail d'un constat) ou **Discuter du script sélectionné…** (onglet **Scripts**) ouvre une [discussion](#discussion) avec l'IA locale. Une première question est proposée, à envoyer telle quelle ou à modifier : elle porte sur le constat, ou sur le script entier (rôle, risques, priorité).
- **Corriger le langage…** envoie le fichier vers l'écran **Langages**.
- **Exporter** : HTML, JSON ou SARIF, pour tout le scan ou pour les constats et scripts cochés ; le nom proposé contient la date et l'heure ([rapports](rapports.md)).

![Onglet Scripts](images/2b-scripts.png)

L'application **n'ouvre jamais** un script avec le programme associé du système : sous Windows ou macOS, cela pourrait l'exécuter. Seuls l'extrait affiché et la copie du chemin sont proposés.

### Correction proposée

![Fenêtre de correction](images/14-correction.png)

Depuis un constat, l'IA locale réécrit le passage concerné. Le code **avant** et **après** s'affiche côte à côte, avec une explication. **Votre fichier n'est jamais modifié** : copiez le code si vous le gardez, après l'avoir relu et testé. **Autre proposition** relance la demande.

L'application passe ensuite le code proposé dans les règles statiques, sans l'exécuter, et indique si la règle signale encore le passage ou si un nouveau constat apparaît. Ce contrôle ne prouve pas que le code fonctionne. Fonctionnement et limites : [correction proposée](ia-locale.md#correction-proposée).

### Discussion

![Fenêtre de discussion](images/11-discussion.png)

Une fenêtre par script pour interroger le modèle local : fonctionnement du script, constats, sécurité, correction, bonnes pratiques, référentiels de sécurité. Depuis un constat, une première question est proposée ; vous pouvez la modifier avant de l'envoyer. **Entrée** envoie, **Maj+Entrée** ajoute une ligne, **Arrêter** interrompt la réponse.

- **Conserver les discussions de ce script** : décoché au départ, rien n'est enregistré. Coché, la discussion en cours et les suivantes sur ce script vont dans la base ; la liste permet de les relire, de les poursuivre et de les effacer. **Exporter…** produit un fichier Markdown.
- Un avertissement s'affiche si le script a changé depuis l'analyse ou depuis le début de la discussion. L'IA lit toujours la version actuelle.
- Pendant un scan, les questions sont refusées : le modèle ne sert qu'à une tâche à la fois.

Fonctionnement et limites : [discuter d'un script](ia-locale.md#discuter-dun-script).

### Historique

![Écran Historique](images/3-historique.png)

Liste des scans enregistrés (date, état, fichiers, constats, IA, emplacements). Double-clic ou **Ouvrir** pour afficher un scan, **Supprimer** pour l'effacer, **Tout effacer…** pour vider l'historique (après confirmation).

**Comparer deux scans** : choisissez la référence (le plus ancien) et le scan comparé. Le bilan donne les constats nouveaux, corrigés et inchangés, et les fichiers ajoutés, supprimés ou modifiés ; la liste détaille les constats nouveaux et corrigés.

### Règles

![Écran Règles](images/4-regles.png)

Les 117 règles livrées et vos règles personnelles, filtrables par texte, famille et langage. **Décochez** une règle pour l'ignorer aux prochains scans (ou utilisez « Désactiver les règles affichées » après un filtre). Le bas de l'écran gère le dossier de règles personnelles et des dossiers ou fichiers de règles d'équipe ; les erreurs de chargement des fichiers YAML y sont listées. Une règle invalide n'empêche pas les scans : les règles livrées restent appliquées. Format : [écrire des règles](regles-yaml.md).

L'onglet **Règles ignorées** liste les règles que vous ignorez dans un fichier ou un dossier, avec leur motif. **Appliquer de nouveau la règle** fait réapparaître ses constats.

![Règles ignorées](images/4b-regles-ignorees.png)

### IA locale

![Écran IA locale](images/5-ia.png)

- **Cette machine** : mémoire, cœurs, accélération (Metal, GPU NVIDIA ou processeur) et **modèle recommandé**.
- **Conseil Ollama** (Mac seulement) : si Ollama est installé et plus rapide que le moteur intégré d'après vos mesures, l'écran l'indique avec le gain et propose de le choisir. Sans mesure des deux avec le même modèle, il propose de les comparer.
- **Réglages** : utilisation de l'IA lors des scans, fournisseur (automatique, moteur intégré, Ollama, LM Studio), modèle (automatique = le modèle recommandé s'il est installé), adresse du service, limites. Une **adresse distante** demande une confirmation explicite : le contenu des scripts quitterait alors la machine.
- **Fournisseurs** : « Tester les fournisseurs » indique lesquels répondent et combien de modèles ils proposent.
- **Modèles pour le moteur intégré** : téléchargement après confirmation (taille, source Hugging Face, dossier), avec avancement et annulation ; l'empreinte SHA-256 est vérifiée. **Changer de dossier…** choisit où ils sont rangés et propose d'y déplacer ceux déjà téléchargés ([détails](ia-locale.md#changer-le-dossier-des-modèles)). Pour Ollama, le nom à utiliser avec `ollama pull` est indiqué.

Détails sur les fournisseurs et les modèles : [IA locale](ia-locale.md).

### Performances

![Écran Performances](images/10-performances.png)

Vitesse de l'IA en tokens par seconde : nombre de mesures, moyenne et meilleure valeur par modèle et par matériel, puis toutes les mesures. Pendant un scan, la vitesse s'affiche aussi à côté du moteur utilisé.

### Langages

![Écran Langages](images/6-langages.png)

Scripts du dernier scan dont le langage n'a pas été reconnu, ou seulement supposé par l'IA. Choisissez le bon langage puis **Enregistrer** : il est reconnu dès le scan suivant (même contenu, même extension, même interpréteur ou contenu proche). La liste « Langages appris » permet d'oublier une correction. Seul l'utilisateur enseigne : les suppositions de l'IA ne sont jamais enregistrées comme exemples ([apprentissage](apprentissage-langages.md)).

### Fichier

![Écran Fichier](images/12-fichier.png)

- **Sauvegarde** : toute la base dans un seul fichier, même pendant l'utilisation. Elle peut être **chiffrée** par un mot de passe (fichier `.sdvbak`). Le mot de passe n'est enregistré nulle part : perdu, la sauvegarde est irrécupérable.
- **Charger** : le fichier est contrôlé sur une copie, puis l'application montre son contenu et demande confirmation. La base actuelle est sauvegardée avant d'être remplacée. Une base chiffrée demande son mot de passe.
- **Déplacer la base** : copie, vérification, bascule, puis suppression de l'ancienne. En cas d'échec, rien ne change.
- **Utiliser un autre dossier** : se sert de la base `scans.db` de ce dossier, après les mêmes contrôles, ou en crée une nouvelle. L'ancienne reste à sa place.

Charger, déplacer et changer de dossier demandent qu'aucun scan ne soit en cours et que les fenêtres de discussion soient fermées. Un dossier réseau ou synchronisé (OneDrive, kDrive, Dropbox…) est signalé : il convient aux sauvegardes, pas à la base en service. Détails : [stockage](stockage.md#sauvegarde-et-chargement).

### Paramètres

![Écran Paramètres](images/7-parametres.png)

Langue de l'interface (langue du système, français ou anglais ; appliquée au prochain démarrage), lecture des scripts par l'IA (**contexte du modèle** et **analyse des longs scripts par parties**, [détails](ia-locale.md#contexte-et-longs-scripts)), **tolérance aux questions hors sujet** et effacement de toutes les discussions, et emplacements des données : base des scans, fichier de réglages, modèles d'IA, règles personnelles.

## Menu Aide

**Aide › À propos de ScriptDeepView** (sur Mac : menu **ScriptDeepView › À propos de ScriptDeepView**) affiche la version du logiciel, l'auteur (MicG) et l'environnement d'exécution. Sous macOS, le menu est dans la barre de menus du système ; sous Windows et Linux, en haut de la fenêtre.

![À propos](images/9-a-propos.png)

**Aide › Rechercher une mise à jour** interroge GitHub, seulement à ce moment-là. Si une version plus récente existe, la fenêtre montre ses nouveautés et propose le fichier adapté au système. Le téléchargement est comparé à l'empreinte SHA-256 publiée avec la release, et supprimé s'il est différent. L'installation reste manuelle : fermez l'application et remplacez l'ancienne version ; la base et les réglages sont conservés.

**Aide › Quitter ScriptDeepView** ferme l'application, sur les trois systèmes. Un commentaire en cours de saisie est enregistré.

## Réglages

Tous les réglages de l'application sont dans `settings.json`, dans le dossier de données de l'utilisateur (`%LOCALAPPDATA%\ScriptDeepView`, `~/.local/share/ScriptDeepView` ou `~/Library/Application Support/ScriptDeepView`). Le fichier est relu avec prudence : s'il est illisible, trop gros (plus de 1 Mo) ou contient des valeurs hors limites, les valeurs par défaut s'appliquent. Si le JSON contient une erreur, le fichier est d'abord copié en `settings.json.invalid` et l'écran **Fichier** le signale.

La section `database` concerne la base ; modifiez-la quand l'application est fermée :

```json
"database": {
  "path": "D:\\Donnees\\scans.db",
  "minPasswordLength": 10
}
```

- `path` : fichier de la base, chemin complet (sous Windows, doublez les barres obliques inverses). Absent : emplacement d'origine. La commande `sdv` le suit aussi.
- `minPasswordLength` : longueur minimale du mot de passe d'une sauvegarde, de 8 à 128 (10 par défaut).

Les règles désactivées dans l'application ne concernent que l'application, contrairement aux règles ignorées dans un fichier ou un dossier, enregistrées dans la base ; la ligne de commande garde ses options (`--disable-rule`).

## Architecture

```text
src/ScriptDeepView.Desktop
  Views/        Fenêtre et écrans (XAML Avalonia, liaisons compilées)
  ViewModels/   Vues-modèles (CommunityToolkit.Mvvm), sans dépendance à Avalonia sauf deux convertisseurs de couleur
  Services/     AppEnvironment (chemins, réglages, base), IDialogService (sélecteurs de fichiers, confirmation, presse-papiers)
  Localization/ UiStrings.resx (français), UiStrings.en.resx, extension XAML {loc:Tr Clé}
```

Toute la logique (préparation de l'IA, rapports, comparaison, réglages, aperçu) est dans `ScriptDeepView.Application`, pour qu'une future interface web la réutilise telle quelle. Les vues-modèles se testent sans fenêtre ; un test ouvre aussi la vraie fenêtre avec Avalonia Headless (rendu Skia) et parcourt tous les écrans. Avec `SDV_SCREENSHOTS=<dossier>`, ce test enregistre une capture de chaque écran :

```bash
SDV_SCREENSHOTS=/tmp/captures dotnet test -- --filter-class ScriptDeepView.Tests.HeadlessUiTests
```
