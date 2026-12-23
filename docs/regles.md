# Règles d'analyse statique

Les règles sont décrites dans les fichiers YAML du dossier [`rules/`](../rules), un fichier par langage, plus un fichier dédié aux secrets. Leur format est détaillé dans [regles-yaml.md](regles-yaml.md). La commande `sdv rules` affiche la même liste dans la langue choisie, avec la version de l'ensemble de règles.

Les identifiants sont stables : un identifiant supprimé n'est jamais réutilisé. Gravités : Info < Faible < Moyenne < Élevée < Critique.

Colonne « Type » : *motif* = expression régulière ligne à ligne ; *absence* = signale l'absence d'un motif dans le fichier ; *C#* = logique particulière implémentée en C# ; *secret* = le motif sert aussi à masquer les secrets dans tous les extraits.

186 règles livrées.


## Secrets (tous langages)

Fichier : [`rules/secrets.yaml`](../rules/secrets.yaml)

| Identifiant | Famille | Gravité | Langages | Type | Constat | Correction proposée |
|---|---|---|---|---|---|---|
| `SDV-GEN-001` | Sécurité | Élevée | tous | motif · secret | Mot de passe ou secret en dur | Lire le secret depuis un coffre (SecretManagement, Keychain, variables d'environnement protégées). |
| `SDV-GEN-002` | Sécurité | Critique | tous | motif · secret | Clé d'accès AWS en dur | Révoquer la clé et utiliser un profil ou un rôle IAM. |
| `SDV-GEN-003` | Sécurité | Critique | tous | motif | Clé privée incluse dans le script | Retirer la clé, la révoquer et la stocker hors du code. |
| `SDV-GEN-004` | Sécurité | Élevée | tous | motif · secret | Jeton d'API en dur (GitHub, GitLab, Slack, OpenAI, Anthropic, Stripe, Google…) | Révoquer le jeton et le fournir par variable d'environnement ou coffre. |
| `SDV-GEN-007` | Sécurité | Élevée | tous | motif · secret | Mot de passe dans une chaîne de connexion | Utiliser l'authentification intégrée ou lire la chaîne de connexion depuis un coffre ou un fichier protégé. |
| `SDV-GEN-008` | Sécurité | Élevée | tous | motif · secret | Identifiants inclus dans une URL (utilisateur:motdepasse@) | Retirer les identifiants de l'URL et les fournir par un gestionnaire d'identifiants. |
| `SDV-GEN-009` | Sécurité | Moyenne | tous | motif · secret | Jeton JWT en dur | Ne pas stocker de jeton dans le script ; l'obtenir à l'exécution et le révoquer s'il a fuité. |
| `SDV-GEN-010` | Sécurité | Critique | tous | motif · secret | Clé de stockage Azure ou signature SAS en dur | Régénérer la clé, utiliser une identité managée ou une SAS à courte durée fournie à l'exécution. |
| `SDV-GEN-011` | Sécurité | Élevée | tous | motif · secret | Mot de passe passé en argument de commande | Les arguments sont visibles dans la liste des processus et l'historique : utiliser un fichier d'options protégé, une variable d'environnement ou une saisie interactive. |
| `SDV-GEN-012` | Sécurité | Moyenne | tous | C# | Chaîne à forte entropie (clé ou jeton probable) | Vérifier s'il s'agit d'un secret ; si oui, le révoquer et le sortir du script. |
| `SDV-GEN-013` | Sécurité | Élevée | Bash, Batch, Sh, Zsh | motif · secret | Secret en dur dans une variable d'environnement | Charger la valeur depuis un fichier protégé (chmod 600), un coffre ou le trousseau du système. |
| `SDV-GEN-016` | Sécurité | Élevée | Batch | motif · secret | Secret en dur dans une variable Batch (set "nom=valeur") | Demander la valeur à l'exécution (set /p) ou la lire depuis le Gestionnaire d'identifiants Windows. |
| `SDV-GEN-017` | Sécurité | Élevée | C, C#, C++, Rust | motif · secret | Secret en dur dans une constante (#define, tableau de caractères, &str) | Lire la valeur dans une variable d'environnement, un fichier protégé ou un coffre : elle reste lisible dans le programme compilé. |

## Tous langages

Fichier : [`rules/common.yaml`](../rules/common.yaml)

| Identifiant | Famille | Gravité | Langages | Type | Constat | Correction proposée |
|---|---|---|---|---|---|---|
| `SDV-GEN-005` | Sécurité | Moyenne | tous | motif | Longue chaîne Base64 (charge utile masquée possible) | Vérifier le contenu décodé ; éviter d'embarquer du code encodé. |
| `SDV-GEN-006` | Sécurité | Élevée | tous | motif | Commande PowerShell encodée (-EncodedCommand) | Écrire la commande en clair ; l'encodage sert souvent à masquer du code malveillant. |
| `SDV-GEN-014` | Sécurité | Critique | tous | motif | Outil de vol d'identifiants (LaZagne, Mimikatz, vidage de LSASS…) | Comportement typique d'un logiciel malveillant : ne pas exécuter le script et l'analyser dans un environnement isolé. |
| `SDV-GEN-015` | Sécurité | Élevée | tous | motif | Effacement de traces (historique Exécuter, journaux d'événements, clichés instantanés…) | Un script légitime efface rarement l'historique ou les journaux : vérifier sa finalité avant de l'exécuter. |

## PowerShell

Fichier : [`rules/powershell.yaml`](../rules/powershell.yaml)

| Identifiant | Famille | Gravité | Langages | Type | Constat | Correction proposée |
|---|---|---|---|---|---|---|
| `SDV-PS-001` | Sécurité | Élevée | PowerShell | motif | Exécution dynamique avec Invoke-Expression | Appeler directement la commande ou utiliser & avec des arguments séparés. |
| `SDV-PS-002` | Sécurité | Critique | Batch, PowerShell, VBScript | motif | Téléchargement puis exécution de code distant | Télécharger dans un fichier, vérifier la signature ou le hash, puis exécuter. |
| `SDV-PS-003` | Sécurité | Moyenne | Batch, PowerShell | motif | Contournement de la stratégie d'exécution | Signer les scripts et conserver la stratégie AllSigned ou RemoteSigned. |
| `SDV-PS-004` | Sécurité | Critique | Batch, PowerShell | motif | Désactivation ou exclusion de Microsoft Defender | Ne pas désactiver l'antivirus depuis un script ; gérer les exclusions par stratégie centrale. |
| `SDV-PS-005` | Sécurité | Moyenne | PowerShell | motif | SecureString créée depuis du texte en clair | Utiliser Get-Credential ou le module SecretManagement. |
| `SDV-PS-006` | Sécurité | Élevée | PowerShell | motif | Validation des certificats TLS désactivée | Conserver la validation ; installer le certificat racine si nécessaire. |
| `SDV-PS-007` | Bug | Faible | PowerShell | motif | $null à droite d'une comparaison | Écrire $null -eq $variable : avec un tableau, la forme inverse filtre au lieu de comparer. |
| `SDV-PS-008` | Bug | Moyenne | PowerShell | motif | Bloc catch vide | Journaliser l'erreur ou la relancer avec throw. |
| `SDV-PS-009` | Performance | Moyenne | PowerShell | C# | Ajout à un tableau avec += (recopie complète) | Utiliser [System.Collections.Generic.List[object]] et .Add(), ou collecter la sortie de la boucle. |
| `SDV-PS-010` | Performance | Faible | PowerShell | motif | Get-WmiObject est obsolète | Utiliser Get-CimInstance (compatible PowerShell 7). |
| `SDV-PS-011` | Performance | Info | PowerShell | motif | \| Out-Null est lent | Utiliser $null = … ou [void](…). |
| `SDV-PS-012` | Bug | Moyenne | PowerShell | motif | Suppression définitive via .NET ([IO.File]/[IO.Directory]::Delete) sans ShouldProcess | Ces appels ignorent -WhatIf et -Confirm de PowerShell. Ajouter [CmdletBinding(SupportsShouldProcess)] et entourer la suppression de if ($PSCmdlet.ShouldProcess($path)) ; vérifier que le chemin n'est pas vide. |
| `SDV-PS-013` | Sécurité | Moyenne | PowerShell | C# | Signature numérique rompue : script modifié après sa signature, ou signature fausse | Comparer avec la version d'origine de l'éditeur ou la télécharger à nouveau. Si la modification est la vôtre, retirer le bloc de signature ou signer à nouveau avec Set-AuthenticodeSignature. |

## Bash, sh, zsh, fish, csh/tcsh

Fichier : [`rules/shell.yaml`](../rules/shell.yaml)

| Identifiant | Famille | Gravité | Langages | Type | Constat | Correction proposée |
|---|---|---|---|---|---|---|
| `SDV-SH-001` | Sécurité | Critique | Bash, Csh, Fish, Sh, Zsh | motif | Script distant exécuté directement (curl \| sh) | Télécharger dans un fichier, vérifier le hash ou la signature, puis exécuter. |
| `SDV-SH-002` | Sécurité | Élevée | Bash, Csh, Fish, Sh, Zsh | motif | Utilisation de eval | Éviter eval ; utiliser des tableaux pour construire les commandes. |
| `SDV-SH-003` | Sécurité | Élevée | Bash, Csh, Fish, Sh, Zsh | motif | Permissions trop larges (777 / écriture pour tous) | Accorder le minimum nécessaire (ex. 750 ou 640). |
| `SDV-SH-004` | Bug | Élevée | Bash, Csh, Fish, Sh, Zsh | motif | rm -r sur un chemin construit à partir d'une variable | Protéger avec ${VAR:?} pour échouer si la variable est vide (sinon risque d'effacer /). |
| `SDV-SH-005` | Bug | Moyenne | Bash, Sh, Zsh | motif | cd sans gestion d'erreur | Écrire cd "$dir" \|\| exit 1, ou activer set -e. |
| `SDV-SH-006` | Bug | Info | Bash, Sh, Zsh | absence | Le script ne s'arrête pas en cas d'erreur (set -e absent) | Ajouter set -euo pipefail en tête de script. |
| `SDV-SH-007` | Performance | Faible | Bash, Sh, Zsh | motif | cat inutile avant une commande | Passer le fichier directement à la commande (grep motif fichier). |
| `SDV-SH-008` | Performance | Info | Bash, Sh, Zsh | motif | Substitution de commande avec des backticks | Utiliser $(…), plus lisible et imbriquable. |
| `SDV-SH-009` | Bug | Moyenne | Bash, Sh, Zsh | motif | Boucle sur la sortie de ls | Utiliser un glob : for f in ./*; do … |
| `SDV-SH-010` | Sécurité | Élevée | Bash, Csh, Fish, Sh, Zsh | motif | Mot de passe transmis à sudo -S par echo | Configurer sudoers ou demander le mot de passe interactivement. |
| `SDV-SH-011` | Sécurité | Élevée | Bash, Batch, PowerShell, Sh, Zsh | motif | Vérification TLS désactivée (curl -k / wget --no-check-certificate) | Conserver la vérification ; fournir le certificat avec --cacert. |
| `SDV-SH-012` | Bug | Faible | Bash, Sh, Zsh | motif | Variable non protégée par des guillemets dans [ ] | Écrire [ "$var" = … ] ou utiliser [[ ]] en Bash. |
| `SDV-SH-013` | Sécurité | Critique | Bash, Sh | motif | Charge utile de clé d'attaque USB (Bash Bunny : clavier simulé, commande lancée sur l'ordinateur cible) | Ce fichier tape des commandes à la place de l'utilisateur dès que la clé est branchée : ne pas brancher la clé, analyser la charge utile dans un environnement isolé. |

## Python

Fichier : [`rules/python.yaml`](../rules/python.yaml)

| Identifiant | Famille | Gravité | Langages | Type | Constat | Correction proposée |
|---|---|---|---|---|---|---|
| `SDV-PY-001` | Sécurité | Élevée | Python | motif | Utilisation de eval/exec | Utiliser ast.literal_eval pour des données, ou une table de fonctions. |
| `SDV-PY-002` | Sécurité | Élevée | Python | motif | subprocess avec shell=True | Passer une liste d'arguments sans shell=True. |
| `SDV-PY-003` | Sécurité | Moyenne | Python | motif | os.system / os.popen | Utiliser subprocess.run avec une liste d'arguments. |
| `SDV-PY-004` | Sécurité | Élevée | Python | motif | Désérialisation non sûre (pickle, marshal…) | Ne désérialiser que des données de confiance ; préférer JSON. |
| `SDV-PY-005` | Sécurité | Élevée | Python | motif | yaml.load sans SafeLoader | Utiliser yaml.safe_load. |
| `SDV-PY-006` | Sécurité | Élevée | Python | motif | Vérification TLS désactivée (verify=False) | Conserver verify=True ou indiquer le certificat de l'autorité. |
| `SDV-PY-007` | Sécurité | Faible | Python | motif | Hash faible (MD5/SHA-1) | Utiliser hashlib.sha256 ; pour un usage non sécuritaire, passer usedforsecurity=False. |
| `SDV-PY-008` | Bug | Moyenne | Python | motif | except: sans type | Intercepter une exception précise (except ValueError:) ou au moins Exception. |
| `SDV-PY-009` | Bug | Moyenne | Python | motif | Valeur par défaut mutable | Utiliser None comme défaut et créer l'objet dans la fonction. |
| `SDV-PY-010` | Bug | Faible | Python | motif | Comparaison à None avec == / != | Utiliser is None / is not None. |
| `SDV-PY-011` | Performance | Faible | Python | motif | for … in range(len(…)) | Itérer directement ou utiliser enumerate(). |
| `SDV-PY-012` | Sécurité | Moyenne | Python | motif | tempfile.mktemp (course critique) | Utiliser tempfile.mkstemp ou NamedTemporaryFile. |

## JavaScript et TypeScript

Fichier : [`rules/javascript.yaml`](../rules/javascript.yaml)

| Identifiant | Famille | Gravité | Langages | Type | Constat | Correction proposée |
|---|---|---|---|---|---|---|
| `SDV-JS-001` | Sécurité | Élevée | JavaScript, TypeScript | motif | eval / new Function | Éviter l'exécution de code dynamique ; utiliser JSON.parse pour des données. |
| `SDV-JS-002` | Sécurité | Élevée | JavaScript, TypeScript | motif | Commande système construite dynamiquement (exec) | Utiliser execFile/spawn avec un tableau d'arguments. |
| `SDV-JS-003` | Sécurité | Moyenne | JavaScript, TypeScript | motif | Injection HTML (innerHTML, document.write) | Utiliser textContent ou assainir le HTML. |
| `SDV-JS-004` | Sécurité | Élevée | JavaScript, TypeScript | motif | Vérification TLS désactivée | Conserver rejectUnauthorized: true ; fournir l'autorité avec l'option ca. |
| `SDV-JS-005` | Bug | Faible | JavaScript, TypeScript | motif | Égalité non stricte (== / !=) | Utiliser === et !==. |
| `SDV-JS-006` | Bug | Info | JavaScript, TypeScript | motif | Déclaration avec var | Utiliser let ou const (portée de bloc). |
| `SDV-JS-007` | Performance | Faible | JavaScript, TypeScript | motif | Copie profonde par JSON.parse(JSON.stringify()) | Utiliser structuredClone(). |
| `SDV-JS-008` | Performance | Info | JavaScript, TypeScript | motif | Appel synchrone au système de fichiers | Utiliser les API fs/promises dans le code asynchrone. |

## Batch (cmd)

Fichier : [`rules/batch.yaml`](../rules/batch.yaml)

| Identifiant | Famille | Gravité | Langages | Type | Constat | Correction proposée |
|---|---|---|---|---|---|---|
| `SDV-BAT-001` | Sécurité | Élevée | Batch, PowerShell, VBScript | motif | Téléchargement via certutil ou bitsadmin | Utiliser un outil de téléchargement prévu et vérifier le fichier obtenu. |
| `SDV-BAT-002` | Sécurité | Critique | Batch, PowerShell | motif | Désactivation de Defender ou du pare-feu | Ne pas désactiver les protections depuis un script. |
| `SDV-BAT-003` | Bug | Élevée | Batch | motif | Suppression récursive sur un chemin construit à partir d'une variable | Vérifier que la variable est définie (if not defined VAR exit /b 1). |
| `SDV-BAT-004` | Bug | Info | Batch | absence | setlocal absent : les variables fuient dans la session | Ajouter setlocal en tête de script. |
| `SDV-BAT-005` | Sécurité | Moyenne | Batch | motif | Création de tâche planifiée | Vérifier que la persistance est voulue et documentée. |
| `SDV-BAT-006` | Sécurité | Élevée | AutoHotkey, AutoIt, Batch, PowerShell, VBScript | motif | Copie en masse du profil utilisateur (exfiltration possible) | Vérifier la destination de la copie (clé USB, partage réseau) et que la sauvegarde est voulue. |
| `SDV-BAT-007` | Sécurité | Moyenne | AutoHotkey, AutoIt, Batch, PowerShell, VBScript | motif | PowerShell lancé en fenêtre masquée | Le masquage de la fenêtre sert souvent à cacher une action à l'utilisateur : vérifier la commande lancée. |

## VBScript

Fichier : [`rules/vbscript.yaml`](../rules/vbscript.yaml)

| Identifiant | Famille | Gravité | Langages | Type | Constat | Correction proposée |
|---|---|---|---|---|---|---|
| `SDV-VBS-001` | Sécurité | Élevée | VBScript | motif | Exécution dynamique (Execute / Eval) | Éviter l'exécution de code construit dynamiquement. |
| `SDV-VBS-002` | Sécurité | Moyenne | VBScript | motif | Lancement de commande par WScript.Shell | Vérifier la commande et ses arguments ; éviter la concaténation d'entrées. |
| `SDV-VBS-003` | Bug | Faible | VBScript | motif | On Error Resume Next jamais désactivé | Rétablir la gestion d'erreurs avec On Error GoTo 0. |
| `SDV-VBS-004` | Sécurité | Élevée | VBScript | motif | Téléchargement HTTP écrit sur disque (XMLHTTP + ADODB.Stream) | Schéma typique des chargeurs malveillants : vérifier l'origine et l'usage. |
| `SDV-VBS-005` | Sécurité | Moyenne | VBScript | motif | Commande lancée en fenêtre masquée (Run …, 0) | Le masquage de la fenêtre sert souvent à cacher une action à l'utilisateur : vérifier la commande lancée. |

## Perl

Fichier : [`rules/perl.yaml`](../rules/perl.yaml)

| Identifiant | Famille | Gravité | Langages | Type | Constat | Correction proposée |
|---|---|---|---|---|---|---|
| `SDV-PL-001` | Sécurité | Élevée | Perl | motif | eval sur une chaîne variable | Utiliser eval { } (bloc) ou éviter l'exécution dynamique. |
| `SDV-PL-002` | Sécurité | Moyenne | Perl | motif | Commande système avec interpolation de variable | Utiliser system LIST (arguments séparés). |
| `SDV-PL-003` | Bug | Faible | Perl | absence | use strict absent | Ajouter use strict; use warnings; |

## Ruby

Fichier : [`rules/ruby.yaml`](../rules/ruby.yaml)

| Identifiant | Famille | Gravité | Langages | Type | Constat | Correction proposée |
|---|---|---|---|---|---|---|
| `SDV-RB-001` | Sécurité | Élevée | Ruby | motif | eval / instance_eval sur une chaîne | Éviter l'évaluation de chaînes ; utiliser send ou des blocs. |
| `SDV-RB-002` | Sécurité | Élevée | Ruby | motif | Commande système avec interpolation | Utiliser system avec des arguments séparés ou Open3. |

## PHP

Fichier : [`rules/php.yaml`](../rules/php.yaml)

| Identifiant | Famille | Gravité | Langages | Type | Constat | Correction proposée |
|---|---|---|---|---|---|---|
| `SDV-PHP-001` | Sécurité | Critique | Php | motif | eval/assert sur une variable | Ne jamais exécuter de code dérivé d'une variable. |
| `SDV-PHP-002` | Sécurité | Critique | Php | motif | Commande système avec une entrée utilisateur | Valider l'entrée et utiliser escapeshellarg, ou éviter l'appel système. |
| `SDV-PHP-003` | Sécurité | Élevée | Php | motif | unserialize sur une variable | Utiliser json_decode, ou unserialize avec allowed_classes => false. |
| `SDV-PHP-004` | Sécurité | Élevée | Php | motif | Requête SQL construite avec une entrée utilisateur | Utiliser des requêtes préparées (PDO::prepare). |
| `SDV-PHP-005` | Sécurité | Critique | Php | motif | Inclusion de fichier contrôlée par l'utilisateur | Utiliser une liste blanche de fichiers. |

## Lua

Fichier : [`rules/lua.yaml`](../rules/lua.yaml)

| Identifiant | Famille | Gravité | Langages | Type | Constat | Correction proposée |
|---|---|---|---|---|---|---|
| `SDV-LUA-001` | Sécurité | Élevée | Lua | motif | Chargement de code dynamique (loadstring/load) | Éviter de charger du code construit dynamiquement. |
| `SDV-LUA-002` | Sécurité | Élevée | Lua | motif | Commande système construite par concaténation | Valider et échapper les arguments. |

## AppleScript

Fichier : [`rules/applescript.yaml`](../rules/applescript.yaml)

| Identifiant | Famille | Gravité | Langages | Type | Constat | Correction proposée |
|---|---|---|---|---|---|---|
| `SDV-AS-001` | Sécurité | Moyenne | AppleScript | motif | Commande shell avec privilèges administrateur | Limiter les commandes privilégiées et vérifier leurs arguments. |
| `SDV-AS-002` | Sécurité | Moyenne | AppleScript | motif | Commande shell construite par concaténation | Utiliser quoted form of pour chaque argument. |

## AutoIt

Fichier : [`rules/autoit.yaml`](../rules/autoit.yaml)

| Identifiant | Famille | Gravité | Langages | Type | Constat | Correction proposée |
|---|---|---|---|---|---|---|
| `SDV-AU3-001` | Sécurité | Critique | AutoIt | motif | Téléchargement puis exécution (InetGet + Run/ShellExecute) | Vérifier l'origine et la signature du fichier téléchargé avant de l'exécuter. |
| `SDV-AU3-002` | Sécurité | Moyenne | AutoIt | motif | Commande lancée à partir d'une chaîne construite ou d'une variable | Valider les arguments et éviter de construire la commande par concaténation (@ComSpec & " /c " & …). |
| `SDV-AU3-003` | Sécurité | Faible | AutoIt | motif | Exécution masquée (@SW_HIDE) | Vérifier que le masquage de la fenêtre est justifié. |
| `SDV-AU3-004` | Sécurité | Élevée | AutoIt | motif | Persistance au démarrage (clé Run, Winlogon ou dossier Démarrage) | Vérifier que le lancement automatique est voulu et documenté. |
| `SDV-AU3-005` | Sécurité | Critique | AutoIt | motif | Appel système typique de l'injection de code (VirtualAlloc, WriteProcessMemory…) | Comportement typique d'un chargeur malveillant : analyser le script avant toute exécution. |
| `SDV-AU3-006` | Sécurité | Élevée | AutoIt | motif | Exécution dynamique (Execute / Call sur une variable) | Appeler directement les fonctions prévues ; ne jamais exécuter une chaîne d'origine externe. |
| `SDV-AU3-007` | Sécurité | Moyenne | AutoIt | motif | Lecture du clavier enregistrée ou envoyée (enregistreur de frappe possible) | Vérifier la finalité de la capture des touches. |
| `SDV-AU3-008` | Sécurité | Moyenne | AutoIt | motif | Blocage du clavier et de la souris ou icône masquée | Vérifier que le script n'a pas à se cacher de l'utilisateur. |
| `SDV-AU3-009` | Bug | Info | AutoIt | absence | Déclaration des variables non obligatoire (MustDeclareVars) | Ajouter Opt("MustDeclareVars", 1) en tête de script : les fautes de frappe dans les noms de variables deviennent des erreurs. |
| `SDV-AU3-010` | Bug | Faible | AutoIt | motif | Boucle infinie sans Sleep ni sortie (processeur à 100 %) | Ajouter Sleep(10) dans la boucle ou une condition de sortie. |

## AutoHotkey

Fichier : [`rules/autohotkey.yaml`](../rules/autohotkey.yaml)

| Identifiant | Famille | Gravité | Langages | Type | Constat | Correction proposée |
|---|---|---|---|---|---|---|
| `SDV-AHK-001` | Sécurité | Critique | AutoHotkey | motif | Téléchargement puis exécution (UrlDownloadToFile + Run) | Vérifier l'origine et la signature du fichier téléchargé avant de l'exécuter. |
| `SDV-AHK-002` | Sécurité | Moyenne | AutoHotkey | motif | Commande lancée à partir d'une variable ou d'une chaîne construite | Valider les arguments et éviter de construire la commande par concaténation. |
| `SDV-AHK-003` | Sécurité | Élevée | AutoHotkey | motif | Persistance au démarrage (clé Run ou dossier Démarrage) | Vérifier que le lancement automatique est voulu et documenté. |
| `SDV-AHK-004` | Sécurité | Critique | AutoHotkey | motif | Appel système typique de l'injection de code (VirtualAlloc, WriteProcessMemory…) | Comportement typique d'un chargeur malveillant : analyser le script avant toute exécution. |
| `SDV-AHK-005` | Sécurité | Moyenne | AutoHotkey | motif | Saisie clavier enregistrée ou envoyée (enregistreur de frappe possible) | Vérifier la finalité de la capture des touches. |
| `SDV-AHK-006` | Sécurité | Faible | AutoHotkey | motif | Icône de la zone de notification masquée | Vérifier que le script n'a pas à se cacher de l'utilisateur. |
| `SDV-AHK-007` | Bug | Info | AutoHotkey | absence | Version d'AutoHotkey non déclarée (#Requires) et avertissements désactivés | Ajouter #Requires AutoHotkey v2.0 (ou v1.1) et #Warn en tête de script. |

## Tcl

Fichier : [`rules/tcl.yaml`](../rules/tcl.yaml)

| Identifiant | Famille | Gravité | Langages | Type | Constat | Correction proposée |
|---|---|---|---|---|---|---|
| `SDV-TCL-001` | Sécurité | Élevée | Tcl | motif | eval / uplevel sur une valeur variable | Construire la commande avec list et l'appeler directement, sans eval. |
| `SDV-TCL-002` | Sécurité | Moyenne | Tcl | motif | Commande système construite avec une variable (exec, open "\|…") | Valider les arguments et les passer séparément à exec. |

## Awk

Fichier : [`rules/awk.yaml`](../rules/awk.yaml)

| Identifiant | Famille | Gravité | Langages | Type | Constat | Correction proposée |
|---|---|---|---|---|---|---|
| `SDV-AWK-001` | Sécurité | Élevée | Awk | motif | system() avec une commande construite à partir des données | Ne pas passer de champs lus en entrée au shell ; valider strictement les valeurs ou faire le traitement en awk. |
| `SDV-AWK-002` | Sécurité | Moyenne | Awk | motif | Commande shell lancée par un tube (cmd \| getline, print \| "sh", \|&) | Vérifier que la commande est fixe et ne contient aucune donnée lue en entrée ; fermer le tube avec close(). |
| `SDV-AWK-003` | Bug | Faible | Awk | motif | getline sur un fichier sans test du code de retour | Écrire while ((getline line < f) > 0) : getline renvoie -1 en cas d'erreur, ce qui provoque une boucle infinie. |

## sed

Fichier : [`rules/sed.yaml`](../rules/sed.yaml)

| Identifiant | Famille | Gravité | Langages | Type | Constat | Correction proposée |
|---|---|---|---|---|---|---|
| `SDV-SED-001` | Sécurité | Élevée | Sed | motif | Commande e ou option s///e : exécution d'une commande shell (GNU sed) | Supprimer l'exécution de commandes ; si elle est indispensable, utiliser un script shell explicite. |
| `SDV-SED-002` | Sécurité | Moyenne | Sed | motif | Écriture dans un fichier depuis sed (commande w ou option s///w) | Vérifier le chemin écrit ; préférer une redirection visible dans le script appelant. |

## Groovy

Fichier : [`rules/groovy.yaml`](../rules/groovy.yaml)

| Identifiant | Famille | Gravité | Langages | Type | Constat | Correction proposée |
|---|---|---|---|---|---|---|
| `SDV-GRV-001` | Sécurité | Élevée | Groovy | motif | Commande système lancée par String.execute() | Utiliser une liste d'arguments (["cmd", arg].execute()) et valider les valeurs ; jamais une chaîne interpolée. |
| `SDV-GRV-002` | Sécurité | Critique | Groovy | motif | Évaluation de code Groovy dynamique (Eval, GroovyShell.evaluate) | Ne jamais évaluer du code provenant de l'extérieur ; utiliser un analyseur de données (JSON, YAML). |
| `SDV-GRV-003` | Sécurité | Moyenne | Groovy | motif | Téléchargement de contenu distant (URL.text) | Utiliser HTTPS, vérifier l'intégrité du contenu et ne jamais l'exécuter directement. |

## R

Fichier : [`rules/r.yaml`](../rules/r.yaml)

| Identifiant | Famille | Gravité | Langages | Type | Constat | Correction proposée |
|---|---|---|---|---|---|---|
| `SDV-R-001` | Sécurité | Élevée | R | motif | Commande système construite dynamiquement (system, system2, shell) | Passer les arguments séparément à system2() avec shQuote(), après validation. |
| `SDV-R-002` | Sécurité | Critique | R | motif | Exécution de code dynamique ou distant (eval(parse(text=)), source d'une URL) | Ne pas exécuter de code construit ou téléchargé ; installer un paquet versionné et vérifié. |
| `SDV-R-003` | Bug | Faible | R | motif | Utilisation de T ou F au lieu de TRUE ou FALSE | Écrire TRUE et FALSE : T et F sont des variables ordinaires qui peuvent être redéfinies. |

## C#

Fichier : [`rules/csharp.yaml`](../rules/csharp.yaml)

| Identifiant | Famille | Gravité | Langages | Type | Constat | Correction proposée |
|---|---|---|---|---|---|---|
| `SDV-CS-001` | Sécurité | Élevée | C# | motif | Commande système construite dynamiquement (Process.Start) | Passer chaque argument séparément avec ProcessStartInfo.ArgumentList et valider les valeurs. |
| `SDV-CS-002` | Sécurité | Élevée | C# | motif | Désérialisation non sûre (BinaryFormatter, TypeNameHandling…) | Des données piégées peuvent exécuter du code : utiliser System.Text.Json avec des types connus. |
| `SDV-CS-003` | Sécurité | Élevée | C# | motif | Requête SQL construite par concaténation ou interpolation | Utiliser des paramètres (SqlParameter, @id) ou FromSqlInterpolated avec Entity Framework. |
| `SDV-CS-004` | Sécurité | Élevée | C# | motif | Vérification du certificat TLS désactivée | Conserver la vérification ; installer l'autorité de certification sur la machine si nécessaire. |
| `SDV-CS-005` | Sécurité | Moyenne | C# | motif | Algorithme cryptographique faible (MD5, SHA-1, DES, ECB) | Utiliser SHA-256 pour une empreinte, AES-GCM pour chiffrer, Rfc2898DeriveBytes pour un mot de passe. |
| `SDV-CS-006` | Sécurité | Moyenne | C# | motif | Code chargé ou compilé à l'exécution | Vérifier l'origine du code chargé (signature, empreinte) ; ne jamais charger un contenu téléchargé ou saisi. |
| `SDV-CS-007` | Sécurité | Moyenne | C# | motif | Programme lancé dans un fichier qui télécharge du contenu | Vérifier l'empreinte SHA-256 ou la signature du fichier téléchargé avant de le lancer. |
| `SDV-CS-008` | Sécurité | Moyenne | C# | motif | XML avec DTD ou entités externes autorisées (XXE) | Conserver DtdProcessing.Prohibit et XmlResolver = null. |
| `SDV-CS-009` | Sécurité | Moyenne | C# | motif | Valeur secrète tirée avec Random (prévisible) | Utiliser RandomNumberGenerator.GetBytes, GetInt32 ou GetHexString. |
| `SDV-CS-010` | Bug | Moyenne | C# | motif | Bloc catch vide | Journaliser l'erreur, la traiter ou la laisser remonter. |
| `SDV-CS-011` | Bug | Moyenne | C# | motif | Méthode async void | Renvoyer Task : une exception dans une méthode async void arrête le programme et ne peut pas être attrapée par l'appelant. Seuls les gestionnaires d'événements font exception. |
| `SDV-CS-012` | Bug | Faible | C# | motif | Attente bloquante d'une tâche asynchrone (.Result, .Wait()) | Utiliser await ; l'attente bloquante peut figer l'application (interblocage). |
| `SDV-CS-013` | Bug | Faible | C# | motif | throw ex efface la pile d'appels d'origine | Écrire throw; pour relancer la même exception. |
| `SDV-CS-014` | Bug | Moyenne | C# | motif | Verrou sur un objet accessible de l'extérieur (lock(this), typeof, chaîne) | Verrouiller un champ privé dédié : private readonly Lock _sync = new(); (ou object avant C# 13). |
| `SDV-CS-015` | Performance | Faible | C# | motif | HttpClient créé puis libéré à chaque appel | Réutiliser une instance statique ou IHttpClientFactory : sinon les connexions peuvent s'épuiser. |
| `SDV-CS-016` | Performance | Info | C# | motif | Parcours LINQ inutile (Count() == 0, Where().First()…) | Utiliser Any(), et passer la condition directement : First(x => …), Count(x => …). |
| `SDV-CS-017` | Performance | Faible | C# | motif | Ramasse-miettes forcé (GC.Collect) | Laisser .NET gérer la mémoire ; libérer les ressources avec using. |

## C et C++

Fichier : [`rules/c.yaml`](../rules/c.yaml)

| Identifiant | Famille | Gravité | Langages | Type | Constat | Correction proposée |
|---|---|---|---|---|---|---|
| `SDV-C-001` | Sécurité | Critique | C, C++ | motif | gets() : débordement de tampon impossible à éviter | Utiliser fgets(tampon, sizeof tampon, stdin). |
| `SDV-C-002` | Sécurité | Moyenne | C, C++ | motif | Copie de texte sans limite de taille (strcpy, strcat, sprintf %s) | Utiliser snprintf(dst, sizeof dst, "%s", src) et vérifier la valeur renvoyée. |
| `SDV-C-003` | Sécurité | Élevée | C, C++ | motif | scanf("%s") sans largeur : débordement de tampon | Préciser la largeur maximale, par exemple %31s pour un tampon de 32 octets. |
| `SDV-C-004` | Sécurité | Élevée | C, C++ | motif | Chaîne de format fournie par une variable | Écrire printf("%s", texte) : sinon des %n ou %s dans le texte permettent de lire ou d'écrire en mémoire. |
| `SDV-C-005` | Sécurité | Élevée | C, C++ | motif | Commande système construite à partir d'une variable | Éviter le shell : utiliser execve ou posix_spawn avec un tableau d'arguments, et valider les valeurs. |
| `SDV-C-006` | Sécurité | Moyenne | C, C++ | motif | Nom de fichier temporaire prévisible (mktemp, tmpnam) | Utiliser mkstemp ou tmpfile, qui créent le fichier de façon sûre. |
| `SDV-C-007` | Sécurité | Moyenne | C, C++ | motif | Algorithme cryptographique faible (MD5, SHA-1, DES, RC4, ECB) | Utiliser EVP_sha256 pour une empreinte et EVP_aes_256_gcm pour chiffrer. |
| `SDV-C-008` | Sécurité | Moyenne | C, C++ | motif | Valeur secrète tirée avec rand() (prévisible) | Utiliser getrandom, arc4random_buf ou BCryptGenRandom. |
| `SDV-C-009` | Sécurité | Élevée | C, C#, C++, Rust | motif | Injection de code dans un autre processus | Comportement typique d'un logiciel malveillant : vérifier l'origine du programme avant de le compiler ou de l'exécuter. |
| `SDV-C-010` | Sécurité | Élevée | C, C++ | motif | Vérification du certificat TLS désactivée | Conserver SSL_VERIFY_PEER ; fournir l'autorité avec CURLOPT_CAINFO ou SSL_CTX_load_verify_locations. |
| `SDV-C-011` | Sécurité | Moyenne | C, C++ | motif | Fichier modifiable par tous (chmod 0777 ou 0666, umask(0)) | Accorder le minimum nécessaire, par exemple 0600 ou 0750. |
| `SDV-C-012` | Sécurité | Élevée | C, C#, C++, Rust | motif | Shell relié à une connexion réseau (porte dérobée possible) | Ce montage donne un accès distant à la machine : ne pas exécuter le programme, l'analyser dans un environnement isolé. |
| `SDV-C-013` | Bug | Moyenne | C, C++ | motif | Affectation dans une condition (= au lieu de ==) | Écrire == pour comparer. |
| `SDV-C-014` | Bug | Moyenne | C, C++ | motif | realloc affecté au même pointeur (fuite de mémoire en cas d'échec) | Stocker le résultat dans un pointeur temporaire et tester NULL avant de remplacer l'original. |
| `SDV-C-015` | Bug | Élevée | C, C++ | motif | Taille du pointeur au lieu de la taille de l'objet (sizeof) | Écrire malloc(sizeof *p). |
| `SDV-C-016` | Bug | Faible | C, C++ | motif | Boucle while (!feof(f)) : dernière lecture traitée en double | Tester directement le résultat de la lecture : while (fgets(…) != NULL). |
| `SDV-C-017` | Bug | Moyenne | C, C++ | motif | if suivi d'un point-virgule : la condition ne sert à rien | Retirer le point-virgule après la condition. |
| `SDV-C-018` | Bug | Faible | C, C++ | motif | strncpy peut laisser le texte sans zéro final | Utiliser snprintf, ou ajouter dst[sizeof dst - 1] = '\0'. |
| `SDV-C-019` | Bug | Info | C, C++ | motif | atoi ne signale pas les nombres invalides | Utiliser strtol et vérifier endptr et errno. |
| `SDV-C-020` | Performance | Faible | C, C++ | motif | strlen recalculé à chaque tour de boucle | Calculer la longueur une seule fois avant la boucle. |
| `SDV-C-021` | Performance | Faible | C, C++ | motif | Boucle vide infinie : un cœur du processeur occupé à 100 % | Attendre un événement ou faire une pause (pause, nanosleep, variable de condition). |

## C++ seulement

Fichier : [`rules/cpp.yaml`](../rules/cpp.yaml)

| Identifiant | Famille | Gravité | Langages | Type | Constat | Correction proposée |
|---|---|---|---|---|---|---|
| `SDV-CPP-001` | Sécurité | Élevée | C++ | motif | Commande système construite par concaténation | Éviter le shell : lancer le programme avec posix_spawn, execve ou Boost.Process et un argument par valeur. |
| `SDV-CPP-002` | Sécurité | Élevée | C++ | motif | Requête SQL construite par concaténation | Utiliser une requête préparée (sqlite3_bind_*, PQexecParams, QSqlQuery::bindValue). |
| `SDV-CPP-003` | Sécurité | Élevée | C++ | motif | Vérification du certificat TLS désactivée | Conserver la vérification (verify_peer) et fournir l'autorité de certification si nécessaire. |
| `SDV-CPP-004` | Bug | Élevée | C++ | motif | Pointeur c_str() vers un texte temporaire déjà détruit | Garder le std::string dans une variable tant que le pointeur est utilisé. |
| `SDV-CPP-005` | Bug | Élevée | C++ | motif | memset ou memcpy sur this : objet C++ détruit | Initialiser les membres (int x = 0;) : l'écriture brute efface la table virtuelle et les std::string. |
| `SDV-CPP-006` | Bug | Moyenne | C++ | motif | Élément retiré du C++ depuis C++17 (auto_ptr, random_shuffle) | Utiliser std::unique_ptr et std::shuffle. |
| `SDV-CPP-007` | Bug | Moyenne | C++ | motif | Bloc catch vide | Journaliser l'erreur, la traiter ou la laisser remonter. |
| `SDV-CPP-008` | Bug | Faible | C++ | motif | Exception attrapée par valeur (copie tronquée) | Attraper par référence : catch (const std::exception& e). |
| `SDV-CPP-009` | Bug | Faible | C++ | motif | throw e; relance une copie de l'exception | Écrire throw; pour relancer l'exception d'origine. |
| `SDV-CPP-010` | Bug | Faible | C++ | motif | Comparaison avec size() - 1 : dépassement si le conteneur est vide | size() est non signé : écrire i + 1 < v.size(), ou utiliser std::ssize. |
| `SDV-CPP-011` | Bug | Info | C++ | motif | Mémoire libérée à la main (delete) | Utiliser std::unique_ptr ou std::vector : la mémoire est libérée même en cas d'exception. |
| `SDV-CPP-012` | Bug | Info | C++ | motif | reinterpret_cast : conversion sans contrôle | Utiliser std::bit_cast ou memcpy pour relire des octets, static_cast sinon. |
| `SDV-CPP-013` | Performance | Info | C++ | motif | Boucle qui copie chaque élément | Écrire for (const auto& x : …) ; la copie ne convient qu'aux petites valeurs (nombres, pointeurs). |
| `SDV-CPP-014` | Performance | Faible | C++ | motif | Paramètre const passé par copie | Ajouter & (const std::string&), ou utiliser std::string_view ou std::span. |
| `SDV-CPP-015` | Performance | Info | C++ | motif | std::endl vide le tampon à chaque ligne | Écrire '\n' ; garder std::endl seulement si l'affichage immédiat est nécessaire. |

## Rust

Fichier : [`rules/rust.yaml`](../rules/rust.yaml)

| Identifiant | Famille | Gravité | Langages | Type | Constat | Correction proposée |
|---|---|---|---|---|---|---|
| `SDV-RS-001` | Sécurité | Faible | Rust | motif | Code unsafe : la mémoire n'est plus protégée par le compilateur | Garder ces blocs très courts et expliquer dans un commentaire // SAFETY: pourquoi ils sont corrects. |
| `SDV-RS-002` | Sécurité | Moyenne | Rust | motif | Opération sans contrôle (transmute, get_unchecked, from_raw_parts…) | Utiliser la version contrôlée : get, from_utf8, to_ne_bytes, ou le crate bytemuck. |
| `SDV-RS-003` | Sécurité | Élevée | Rust | motif | Commande passée à un shell et construite dynamiquement | Lancer le programme directement avec Command::new et un .arg() par argument, sans sh -c. |
| `SDV-RS-004` | Sécurité | Élevée | Rust | motif | Requête SQL construite avec format! | Utiliser les paramètres de la requête ($1, ?) avec bind ou params!. |
| `SDV-RS-005` | Sécurité | Élevée | Rust | motif | Vérification du certificat TLS désactivée | Conserver la vérification ; ajouter l'autorité avec add_root_certificate si nécessaire. |
| `SDV-RS-006` | Sécurité | Moyenne | Rust | motif | Algorithme cryptographique faible (MD5, SHA-1) | Utiliser Sha256 ou blake3 ; argon2 pour un mot de passe. |
| `SDV-RS-007` | Bug | Moyenne | Rust | motif | Variable globale modifiable (static mut) | Utiliser un type atomique, Mutex, OnceLock ou LazyLock : static mut provoque des accès concurrents non protégés. |
| `SDV-RS-008` | Bug | Info | Rust | motif | unwrap() arrête le programme en cas d'erreur | Propager l'erreur avec ?, ou la traiter avec match ou unwrap_or. |
| `SDV-RS-009` | Bug | Faible | Rust | motif | Code inachevé (todo!, unimplemented!) | Écrire le code manquant ou renvoyer une erreur : ces macros arrêtent le programme. |
| `SDV-RS-010` | Bug | Faible | Rust | motif | Erreur ignorée avec .ok(); | Propager l'erreur avec ? ou la journaliser. |
| `SDV-RS-011` | Bug | Faible | Rust | motif | Mémoire jamais libérée (mem::forget, Box::leak) | Laisser la valeur se libérer d'elle-même ; utiliser ManuallyDrop, Arc ou OnceLock selon le besoin. |
| `SDV-RS-012` | Performance | Moyenne | Rust | motif | thread::sleep dans un fichier asynchrone (bloque l'exécuteur) | Dans une fonction async, utiliser tokio::time::sleep(…).await. |
| `SDV-RS-013` | Performance | Faible | Rust | motif | Vec créé puis aussitôt parcouru ou compté | Rester sur l'itérateur : count(), next().is_none(), ou enchaîner directement. |
| `SDV-RS-014` | Performance | Info | Rust | motif | Paramètre &String ou &Vec | Accepter &str ou &[T] : plus général, sans allocation imposée à l'appelant. |
