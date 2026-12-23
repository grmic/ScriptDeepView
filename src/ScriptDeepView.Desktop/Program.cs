using System.Globalization;
using Avalonia;
using ScriptDeepView.Application.Settings;
using ScriptDeepView.Core.Localization;

namespace ScriptDeepView.Desktop;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // Langue : réglage de l'utilisateur, sinon celle du système (français par défaut si elle n'est pas traduite).
        var culture = AppSettingsStore.Load(AppSettingsStore.DefaultPath).Culture;
        if (culture is not null)
        {
            Strings.Culture = CultureInfo.GetCultureInfo(culture);
            CultureInfo.CurrentUICulture = Strings.Culture;
        }

        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    /// <summary>Configuration Avalonia (utilisée aussi par le concepteur visuel de l'IDE).</summary>
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .With(new MacOSPlatformOptions { DisableDefaultApplicationMenuItems = true })
            .LogToTrace();
}
