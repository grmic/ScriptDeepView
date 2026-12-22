# Localisation

## Principe

Les textes de l'interface sont dans `src/ScriptDeepView.Core/Localization/`. Les titres et corrections des règles sont dans les fichiers de règles YAML (`title.fr`, `title.en`…, voir [regles-yaml.md](regles-yaml.md#langues)).

| Fichier | Langue |
|---|---|
| `Strings.resx` | Français : langue **neutre** (repli par défaut) |
| `Strings.en.resx` | Anglais |

Le code y accède via `Strings.Get("clé")`, `Strings.Format("clé", args)` et `Strings.ForEnum(valeur)`. Aucun texte d'interface n'est écrit en dur dans le code.

Familles de clés :

| Préfixe | Contenu |
|---|---|
| `Cli.*` | Commandes, options, messages de la CLI |
| `Enum.<Type>.<Valeur>` | Libellés des gravités, familles, statuts, langages |
| `Issue.*` | Avertissements de scan |
| `Report.*` | Rapports HTML et SARIF |

### Application de bureau

Les textes des écrans sont dans `src/ScriptDeepView.Desktop/Localization/UiStrings.resx` (français, neutre) et `UiStrings.en.resx`. Le XAML les utilise par `{loc:Tr Clé}`, le code par `Loc.Get` et `Loc.Format`. La langue suit le réglage de l'écran **Paramètres** (sinon celle du système) et s'applique au prochain démarrage. Les tests vérifient la complétude des deux langues, les paramètres `{n}` et que chaque clé utilisée dans le XAML ou le code existe.

La base ne stocke que des identifiants (règle, gravité…) : changer de langue ne demande aucune réanalyse.

## Choix de la langue

Ligne de commande :

1. option `--lang fr|en` ;
2. sinon variable d'environnement `SDV_LANG` (`en`, `en_US.UTF-8`… seule la langue est retenue) ;
3. sinon **français**.

## Ajouter une langue (exemple : allemand)

1. Copier `Strings.en.resx` en `Strings.de.resx` et traduire chaque `<value>` (ne pas modifier les attributs `name`, conserver les `{0}`, `{1}`…).
2. Dans `src/ScriptDeepView.Core/ScriptDeepView.Core.csproj`, ajouter :
   ```xml
   <EmbeddedResource Update="Localization\Strings.de.resx" LogicalName="ScriptDeepView.Core.Localization.Strings.de.resources" />
   ```
3. Ajouter `"de"` à `Strings.SupportedCultures` et à `SatelliteResourceLanguages` dans `Directory.Build.props`.
4. Ajouter `title.de` et `fix.de` aux règles des fichiers `rules/*.yaml` (sinon le français est affiché pour ces règles).
5. Pour l'application de bureau : copier `UiStrings.en.resx` en `UiStrings.de.resx`, le déclarer de la même façon dans `ScriptDeepView.Desktop.csproj`, et ajouter « Deutsch » aux choix de `SettingsViewModel` et à `AppSettings.Normalize`.
6. Étendre `LocalizationTests` et `DesktopTests` (complétude des clés et des paramètres) à la nouvelle langue.

Les tests vérifient que chaque clé française existe en anglais (et inversement), que les paramètres `{n}` correspondent, et que chaque règle livrée a un titre et une correction en français et en anglais.

## Prompts IA

Les consignes envoyées au modèle sont localisées (clés `Ai.Prompt.*` et `Ai.Lang.*`), et `Ai.Prompt.Language` indique au modèle la langue de rédaction (« français », « English »). La description du script est donc écrite dans la langue de l'interface. La langue fait partie de la clé de réutilisation des analyses IA : passer en anglais déclenche une nouvelle analyse, puis la réutilise. Modifier un prompt de façon notable doit s'accompagner d'un changement de `ScriptPromptBuilder.PromptVersion`.
