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

    /// <summary>Fenêtre « À propos ».</summary>
    Task ShowAboutAsync();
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

    public int AboutShown { get; private set; }

    public Task ShowAboutAsync()
    {
        AboutShown++;
        return Task.CompletedTask;
    }

    public Task CopyToClipboardAsync(string text)
    {
        Clipboard = text;
        return Task.CompletedTask;
    }
}
