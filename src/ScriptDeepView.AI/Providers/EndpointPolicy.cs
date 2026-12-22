using System.Net;

namespace ScriptDeepView.AI.Providers;

/// <summary>
/// Validation des adresses de fournisseurs. Le contenu des scripts (potentiellement sensible) ne doit pas quitter la machine
/// sans accord explicite : par défaut, seules les adresses de bouclage sont acceptées.
/// </summary>
public static class EndpointPolicy
{
    /// <summary>Valide et normalise l'adresse. Lève <see cref="ArgumentException"/> si elle est refusée.</summary>
    /// <param name="url">Adresse de base (ex. <c>http://localhost:11434</c>).</param>
    /// <param name="allowRemote">Autorise une machine distante (option explicite de l'utilisateur).</param>
    public static Uri Validate(string url, bool allowRemote)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            throw new ArgumentException($"Adresse invalide : {url}", nameof(url));
        }

        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
        {
            throw new ArgumentException($"Seuls http et https sont acceptés : {uri.Scheme}", nameof(url));
        }

        if (!string.IsNullOrEmpty(uri.UserInfo))
        {
            throw new ArgumentException("Les identifiants dans l'adresse ne sont pas acceptés.", nameof(url));
        }

        if (!string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
        {
            throw new ArgumentException("L'adresse ne doit contenir ni paramètres ni fragment.", nameof(url));
        }

        if (!allowRemote && !IsLoopback(uri))
        {
            throw new ArgumentException($"Adresse non locale refusée : {uri.Host}. Utilisez --ai-allow-remote pour l'autoriser.", nameof(url));
        }

        // Base toujours terminée par « / » pour que les chemins relatifs s'y ajoutent.
        var text = uri.GetLeftPart(UriPartial.Path);
        return new Uri(text.EndsWith('/') ? text : text + "/");
    }

    /// <summary>Vrai pour <c>localhost</c> et les adresses de bouclage IPv4/IPv6 (pas de résolution DNS).</summary>
    public static bool IsLoopback(Uri uri)
    {
        if (uri.IsLoopback && string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var host = uri.Host.Trim('[', ']');
        return IPAddress.TryParse(host, out var ip) && IPAddress.IsLoopback(ip);
    }
}
