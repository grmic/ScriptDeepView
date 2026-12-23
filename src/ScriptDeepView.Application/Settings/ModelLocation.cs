using ScriptDeepView.AI.Models;

namespace ScriptDeepView.Application.Settings;

/// <summary>Dossier des modèles désigné par les réglages, commun à l'application de bureau et à la commande <c>sdv</c>.</summary>
public static class ModelLocation
{
    /// <summary>Dossier configuré, sinon <paramref name="defaultFolder"/>.</summary>
    public static string Resolve(AppSettings settings, string defaultFolder) => settings.Ai.ModelsPath ?? defaultFolder;

    /// <summary>Dossier en service pour l'utilisateur.</summary>
    public static string Current() => Resolve(AppSettingsStore.Load(AppSettingsStore.DefaultPath), ModelDownloader.DefaultModelsDirectory);

    /// <summary>Vrai si le dossier choisi n'existe plus (disque débranché…) : il ne faut pas le recréer ailleurs.</summary>
    public static bool IsMissing(string folder, string defaultFolder) => folder != defaultFolder && !Directory.Exists(folder);
}
