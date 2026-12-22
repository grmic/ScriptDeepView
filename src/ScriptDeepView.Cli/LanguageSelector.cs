using System.Globalization;
using ScriptDeepView.Core.Localization;

namespace ScriptDeepView.Cli;

/// <summary>Choix de la langue de l'interface : option <c>--lang</c>, puis variable <c>SDV_LANG</c>, puis français.</summary>
internal static class LanguageSelector
{
    public static CultureInfo Resolve(IReadOnlyList<string> args, string? environment)
    {
        string? requested = null;
        for (var i = 0; i < args.Count; i++)
        {
            if (args[i] is "--lang" or "-l" && i + 1 < args.Count)
            {
                requested = args[i + 1];
            }
            else if (args[i].StartsWith("--lang=", StringComparison.Ordinal))
            {
                requested = args[i]["--lang=".Length..];
            }
        }

        requested ??= environment;
        if (!string.IsNullOrWhiteSpace(requested))
        {
            var neutral = requested.Split('-', '_')[0].ToLowerInvariant();
            if (Strings.SupportedCultures.Contains(neutral))
            {
                return CultureInfo.GetCultureInfo(neutral);
            }
        }

        return CultureInfo.GetCultureInfo("fr");
    }
}
