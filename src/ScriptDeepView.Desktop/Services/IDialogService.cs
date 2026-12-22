using ScriptDeepView.Desktop.ViewModels;

namespace ScriptDeepView.Desktop.Services;

/// <summary>Boîtes de dialogue du système, derrière une interface pour garder les vues-modèles testables.</summary>
public interface IDialogService
{
    /// <summary>Choix d'un ou plusieurs dossiers ; liste vide si l'utilisateur annule.</summary>
    Task<IReadOnlyList<string>> PickFoldersAsync(string title);

    /// <summary>Choix d'un ou plusieurs fichiers ; liste vide si l'utilisateur annule.</summary>
    Task<IReadOnlyList<string>> PickFilesAsync(string title);

    /// <summary>Choix d'un fichier à enregistrer ; <c>null</c> si l'utilisateur annule.</summary>
    Task<string?> SaveFileAsync(string title, string suggestedName, string extension);

    /// <summary>Question oui/non.</summary>
    Task<bool> ConfirmAsync(string title, string message);

    /// <summary>Copie un texte dans le presse-papiers.</summary>
    Task CopyToClipboardAsync(string text);

    /// <summary>Ouvre une discussion dans sa propre fenêtre, ou ramène au premier plan celle déjà ouverte. <paramref name="closed"/> est appelé à sa fermeture.</summary>
    void ShowChat(ChatViewModel chat, Action closed);

    /// <summary>Fenêtre « Ignorer cette règle » ; faux si l'utilisateur annule.</summary>
    Task<bool> AskIgnoreRuleAsync(IgnoreRuleViewModel ignore);

    /// <summary>Fenêtre « Correction proposée » ; se termine à sa fermeture.</summary>
    Task ShowFixAsync(FixViewModel fix);

    /// <summary>Fenêtre « À propos ».</summary>
    Task ShowAboutAsync();

    /// <summary>Saisie d'un mot de passe ; <c>null</c> si l'utilisateur annule. <paramref name="error"/> explique un premier refus.</summary>
    Task<string?> AskPasswordAsync(string title, string message, string? error);

    /// <summary>Fenêtre « Rechercher une mise à jour ».</summary>
    Task ShowUpdateAsync(UpdateViewModel update);

    /// <summary>Ouvre un dossier dans l'explorateur de fichiers du système.</summary>
    Task OpenFolderAsync(string folder);

    /// <summary>Ouvre une page web dans le navigateur.</summary>
    Task OpenPageAsync(Uri page);
}

/// <summary>Implémentation sans interface (tests, exécution sans fenêtre) : annule tout, confirme selon <see cref="ConfirmResult"/>.</summary>
public sealed class NullDialogService : IDialogService
{
    public bool ConfirmResult { get; set; }

    public IReadOnlyList<string> Folders { get; set; } = [];

    public IReadOnlyList<string> Files { get; set; } = [];

    public string? SavePath { get; set; }

    public string? SuggestedName { get; private set; }

    public string? Clipboard { get; private set; }

    public Task<IReadOnlyList<string>> PickFoldersAsync(string title) => Task.FromResult(Folders);

    public Task<IReadOnlyList<string>> PickFilesAsync(string title) => Task.FromResult(Files);

    public Task<string?> SaveFileAsync(string title, string suggestedName, string extension)
    {
        SuggestedName = suggestedName;
        return Task.FromResult(SavePath);
    }

    public Task<bool> ConfirmAsync(string title, string message) => Task.FromResult(ConfirmResult);

    public List<(ChatViewModel Chat, Action Closed)> Chats { get; } = [];

    public void ShowChat(ChatViewModel chat, Action closed) => Chats.Add((chat, closed));

    /// <summary>Réponse simulée à « Ignorer cette règle » ; <c>null</c> = annuler.</summary>
    public Func<IgnoreRuleViewModel, bool>? IgnoreAnswer { get; set; }

    public Task<bool> AskIgnoreRuleAsync(IgnoreRuleViewModel ignore) => Task.FromResult(IgnoreAnswer?.Invoke(ignore) ?? false);

    /// <summary>Déroulement simulé de la fenêtre « Correction proposée ».</summary>
    public Func<FixViewModel, Task>? FixShown { get; set; }

    public Task ShowFixAsync(FixViewModel fix) => FixShown?.Invoke(fix) ?? Task.CompletedTask;

    public int AboutShown { get; private set; }

    public Task ShowAboutAsync()
    {
        AboutShown++;
        return Task.CompletedTask;
    }

    /// <summary>Mots de passe donnés à chaque demande ; annule quand il n'y en a plus.</summary>
    public Queue<string> Passwords { get; } = new();

    public string? PasswordError { get; private set; }

    public Task<string?> AskPasswordAsync(string title, string message, string? error)
    {
        PasswordError = error;
        return Task.FromResult(Passwords.TryDequeue(out var password) ? password : null);
    }

    public Task ShowUpdateAsync(UpdateViewModel update) => Task.CompletedTask;

    public string? OpenedFolder { get; private set; }

    public Task OpenFolderAsync(string folder)
    {
        OpenedFolder = folder;
        return Task.CompletedTask;
    }

    public Task OpenPageAsync(Uri page) => Task.CompletedTask;

    public Task CopyToClipboardAsync(string text)
    {
        Clipboard = text;
        return Task.CompletedTask;
    }
}
