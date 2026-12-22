using ScriptDeepView.Core.Localization;

namespace ScriptDeepView.Storage;

/// <summary>Raison du refus d'une base ou d'une sauvegarde. Le texte affiché est dans les ressources (<c>Enum.DatabaseProblem.*</c>).</summary>
public enum DatabaseProblem
{
    /// <summary>Fichier absent.</summary>
    NotFound,

    /// <summary>Dossier configuré absent (disque débranché…) : aucune base vide n'est créée à la place.</summary>
    FolderMissing,

    /// <summary>Ni une base SQLite, ni une sauvegarde chiffrée.</summary>
    NotADatabase,

    TooLarge,

    /// <summary>Base SQLite d'un autre logiciel.</summary>
    Foreign,

    /// <summary>Base créée par une version plus récente.</summary>
    Newer,

    /// <summary>Déclencheur, vue, table ou définition que ScriptDeepView ne crée pas.</summary>
    UnexpectedSchema,

    Corrupt,

    /// <summary>Valeurs que l'application ne peut pas lire (type, énumération, date, taille).</summary>
    InvalidData,

    /// <summary>Écriture interrompue, à terminer avec l'application d'origine.</summary>
    Interrupted,

    /// <summary>Mot de passe incorrect, ou en-tête modifié : indiscernables.</summary>
    WrongPassword,

    EncryptedFileDamaged,

    /// <summary>Base ouverte par un autre programme.</summary>
    InUse,

    /// <summary>Une base existe déjà à destination.</summary>
    AlreadyExists,

    SameLocation,

    /// <summary>L'emplacement n'a pas pu être écrit dans le fichier de réglages.</summary>
    SettingsNotSaved,
}

/// <summary>Opération refusée sur un fichier de base. Dérive d'<see cref="IOException"/> : traitée comme les autres erreurs de fichier.</summary>
public sealed class DatabaseException : IOException
{
    public DatabaseException(DatabaseProblem problem, string? detail = null, Exception? inner = null)
        : base(Describe(problem, detail), inner) => Problem = problem;

    public DatabaseProblem Problem { get; }

    private static string Describe(DatabaseProblem problem, string? detail) =>
        Strings.ForEnum(problem) + (string.IsNullOrEmpty(detail) ? string.Empty : $" ({detail})");
}
