using ScriptDeepView.Storage;

namespace ScriptDeepView.Application.Settings;

/// <summary>Base désignée par les réglages, commune à l'application de bureau et à la commande <c>sdv</c>.</summary>
public static class DatabaseLocation
{
    /// <summary>Base configurée, sinon <paramref name="defaultPath"/>.</summary>
    public static string Resolve(AppSettings settings, string defaultPath) => settings.Database.Path ?? defaultPath;

    /// <summary>
    /// Ouvre la base. Si son dossier a été choisi et n'existe plus (disque débranché…), refuse au lieu d'en créer une vide.
    /// </summary>
    /// <exception cref="DatabaseException">Dossier configuré absent.</exception>
    public static Task<ScanStore> OpenAsync(AppSettings settings, string defaultPath, CancellationToken ct = default)
    {
        var path = Resolve(settings, defaultPath);
        if (settings.Database.Path is not null && !Directory.Exists(Path.GetDirectoryName(path)))
        {
            throw new DatabaseException(DatabaseProblem.FolderMissing, path);
        }

        return ScanStore.OpenAsync(path, ct);
    }
}
