using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using ScriptDeepView.Desktop.ViewModels;

namespace ScriptDeepView.Desktop.Views;

public sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DropEvent, OnDrop);
    }

    /// <summary>Menu Aide → À propos (événement : les éléments de menu natifs ne portent pas de contexte de liaison fiable).</summary>
    private void OnAbout(object? sender, EventArgs e)
    {
        if (DataContext is MainWindowViewModel vm)
        {
            vm.ShowAboutCommand.Execute(null);
        }
    }

    /// <summary>Glisser-déposer de dossiers ou de fichiers : ajoutés aux emplacements à scanner.</summary>
    private void OnDrop(object? sender, DragEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm || e.DataTransfer.TryGetFiles() is not { } items)
        {
            return;
        }

        vm.Scan.AddPaths(items.Select(i => i.TryGetLocalPath()).OfType<string>());
        vm.Navigate(vm.Scan, reload: false);
    }
}
