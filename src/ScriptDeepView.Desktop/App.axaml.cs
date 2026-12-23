using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using ScriptDeepView.Desktop.Services;
using ScriptDeepView.Desktop.ViewModels;
using ScriptDeepView.Desktop.Views;

namespace ScriptDeepView.Desktop;

public sealed class App : Avalonia.Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        ColumnResizing.Register();
        if (OperatingSystem.IsMacOS() && ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // Dès l'initialisation : sans menu à ce moment, Avalonia installe le sien.
            Avalonia.Controls.NativeMenu.SetMenu(this, MacApplicationMenu.Create(desktop));
        }
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // Les fenêtres de discussion se ferment avec la fenêtre principale.
            desktop.ShutdownMode = Avalonia.Controls.ShutdownMode.OnMainWindowClose;
            var window = new MainWindow();
            window.DataContext = new MainWindowViewModel(AppEnvironment.CreateDefault(), new AvaloniaDialogService(window));
            desktop.MainWindow = window;
        }

        base.OnFrameworkInitializationCompleted();
    }
}
