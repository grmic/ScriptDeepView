using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using ScriptDeepView.Desktop.Localization;
using ScriptDeepView.Desktop.ViewModels;
using ScriptDeepView.Desktop.Views;

namespace ScriptDeepView.Desktop.Services;

/// <summary>Boîtes de dialogue natives (sélecteurs de fichiers du système) et confirmation intégrée.</summary>
public sealed class AvaloniaDialogService(Window owner) : IDialogService
{
    public async Task<IReadOnlyList<string>> PickFoldersAsync(string title)
    {
        var folders = await owner.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title, AllowMultiple = true });
        return [.. folders.Select(f => f.TryGetLocalPath()).OfType<string>()];
    }

    public async Task<IReadOnlyList<string>> PickFilesAsync(string title)
    {
        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = title, AllowMultiple = true });
        return [.. files.Select(f => f.TryGetLocalPath()).OfType<string>()];
    }

    public async Task<string?> SaveFileAsync(string title, string suggestedName, string extension)
    {
        var file = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = suggestedName,
            DefaultExtension = extension,
            ShowOverwritePrompt = true,
            FileTypeChoices = [new FilePickerFileType(extension.ToUpperInvariant()) { Patterns = [$"*.{extension}"] }],
        });
        return file?.TryGetLocalPath();
    }

    public Task<bool> ConfirmAsync(string title, string message) =>
        new ConfirmDialog(title, message, Loc.Get("Dialog.Yes"), Loc.Get("Dialog.No")).ShowDialog<bool>(owner);

    private readonly Dictionary<ChatViewModel, ChatWindow> _chats = [];

    public void ShowChat(ChatViewModel chat, Action closed)
    {
        if (_chats.TryGetValue(chat, out var open))
        {
            if (open.WindowState == WindowState.Minimized)
            {
                open.WindowState = WindowState.Normal;
            }

            open.Activate();
            return;
        }

        // Sans propriétaire : la fenêtre principale peut passer devant pour consulter les constats.
        var window = new ChatWindow { DataContext = chat };
        _chats[chat] = window;
        window.Closed += (_, _) =>
        {
            _chats.Remove(chat);
            closed();
        };
        window.Show();
    }

    public Task<bool> AskIgnoreRuleAsync(IgnoreRuleViewModel ignore) => new IgnoreRuleWindow { DataContext = ignore }.ShowDialog<bool>(owner);

    public Task ShowFixAsync(FixViewModel fix) => new FixWindow { DataContext = fix }.ShowDialog(owner);

    public Task ShowAboutAsync() => new AboutWindow().ShowDialog(owner);

    public Task<string?> AskPasswordAsync(string title, string message, string? error) =>
        new PasswordDialog(title, message, error).ShowDialog<string?>(owner);

    public Task ShowUpdateAsync(UpdateViewModel update) => new UpdateWindow { DataContext = update }.ShowDialog(owner);

    public Task OpenFolderAsync(string folder) => owner.Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(folder));

    public Task OpenPageAsync(Uri page) => owner.Launcher.LaunchUriAsync(page);

    public async Task CopyToClipboardAsync(string text)
    {
        if (owner.Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(text);
        }
    }
}
