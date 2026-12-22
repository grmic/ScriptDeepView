using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using ScriptDeepView.Application;
using ScriptDeepView.Desktop.Localization;

namespace ScriptDeepView.Desktop.Views;

/// <summary>Fenêtre « À propos » : nom, version, auteur.</summary>
public sealed class AboutWindow : Window
{
    public AboutWindow()
    {
        Title = Loc.Get("About.Title");
        Width = 460;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var close = new Button { Content = Loc.Get("About.Close"), IsDefault = true, IsCancel = true, HorizontalAlignment = HorizontalAlignment.Right, MinWidth = 90, HorizontalContentAlignment = HorizontalAlignment.Center };
        close.Click += (_, _) => Close();

        Content = new StackPanel
        {
            Margin = new Thickness(24),
            Spacing = 8,
            Children =
            {
                new TextBlock { Text = "ScriptDeepView", FontSize = 22, FontWeight = FontWeight.Bold },
                new TextBlock { Text = VersionText, FontWeight = FontWeight.SemiBold },
                new TextBlock { Text = Loc.Get("About.Author") },
                new TextBlock { Text = Loc.Get("About.Description"), TextWrapping = TextWrapping.Wrap, Opacity = 0.8, Margin = new Thickness(0, 6, 0, 0) },
                new TextBlock
                {
                    Text = Loc.Format("About.Runtime", Environment.Version, RuntimeInformation.OSDescription, RuntimeInformation.OSArchitecture),
                    FontSize = 12,
                    Opacity = 0.6,
                    TextWrapping = TextWrapping.Wrap,
                },
                close,
            },
        };
    }

    /// <summary>« Version 0.3.0 » (numéro de l'assembly, partagé avec la CLI).</summary>
    public static string VersionText => Loc.Format("About.Version", ScanService.ToolVersion);
}
