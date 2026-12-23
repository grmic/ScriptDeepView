using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using ScriptDeepView.Desktop.Localization;
using ScriptDeepView.Desktop.ViewModels;

namespace ScriptDeepView.Desktop.Views;

/// <summary>
/// Menu de l'application dans la barre des menus de macOS, qui en impose un. Il remplace celui d'Avalonia (« About Avalonia », textes en
/// anglais) ; les éléments par défaut sont désactivés dans <see cref="Program"/>.
/// </summary>
internal static class MacApplicationMenu
{
    public static NativeMenu Create(IClassicDesktopStyleApplicationLifetime desktop)
    {
        var about = new NativeMenuItem(Loc.Get("About.Title"));
        about.Click += (_, _) =>
        {
            // Ce menu reste actif quand une fenêtre est ouverte par-dessus : ne pas en empiler une seconde.
            if (desktop.MainWindow is { OwnedWindows.Count: 0, DataContext: MainWindowViewModel vm })
            {
                vm.ShowAboutCommand.Execute(null);
            }
        };

        var hide = new NativeMenuItem(Loc.Get("Menu.Hide")) { Gesture = new KeyGesture(Key.H, KeyModifiers.Meta) };
        hide.Click += (_, _) => (Avalonia.Application.Current?.TryGetFeature(typeof(IActivatableLifetime)) as IActivatableLifetime)?.TryEnterBackground();

        // Passe par la fermeture normale de la fenêtre : un commentaire en cours de saisie est enregistré.
        var quit = new NativeMenuItem(Loc.Get("Menu.Quit")) { Gesture = new KeyGesture(Key.Q, KeyModifiers.Meta) };
        quit.Click += (_, _) => desktop.TryShutdown();

        return [about, new NativeMenuItemSeparator(), hide, new NativeMenuItemSeparator(), quit];
    }
}
