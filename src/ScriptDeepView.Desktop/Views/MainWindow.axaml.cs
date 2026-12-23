using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using ScriptDeepView.Desktop.Localization;
using ScriptDeepView.Desktop.ViewModels;

namespace ScriptDeepView.Desktop.Views;

public sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        if (OperatingSystem.IsMacOS())
        {
            RemoveAboutFromHelp();
        }

        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DropEvent, OnDrop);
    }

    /// <summary>Sur Mac, « À propos » est déjà dans le menu de l'application (<see cref="MacApplicationMenu"/>).</summary>
    internal void RemoveAboutFromHelp()
    {
        var help = NativeMenu.GetMenu(this)!.Items.OfType<NativeMenuItem>().Single().Menu!;
        help.Items.Remove(help.Items.OfType<NativeMenuItem>().Single(i => i.Header == Loc.Get("Menu.About")));
    }

    /// <summary>Un commentaire saisi juste avant la fermeture est encore enregistré (attente bornée si la base est occupée).</summary>
    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm)
        {
            try
            {
                Task.Run(vm.Results.WritePendingAsync).Wait(TimeSpan.FromSeconds(3));
            }
            catch (AggregateException)
            {
                // Base inaccessible : ne pas empêcher la fermeture.
            }
        }

        base.OnClosing(e);
    }

    /// <summary>Menu Aide → À propos (événement : les éléments de menu natifs ne portent pas de contexte de liaison fiable).</summary>
    private void OnAbout(object? sender, EventArgs e)
    {
        if (DataContext is MainWindowViewModel vm)
        {
            vm.ShowAboutCommand.Execute(null);
        }
    }

    /// <summary>Menu Aide → Rechercher une mise à jour.</summary>
    private void OnUpdate(object? sender, EventArgs e)
    {
        if (DataContext is MainWindowViewModel vm)
        {
            vm.ShowUpdateCommand.Execute(null);
        }
    }

    /// <summary>Menu Aide → Quitter : fermeture normale de la fenêtre, un commentaire en cours de saisie est enregistré.</summary>
    private void OnQuit(object? sender, EventArgs e) => Close();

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
