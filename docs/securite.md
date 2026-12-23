# Sécurité et tests de sécurité

ScriptDeepView lit des fichiers potentiellement malveillants. Son propre code est donc conçu et testé en partant du principe que **tout script et toute archive analysés sont hostiles**.

## Modèle de menace

| Menace | Mesure | Test |
|---|---|---|
| Exécution du script analysé | Aucun interpréteur n'est jamais lancé ; le contenu n'est que lu. | `SecurityTests.Analysed_scripts_are_never_executed_or_modified` |
| Modification des fichiers analysés | Ouverture en lecture seule. | idem |
| Écriture hors dossier via une archive (zip slip) | Aucune extraction sur disque ; noms normalisés. | `ArchiveTests.Security_path_traversal_entries_are_normalised_and_never_written` |
| Bombe de décompression | Limites de taux, de volume total, de taille par entrée, d'entrées et de profondeur. | `ArchiveTests.Security_*` |
| Déni de service par expression régulière (ReDoS) | Délai maximal de 250 ms par évaluation, trois essais, puis abandon **signalé** ; après trois abandons, la règle s'arrête pour ce fichier. Lignes tronquées à 4 000 caractères, 25 constats maximum par règle et par fichier. | `SecurityTests.ReDoS_pathological_input_is_analysed_in_bounded_time`, `RuleTimeoutTests` |
| Injection de séquences de contrôle dans le terminal (ANSI, `\r`, caractères bidirectionnels) | Tout texte issu des fichiers (chemins, extraits, messages) est neutralisé avant affichage. | `SecurityTests.Terminal_control_sequences_from_scripts_are_neutralised` |
| Injection dans un rapport HTML ultérieur | JSON produit avec échappement des caractères HTML (`<`, `>`, `&`, `'`). | `SecurityTests.Json_report_escapes_html_sensitive_characters` |
| Script malveillant dans le rapport HTML (XSS) | Tout texte issu des scripts est encodé ; aucun script dans le rapport ; politique CSP `default-src 'none'` ; classes CSS limitées aux valeurs connues ([rapports](rapports.md#html)). | `ReportTests.Html_report_encodes_script_content_and_forbids_scripts`, `Html_report_ignores_unknown_severity_in_css_class` |
| Secret exporté en HTML, JSON ou SARIF | Exports construits depuis la base, où les extraits sont masqués. | `ReportTests.Secrets_are_masked_in_every_export_of_a_real_scan` |
| Exécution d'un script depuis l'application de bureau | L'application n'ouvre jamais un fichier avec le programme associé du système ; l'aperçu est un texte lu, secrets masqués, limité à 2 Mo, jamais extrait d'une archive. | `SettingsAndPreviewTests.Preview_*` |
| Fichier de réglages de l'application piégé ou corrompu | Taille bornée (1 Mo), profondeur JSON bornée, valeurs hors limites corrigées, fournisseur d'IA inconnu remplacé par « auto » ; valeurs par défaut en cas d'erreur. | `SettingsAndPreviewTests.Corrupt_settings_*`, `Oversized_settings_file_is_ignored`, `Out_of_range_values_are_normalized` |
| Base chargée piégée ou abîmée | Contrôles sur une copie : structure identique à celle de l'application (ni déclencheur, ni vue), intégrité, valeurs ; journal de retour arrière refusé ([détails](stockage.md#sauvegarde-et-chargement)). | `DatabaseFileTests.Security_altered_databases_are_refused`, `Security_other_files_and_damaged_databases_are_refused` |
| Sauvegarde chiffrée modifiée ou mot de passe faible | AES-256-GCM, PBKDF2 à 600 000 itérations, longueur minimale du mot de passe, itérations du fichier bornées. | `DatabaseFileTests.Security_encrypted_backup_detects_wrong_password_and_any_change` |
| Mise à jour falsifiée pendant le téléchargement | HTTPS et hôtes de GitHub seulement, redirections comprises ; SHA-256 comparé à `SHA256SUMS.txt` ; fichier jamais lancé. L'empreinte vient de la même release : elle ne protège pas d'un compte GitHub compromis. | `UpdateTests.*` |
| Envoi involontaire des scripts vers une IA distante depuis l'application | Case « adresse distante » soumise à une confirmation explicite ; refus par défaut. | `DesktopTests.Ai_screen_shows_recommendation_and_requires_confirmation_for_remote` |
| Injection SQL via un nom de fichier | EF Core n'utilise que des requêtes paramétrées. | `SecurityTests.Sql_injection_in_paths_is_stored_verbatim` |
| Fuite de secrets trouvés dans la base ou les rapports | Tout extrait, quelle que soit la règle, passe par le masqueur (motifs de secrets + entropie) avant stockage : au plus 4 caractères visibles (`Sup3****`). Extraits limités à 160 caractères. | `SecurityTests.Secrets_are_masked_in_stored_snippets`, `SecretsTests` |
| Fichier de règles YAML piégé | Schéma strict, alias et balises de type refusés, taille bornée, motifs compilés avec délai maximal ; le scan refuse de démarrer si un fichier est invalide ([détails](regles-yaml.md#sécurité-du-chargement)). | `RuleLoaderTests.Security_*` |
| Sortie du périmètre par lien symbolique | Liens symboliques et points d'analyse non suivis par défaut ; liens ignorés dans les archives. | `SecurityTests.Symlinks_are_not_followed_by_default`, `ArchiveTests.Security_symlink_entries_are_ignored` |
| Fichier binaire ou piégé | Fichiers contenant un octet nul écartés ; taille maximale. | `SecurityTests.Binary_content_is_rejected_by_decoder` |
| Fuite du contenu des scripts vers un service d'IA | Adresses de bouclage seulement, sauf `--ai-allow-remote` ; pas de redirection ; secrets masqués avant l'envoi ; nom de fichier sans chemin ([détails](ia-locale.md#sécurité)). | `AiSecurityTests.*endpoints*`, `Redirects_are_not_followed`, `Secrets_are_redacted_before_sending` |
| Injection de consignes dans le prompt par un script | Balise de données à identifiant aléatoire, neutralisée si elle apparaît dans le script ; consigne explicite au modèle. | `AiSecurityTests.Script_cannot_close_the_data_block_to_inject_instructions` |
| Script qui imite les marqueurs de conversation du modèle pour se faire passer pour les consignes | Marqueurs neutralisés dans tout contenu envoyé. | `ChatTests.Script_cannot_impersonate_the_system_or_the_user` |
| Discussion détournée par un script | Le modèle n'a aucun outil ; ses réponses sont affichées comme du texte, sans lien ni exécution. Rien n'est enregistré sans l'accord de l'utilisateur ; secrets masqués dans les questions. | `ChatTests.Nothing_is_saved_until_the_user_asks_*`, `Secrets_in_questions_*` |
| Réponse hostile du modèle | Taille, profondeur, nombre de constats et longueurs bornés ; valeurs inconnues écartées ; caractères de contrôle supprimés. | `AiSecurityTests.Hostile_model_output_is_bounded_and_sanitized` |
| Modèle téléchargé altéré | HTTPS, hôtes Hugging Face seulement à chaque redirection, SHA-256 vérifié, taille bornée, pas de fichier partiel laissé. | `AiSecurityTests.Download_*` |
| Exécutable détourné (`nvidia-smi`) | Chemin absolu du `PATH` seulement, arguments fixes, délai. | `AiSecurityTests.Relative_path_entries_are_ignored_when_looking_for_nvidia_smi` |
| Signature falsifiée, abîmée ou copiée d'un autre script | Empreinte recalculée, signature et chaîne de certificats vérifiées, erreurs de lecture traitées comme « invalide ». Un éditeur inconnu n'est jamais annoncé « valide ». Taille du bloc bornée, aucun accès au réseau ([détails](signatures.md)). | `SignatureTests.*` |
| Nom d'éditeur trompeur (caractères de contrôle ou d'inversion) | Caractères retirés, longueur bornée ; la phrase affichée précise quand le nom n'est pas garanti. | `SignatureTests.Publisher_name_*` |
| Code caché dans un faux bloc de signature | Le bloc n'est retiré du texte envoyé à l'IA que s'il ne contient que de l'encodage et n'est suivi de rien. | `SignatureTests.Mention_of_the_marker_*` |
| Script qui imite un faux positif accepté | L'avis de l'IA ne masque aucun constat et ne baisse pas le score. | `ReviewLearningTests.*` |
| Dépendance vulnérable | Audit NuGet à chaque restauration (dépendances transitives incluses, tout niveau) ; vérification `--vulnerable` en CI. | CI |

### Limites connues

- La révocation des certificats n'est pas contrôlée ([signatures](signatures.md#limites)).
- Un secret d'un format inconnu, sans nom évocateur et de faible entropie (mot de passe court passé à une fonction maison, par exemple) peut ne pas être reconnu, donc ni signalé ni masqué.
- La base SQLite contient les chemins et extraits de code : protégez-la comme le code lui-même.
- Le masquage des secrets avant l'envoi à l'IA repose sur des motifs : un secret d'un format inconnu peut être transmis au modèle (local par défaut).
- Les réponses d'une discussion conservée sont enregistrées telles quelles.
- Un modèle peut se tromper ou être influencé par un script malveillant : ses constats sont des indications, jamais une preuve d'innocuité. Seuls les constats statiques décident du code de sortie.
- L'ouverture des formats 7z et rar repose sur SharpCompress ; un défaut de cette bibliothèque reste possible. Les archives restent désactivées par défaut.
- Avec `--archives`, le pire cas de mémoire est d'environ 512 Mo par fil d'analyse (voir [archives](archives.md)).

## Vérifications automatiques

| Outil | Configuration | Effet |
|---|---|---|
| Analyseurs .NET (CA) | `Directory.Build.props` : `AnalysisLevel=latest-recommended`, `AnalysisModeSecurity=All`, `TreatWarningsAsErrors=true` | Toute alerte de sécurité (CA2xxx, CA3xxx, CA5xxx) bloque la compilation. |
| Audit NuGet | `NuGetAudit=true`, `NuGetAuditMode=all`, `NuGetAuditLevel=low` | Une dépendance vulnérable, même transitive et de faible gravité, bloque la compilation. |
| Paquets vulnérables | `dotnet list package --vulnerable --include-transitive` dans `.github/workflows/ci.yml` | Échec de la CI si un paquet est signalé. |
| CodeQL | `.github/workflows/codeql.yml`, requêtes `security-extended`, code généré exclu | Analyse statique de sécurité à chaque PR et chaque semaine ; résultats en artefact SARIF, le job échoue s'il y en a (dépôt privé sans « code scanning »). |
| Tests de sécurité | `tests/ScriptDeepView.Tests/SecurityTests.cs`, `SecretsTests.cs`, `ArchiveTests.cs`, `AiSecurityTests.cs`, `DatabaseFileTests.cs`, `UpdateTests.cs`, `ReportTests.cs`, `SettingsAndPreviewTests.cs` et `RuleLoaderTests.cs` (`Security_*`) | Exécutés par `dotnet test` sur Windows, macOS et Linux. |

Pour lancer les vérifications localement :

```bash
dotnet build -c Release                                   # analyseurs + audit NuGet
dotnet test -c Release                                    # dont les tests de sécurité
dotnet list package --vulnerable --include-transitive     # dépendances
```

## Signaler une vulnérabilité

Merci de ne pas ouvrir de ticket public : utilisez la fonction « Report a vulnerability » (onglet *Security*) du dépôt GitHub.
