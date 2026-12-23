namespace ScriptDeepView.Core.Signatures;

/// <summary>Résultat du contrôle de la signature d'un script. Enregistré par son nom dans la base.</summary>
public enum SignatureStatus
{
    /// <summary>Le fichier ne contient pas de signature.</summary>
    NotSigned = 0,

    /// <summary>Contenu intact, et éditeur reconnu par cet ordinateur.</summary>
    Valid = 1,

    /// <summary>Contenu intact, mais cet ordinateur ne connaît pas l'autorité qui garantit l'éditeur.</summary>
    Unverified = 2,

    /// <summary>Contenu intact, mais le certificat n'est garanti que par lui-même : n'importe quel nom peut y figurer.</summary>
    SelfSigned = 3,

    /// <summary>Contenu intact, mais certificat expiré, sans horodatage reconnu qui prouve une signature antérieure.</summary>
    Expired = 4,

    /// <summary>Certificat refusé par cet ordinateur, ou non prévu pour signer du code.</summary>
    Refused = 5,

    /// <summary>Seules les fins de ligne ont changé depuis la signature (Git, transfert…). Windows refuse cette signature.</summary>
    LineEndingsChanged = 6,

    /// <summary>Le contenu a changé depuis la signature.</summary>
    Altered = 7,

    /// <summary>Signature illisible ou fausse.</summary>
    Invalid = 8,
}

/// <summary>Signature d'un script PowerShell.</summary>
/// <param name="Status">Résultat du contrôle.</param>
/// <param name="Signer">Nom inscrit dans le certificat. Il n'est garanti que si <see cref="Status"/> vaut <see cref="SignatureStatus.Valid"/>.</param>
/// <param name="Issuer">Autorité inscrite dans le certificat.</param>
/// <param name="Thumbprint">Empreinte SHA-1 du certificat, telle que Windows l'affiche.</param>
/// <param name="TimestampUtc">Date de signature, si un horodatage reconnu par cet ordinateur la prouve.</param>
public sealed record ScriptSignature(SignatureStatus Status, string? Signer = null, string? Issuer = null, string? Thumbprint = null, DateTime? TimestampUtc = null)
{
    /// <summary>Règle qui signale une signature rompue. Le calcul suffit : l'IA n'a pas d'avis à donner dessus.</summary>
    public const string RuleId = "SDV-PS-013";

    public static ScriptSignature None { get; } = new(SignatureStatus.NotSigned);

    /// <summary>La signature ne correspond plus au contenu. Ne dépend que du fichier, jamais de l'ordinateur ni de la date.</summary>
    public bool IsBroken => Status is SignatureStatus.Altered or SignatureStatus.Invalid;
}
