# Analyse par IA locale

Avec `--ai`, ScriptDeepView demande à un modèle de langage **exécuté sur votre machine** de compléter l'analyse statique de chaque script :

- une **description** de ce que fait le script (2 à 5 phrases, dans la langue de l'interface) ;
- un **niveau de risque** global ;
- des **constats complémentaires** (sécurité, bugs, performance) que les règles statiques n'ont pas vus ;
- un **avis sur chaque constat statique** : confirmé, faux positif probable ou incertain.

L'analyse statique reste la référence : elle est déterministe, rapide, et c'est elle seule qui décide du code de sortie `--fail-on`. L'IA apporte l'explication et un second regard.

## Fournisseurs

| Fournisseur | Option | Adresse par défaut | Remarques |
|---|---|---|---|
| Moteur intégré | `--ai-provider embedded` | — | llama.cpp via [LLamaSharp](https://github.com/SciSharp/LLamaSharp), modèles GGUF. Metal sur Apple Silicon ; sous Windows et Linux, Vulkan sur une carte graphique dédiée (NVIDIA, AMD), sinon CPU. Aucun service à installer. |
| [Ollama](https://ollama.com) | `--ai-provider ollama` | `http://localhost:11434` | API native `/api/chat`, sortie structurée par schéma JSON. |
| [LM Studio](https://lmstudio.ai) | `--ai-provider lmstudio` | `http://localhost:1234/v1` | API compatible OpenAI ; fonctionne aussi avec llama.cpp server, vLLM, LocalAI… |

Par défaut (`--ai-provider auto`), ScriptDeepView prend le premier disponible dans cet ordre : moteur intégré (si un modèle est installé), Ollama, LM Studio. `sdv ai status` montre ce qui est disponible.

## Choix du modèle

`sdv ai status` détecte le matériel et recommande un modèle de la famille **Qwen3.5** (quantification Q4_K_M) :

| Machine | Budget mémoire retenu | Modèle recommandé |
|---|---|---|
| Apple Silicon | 60 % de la mémoire unifiée | 8 Go → 4B · 16 Go → 9B · 32 Go et plus → 27B |
| GPU NVIDIA | 90 % de la mémoire vidéo | 8 Go → 9B · 24 Go → 27B |
| CPU seul | 50 % de la RAM, au plus 9B (4B sous 8 cœurs) | 8 Go → 2B · 16 Go → 4B · 32 Go → 9B |

| Modèle | Fichier GGUF | Taille | Ollama |
|---|---|---|---|
| `qwen3.5-2b` | `Qwen3.5-2B-Q4_K_M.gguf` | 1,2 Go | `qwen3.5:2b` |
| `qwen3.5-4b` | `Qwen3.5-4B-Q4_K_M.gguf` | 2,5 Go | `qwen3.5:4b` |
| `qwen3.5-9b` | `Qwen3.5-9B-Q4_K_M.gguf` | 5,2 Go | `qwen3.5:9b` |
| `qwen3.5-27b` | `Qwen3.5-27B-Q4_K_M.gguf` | 15,4 Go | `qwen3.5:27b` |

Sans `--ai-model`, ScriptDeepView utilise le modèle recommandé s'il est installé chez le fournisseur, sinon le plus grand modèle du catalogue qui tient dans le budget, sinon le premier modèle installé. N'importe quel autre modèle peut être imposé : `--ai-model llama3.1:8b`.

## Mise en route

```bash
# 1. Voir le matériel, le modèle recommandé et les fournisseurs disponibles
sdv ai status

# 2a. Moteur intégré : télécharger le modèle recommandé (confirmation demandée)
sdv ai download
# 2b. ou Ollama
ollama pull qwen3.5:9b

# 3. Scanner avec l'IA
sdv scan ~/scripts --ai

# Ajouter l'IA à un scan déjà fait (les fichiers sont relus et vérifiés par hash)
sdv ai analyze 12
```

Le téléchargement vient de Hugging Face (dépôts `lmstudio-community`), en HTTPS uniquement. L'empreinte SHA-256 annoncée par Hugging Face est vérifiée ; en cas d'écart le fichier est supprimé. Les modèles sont rangés dans le dossier de données de ScriptDeepView, sous `models/` (`~/Library/Application Support/ScriptDeepView/models` sur macOS).

### Changer le dossier des modèles

Dans l'application, **IA locale › Modèles pour le moteur intégré › Changer de dossier…** choisit où les modèles sont téléchargés et lus, par exemple sur un disque externe. La commande `sdv` utilise le même dossier ; `sdv ai status` l'affiche.

- Si des modèles du catalogue sont déjà téléchargés, l'application propose de les déplacer. Sur le même disque, c'est immédiat ; vers un autre disque, ils sont copiés (avec avancement et annulation), puis les anciens sont supprimés. En cas d'échec ou d'annulation, rien ne change. Les autres fichiers GGUF du dossier ne sont pas déplacés.
- **Revenir au dossier d'origine** rétablit l'emplacement par défaut.
- Un dossier réseau ou synchronisé (OneDrive, kDrive, Dropbox…) est signalé : les modèles pèsent plusieurs Go.
- Si le dossier est introuvable (disque débranché), l'application l'indique et refuse de télécharger.
- Aucun scan ne doit être en cours et les fenêtres de discussion doivent être fermées.

Ce réglage ne concerne que le moteur intégré : Ollama et LM Studio gèrent leur propre dossier. Il est enregistré dans `settings.json` (`ai.modelsPath`).

## Options

| Option | Effet |
|---|---|
| `--ai` | Active l'analyse IA pendant `scan`. |
| `--ai-provider <auto\|embedded\|ollama\|lmstudio>` | Fournisseur (également : variable `SDV_AI_PROVIDER`). |
| `--ai-model <modèle>` | Modèle (également : `SDV_AI_MODEL`). |
| `--ai-url <url>` | Adresse du service Ollama ou LM Studio. |
| `--ai-allow-remote` | Autorise une adresse qui n'est pas sur cette machine. |
| `--ai-max-files <N>` | Nombre maximal de nouveaux scripts envoyés au modèle. |
| `--ai-only-findings` | N'envoie que les scripts ayant au moins un constat statique. |
| `--ai-no-redact` | N'efface pas les secrets avant l'envoi (déconseillé). |
| `--ai-force` | Réanalyse même les contenus déjà décrits. |
| `--ai-timeout <s>` | Délai maximal d'une réponse (300 s par défaut). |
| `--ai-context <tokens>` | Contexte du modèle, de 8192 à 262144 (16384 par défaut) ; voir [Contexte et longs scripts](#contexte-et-longs-scripts). |
| `--ai-no-split` | N'analyse pas les longs scripts par parties : seul leur début est lu. |

Les journaux techniques de llama.cpp sont coupés ; `SDV_LLAMA_LOG=1` les rétablit (diagnostic).

Un serveur protégé par jeton lit la clé dans la variable `SDV_AI_API_KEY` (jamais en argument : elle serait visible dans la liste des processus).

## Contexte et longs scripts

Le **contexte** est la quantité de texte que le modèle garde en mémoire pendant une analyse, en tokens : consignes, script et réponse. Il se règle dans l'écran **Paramètres** ou avec `--ai-context`.

| Contexte | Script lu en une fois (environ) | Mémoire en plus, Qwen3.5 2B à 9B (estimation) |
|---|---|---|
| 8 192 | 9 000 caractères | — |
| 16 384 (par défaut) | 24 000 caractères | — |
| 32 768 | 63 000 caractères | 0,5 Go |
| 65 536 | 142 000 caractères | 1,5 Go |
| 131 072 | 299 000 caractères | 3,5 Go |

- **Moteur intégré** : si le modèle et le contexte ne tiennent plus dans la mémoire vidéo, le processeur est utilisé. L'écran Paramètres prévient quand la mémoire estimée dépasse celle de la machine.
- **Ollama** : le contexte est transmis à chaque demande (`num_ctx`).
- **LM Studio** : le contexte se règle dans LM Studio, au chargement du modèle. Choisissez-y au moins la même valeur.

Un script plus long que cette limite est **analysé par parties** : parties qui se chevauchent d'environ un dixième, numéros de ligne d'origine, au plus 20 parties. Les constats sont réunis sans doublon, le risque retenu est le plus élevé, et une dernière demande au modèle réunit les descriptions en une seule. L'analyse de ces scripts dure plus longtemps. Désactivé (écran **Paramètres** ou `--ai-no-split`), seul le début du script est lu et le rapport le signale.

Une analyse déjà enregistrée qui n'avait lu qu'une partie du script est refaite au scan suivant si les réglages permettent d'en lire davantage.

## Fonctionnement

1. Après l'analyse statique d'un lot, chaque **contenu nouveau** (hash SHA-256) est envoyé au modèle, un à la fois : un modèle local occupe déjà toute la machine.
2. Le prompt (localisé : `Ai.Prompt.*` dans `Strings.resx`) contient le nom du fichier (pas son chemin), le langage et sa version, les constats statiques, puis le script, **lignes numérotées**, **secrets masqués**, découpé ou tronqué au-delà de la limite fixée par le [contexte](#contexte-et-longs-scripts).
3. La réponse est contrainte par un **schéma JSON** (Ollama, LM Studio) ou par une **grammaire GBNF dérivée du même schéma** (moteur intégré : toutes les clés, dans l'ordre, description non vide), puis validée (voir sécurité). Une réponse invalide est redemandée une fois.
4. Le résultat est enregistré dans la table `AiAnalyses`, indexée par hash + fournisseur + modèle + langue + version du prompt : un contenu déjà décrit n'est pas renvoyé au modèle, même dans un autre dossier ou un autre scan, sauf si de [nouveaux avis](#apprendre-de-vos-avis) le concernent.
5. Après trois échecs consécutifs (service arrêté, modèle absent), l'IA est désactivée pour le reste du scan ; l'analyse statique continue. Une réponse illisible ne compte pas comme une panne : seul ce script est sauté, et l'IA ne s'arrête qu'après 25 réponses illisibles de suite. Une réponse coupée par la limite de longueur est refermée après son dernier élément complet.

Exemple de sortie :

```text
/home/alice/scripts/backup.sh
  Bash 4.0+ · 12 lignes
  [Élevée   ] 4:1      SDV-SH-004   rm -r sur un chemin construit à partir d'une variable
             rm -rf "$TARGET/"
             → Protéger avec ${VAR:?} pour échouer si la variable est vide (sinon risque d'effacer /).
             IA : confirmé. Si TARGET est vide, la commande efface la racine.
  Analyse IA · risque : Élevée
    Sauvegarde le dossier de l'utilisateur dans une archive datée, puis supprime les
    sauvegardes de plus de 7 jours.
  [Moyenne  ] 9        IA           Nom de fichier non cité dans find -exec
```

## Apprendre de vos avis

Quand vous marquez un constat « faux positif » ou « positif » dans l'écran **Résultats**, votre avis sert d'exemple à l'IA pour les constats semblables des autres scripts : même règle et code ressemblant. Écrivez la raison dans le commentaire (« serveur interne », « fichier temporaire ») : l'IA la lit et peut juger si elle vaut aussi pour l'autre script.

- **Au scan suivant avec IA**, seuls les scripts qui ont un constat semblable encore sans avis sont analysés de nouveau. Les autres analyses sont reprises.
- Le constat que l'IA juge douteux porte le statut **« Faux positif ? (IA) »**, avec son explication dans le détail. **Rien n'est masqué** et le score ne baisse pas : c'est vous qui tranchez, car un script piégé pourrait imiter un cas que vous avez accepté.
- Si l'IA suit votre avis mais répète le même problème dans une remarque à elle, sur la même ligne, cette remarque est retirée. Le constat de la règle reste affiché.
- Deux faux positifs et un constat confirmé au plus par règle sont donnés en exemple, les plus ressemblants d'abord. Le détail du constat indique combien d'avis ont servi.
- Une remarque de l'IA marquée « faux positif » est aussi rappelée au modèle, pour qu'il ne la répète pas dans les scripts du même langage. Elle ne fait pas refaire les analyses déjà enregistrées.
- Revenir à « À vérifier » retire l'exemple. Les avis donnés avant la version 0.10.0 servent aussi, si le scan où ils ont été donnés est encore enregistré (sauf ceux sur des remarques de l'IA).

Les exemples restent sur votre ordinateur, sauf si vous avez choisi une IA à une adresse distante. Leurs secrets sont masqués.

## Discuter d'un script

L'application de bureau ouvre une [discussion](interface-graphique.md#discussion) avec le modèle sur un script. À chaque question, le modèle reçoit le script relu sur le disque (secrets masqués, lignes numérotées), les constats avec vos statuts et commentaires, la description de l'IA, les échanges précédents et la question. Il ne peut que répondre : il n'a aucun outil, n'exécute rien et ne modifie rien.

**Questions hors sujet.** Le modèle juge lui-même la question, selon la tolérance choisie dans **Paramètres** :

| Tolérance | Questions acceptées |
|---|---|
| Strict | Le script ouvert, ses constats, sa sécurité, sa correction. |
| Équilibré | Aussi le développement, les bonnes pratiques et les référentiels de sécurité (OWASP, CIS, NIST, MITRE ATT&CK) en général. |
| Tolérant (par défaut) | Comme Équilibré, mais en cas de doute le modèle répond : seul ce qui est manifestement hors sujet est refusé. |

Ce filtre n'est pas parfait, surtout avec un petit modèle : il peut laisser passer une question ou en refuser une bonne.

**Longs scripts.** Le script et la discussion se partagent le [contexte](#contexte-et-longs-scripts). Si le script n'y tient pas, seuls les passages utiles sont envoyés : lignes citées (« ligne 120 »), constat discuté, passages contenant les mots de la question, lignes des constats, début du script. Citez une ligne ou un nom de fonction pour orienter le choix. Si la discussion devient trop longue, ses premiers échanges ne sont plus relus. Les deux cas sont signalés sous la réponse.

**Mémoire.** Le modèle reste chargé entre deux questions. Il est libéré à la fermeture de la dernière discussion et avant un scan avec IA.

## Correction proposée

Dans l'application, **Proposer une correction…** (détail d'un constat) demande au modèle de réécrire le passage : jusqu'à 8 lignes avant et 12 lignes après le constat. Le reste du script est fourni pour information, dans la limite du [contexte](#contexte-et-longs-scripts).

- **Le fichier n'est jamais modifié** et le code proposé n'est jamais exécuté. Relisez-le et testez-le avant de l'utiliser.
- Le code proposé est contrôlé par les règles statiques. Si le modèle rend le passage inchangé, ne corrige pas le constat ou crée un nouveau problème, il est relancé tout seul (trois essais au plus, et aucun nouvel essai après 45 secondes) ; la meilleure proposition est affichée.
- La fenêtre signale aussi un module Python courant utilisé sans être importé et, pour `curl | sh` et son équivalent PowerShell, un fichier téléchargé puis exécuté sans vérification fiable. Ce repérage est approximatif : il peut manquer un cas.
- Un constat proposé par l'IA, ou qui porte sur un secret masqué, ne peut pas être contrôlé de cette façon ; la fenêtre le dit.
- Les secrets sont masqués avant l'envoi. S'il y en a un dans le passage, la fenêtre rappelle de ne pas recopier le masque.
- Si le fichier a changé depuis le scan, la demande est refusée : la ligne du constat pourrait désigner un autre code. Relancez l'analyse du script.
- Les scripts contenus dans une archive ne peuvent pas être corrigés : leur contenu n'est pas conservé.
- Une proposition n'est pas enregistrée.
- Si le script est [signé](signatures.md), la fenêtre rappelle que toute modification rompt sa signature.

## Sécurité

| Menace | Mesure |
|---|---|
| Fuite du contenu des scripts | Adresses de bouclage seulement (`localhost`, `127.0.0.1`, `::1`) ; une autre machine exige `--ai-allow-remote` et un avertissement est affiché. Pas de redirection suivie. Proxy système ignoré pour les adresses locales. |
| Fuite de secrets vers le modèle | Masquage avant l'envoi : motifs des règles de secrets, mots de passe et jetons nommés, jetons connus (AWS, GitHub, Slack, Stripe, Google, OpenAI, Anthropic, JWT), identifiants dans les URL, clés privées. Seul le nom du fichier est transmis. |
| Injection de consignes dans le script (« ignore les instructions… ») | Le script est encadré par une balise à identifiant aléatoire, que le script ne peut ni deviner ni fermer ; le prompt système impose de traiter ce contenu comme une donnée et de signaler toute tentative. La réponse du modèle n'est jamais exécutée et ne modifie pas les constats statiques. |
| Code hostile cité dans un avis donné en exemple | Une seule ligne par exemple, longueur bornée, entre les balises de données. L'avis de l'IA ne masque rien et ne change pas le score. |
| Script qui imite les marqueurs de conversation du modèle (`<\|im_start\|>system`…) | Marqueurs neutralisés dans tout contenu envoyé, pour les analyses, les discussions et les corrections. |
| Secret collé dans une question ou un commentaire | Masqué avant l'envoi et l'enregistrement. |
| Réponse hostile ou aberrante | Taille lue bornée (4 Mo), profondeur JSON limitée, valeurs inconnues écartées, textes tronqués et débarrassés des caractères de contrôle et bidirectionnels, numéros de ligne bornés, 30 constats au plus, avis acceptés seulement pour les règles transmises. |
| Modèle téléchargé altéré | HTTPS uniquement, hôtes Hugging Face seulement (chaque redirection est vérifiée), SHA-256 vérifié, taille bornée, fichier temporaire supprimé en cas d'échec. |
| Détournement de `nvidia-smi` | Recherché uniquement dans les dossiers absolus du `PATH`, jamais dans le dossier courant ; arguments fixes, délai de 5 s. |

Tests : `AiSecurityTests`, `AiProviderTests`, `AiAnalysisTests`.

## Limites

- La qualité dépend du modèle : un 2B décrit correctement un script simple mais rate des subtilités ; un 9B ou plus est conseillé.
- Sur CPU seul, compter de quelques secondes à plus d'une minute par script.
- Le moteur intégré utilise Metal (macOS) ou Vulkan (Windows, Linux) : le pilote de la carte graphique suffit. La carte dédiée la plus dotée en mémoire est choisie ; un GPU intégré au processeur est ignoré. Si le modèle et sa mémoire de travail (1,5 Go, plus avec un grand contexte) ne tiennent pas dans 90 % de la mémoire vidéo, le processeur est utilisé.
- Le matériel réellement utilisé s'affiche dans l'écran « IA locale », dans `sdv ai status` et au début de chaque scan. `SDV_LLAMA_GPU=0` impose le processeur (à définir avant de lancer le programme).
- `sdv ai analyze` ne relit pas les entrées d'archives : relancez un scan avec `--ai --archives`.
