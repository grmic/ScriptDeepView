# Signature des scripts PowerShell

Un script PowerShell peut porter une signature numérique (Authenticode), ajoutée à la fin du fichier par `Set-AuthenticodeSignature`. ScriptDeepView la contrôle à chaque scan, sur Windows, macOS et Linux, y compris pour un script contenu dans une archive. PowerShell n'est pas nécessaire et rien n'est exécuté.

Deux questions distinctes :

1. **Le contenu est-il celui qui a été signé ?** La réponse est la même sur tous les ordinateurs.
2. **L'éditeur est-il reconnu ?** Cela dépend des autorités installées sur l'ordinateur. Mac et Linux ne connaissent pas toutes celles de Windows, notamment celles de Microsoft : la signature d'un script de Microsoft y est donc souvent « Non vérifiable ». Pour trancher, faites le scan sur un PC Windows.

| État | Signification |
|---|---|
| Valide | Contenu intact, éditeur reconnu par cet ordinateur. |
| Non vérifiable | Contenu intact, mais cet ordinateur ne connaît pas l'autorité qui garantit l'éditeur. Le nom affiché n'est pas une preuve. |
| Auto-signé | Contenu intact, mais le certificat n'est garanti que par lui-même : n'importe quel nom peut y figurer. |
| Expirée | Contenu intact, certificat expiré, sans horodatage reconnu qui prouve une signature antérieure. |
| Certificat refusé | Cet ordinateur refuse le certificat, ou il n'est pas prévu pour signer du code. |
| Fins de ligne | Seules les fins de ligne ont changé (Git ou transfert, souvent). Le code est le même, mais Windows refusera la signature. |
| Rompue | Le contenu a changé, ou du texte suit la signature. |
| Invalide | Signature abîmée ou fausse. |
| Non signé | Le fichier ne contient pas de signature. |

« Rompue » et « Invalide » donnent un constat de sécurité (`SDV-PS-013`, gravité moyenne), compté dans le score de risque. Les autres états sont affichés sans constat : un script non signé n'est pas un défaut.

Une signature valide dit **qui** a signé et que rien n'a changé depuis. Elle ne dit pas que le script est sans danger : ses autres constats restent affichés.

## Où la voir

- Écran **Résultats** : colonne **Signature** de l'onglet **Scripts**, et phrase complète dans le détail d'un constat. La recherche trouve aussi l'état (« rompue »).
- Rapport HTML, console (`sdv show`) et JSON (`signature` : `status`, `signer`, `issuer`, `thumbprint`, `timestampUtc`).

Les scans faits avant la version 0.10.0 n'ont pas cette information : relancez un scan.

## Limites

- **Révocation non contrôlée** : l'application n'interroge pas Internet. Un certificat volé puis révoqué par son autorité peut donc paraître valide.
- **Catalogues Windows** : beaucoup de scripts livrés avec Windows sont signés par un catalogue séparé, et non dans le fichier. Ils apparaissent « Non signé », alors que `Get-AuthenticodeSignature` les reconnaît sur Windows.
- L'état est celui du jour du scan, sur l'ordinateur qui l'a fait.
- Un script sans marque d'encodage et avec des accents est contrôlé avec les codages régionaux courants de Windows. Windows, lui, n'utilise que le codage du PC et peut le refuser ([explication de Microsoft](https://learn.microsoft.com/en-us/troubleshoot/windows-client/system-management-components/signed-powershell-script-fails-hash-mismatch)).

## Fonctionnement

`SignatureVerifier` (`src/ScriptDeepView.Core/Signatures`) lit le bloc `# SIG #`, vérifie la signature CMS, recalcule l'empreinte du contenu converti en UTF-16, puis construit la chaîne de certificats avec les autorités du système. Les lignes encodées du bloc ne sont ni envoyées à l'IA, ni affichées dans l'aperçu, sauf si du code s'y cache.
