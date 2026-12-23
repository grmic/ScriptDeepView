using ScriptDeepView.AI;
using ScriptDeepView.AI.Analysis;
using ScriptDeepView.AI.Embedded;
using ScriptDeepView.AI.Hardware;
using ScriptDeepView.AI.Models;
using ScriptDeepView.Analyzers;
using ScriptDeepView.Core.Localization;

namespace ScriptDeepView.Application;

/// <summary>Préférences d'analyse IA, communes à la CLI, à l'application de bureau et à une future interface web.</summary>
/// <param name="Provider"><c>auto</c> (premier disponible : moteur intégré avec un modèle, Ollama, LM Studio), <c>embedded</c>, <c>ollama</c> ou <c>lmstudio</c>.</param>
/// <param name="Model">Modèle demandé ; <c>null</c> = modèle recommandé s'il est installé, sinon le premier disponible.</param>
/// <param name="Url">Adresse du service (Ollama, LM Studio) ; ignorée en mode <c>auto</c>.</param>
/// <param name="AllowRemote">Autorise une adresse non locale (le contenu des scripts quitte alors la machine).</param>
public sealed record AiPreferences(string Provider = "auto", string? Model = null, string? Url = null, bool AllowRemote = false)
{
    public int? MaxFiles { get; init; }

    public bool OnlyWithFindings { get; init; }

    /// <summary>Envoie les secrets en clair au modèle (déconseillé).</summary>
    public bool NoRedact { get; init; }

    public bool Force { get; init; }

    /// <summary>Contexte demandé au modèle, en jetons : un contexte plus grand lit de plus longs scripts, mais demande plus de mémoire.</summary>
    public int ContextLength { get; init; } = ContextBudget.Default;

    /// <summary>Analyse par parties les scripts trop longs pour le contexte ; sinon, seul leur début est lu.</summary>
    public bool SplitLongScripts { get; init; } = true;

    public TimeSpan Timeout { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>Dossier des modèles du moteur intégré ; <c>null</c> = dossier par défaut.</summary>
    public string? ModelsDirectory { get; init; }
}

/// <summary>Résultat de la préparation de l'IA : options prêtes, ou message d'erreur localisé.</summary>
/// <param name="Options">Options d'analyse ; <c>null</c> si l'IA est indisponible.</param>
/// <param name="Error">Erreur localisée si <see cref="Options"/> est <c>null</c>.</param>
/// <param name="Hint">Conseil localisé accompagnant l'erreur.</param>
/// <param name="Warnings">Avertissements localisés (adresse distante, secrets envoyés en clair).</param>
public sealed record AiPreparation(AiScanOptions? Options, string? Error, string? Hint, IReadOnlyList<string> Warnings)
{
    public bool Succeeded => Options is not null;

    /// <summary>Nom du fournisseur retenu, avec le matériel réellement utilisé pour le moteur intégré.</summary>
    public string? ProviderName => Options?.Analyzer.Provider is EmbeddedLlmProvider embedded
        ? $"{embedded.DisplayName}, {Options.Device}"
        : Options?.Analyzer.Provider.DisplayName;

    /// <summary>Modèle retenu.</summary>
    public string? Model => Options?.Analyzer.Model;
}

/// <summary>État d'un fournisseur d'IA (pour un écran de configuration ou <c>sdv ai status</c>).</summary>
public sealed record AiProviderStatus(string Id, string DisplayName, bool Available, IReadOnlyList<LlmModelInfo> Models, string? Error)
{
    /// <summary>Le moteur intégré fonctionne, il ne lui manque qu'un modèle.</summary>
    public bool NeedsModel { get; init; }

    /// <summary>Matériel utilisé par le moteur intégré (carte graphique ou processeur), ou <c>null</c>.</summary>
    public string? Device { get; init; }
}

/// <summary>Choix du fournisseur et du modèle d'IA, indépendant de l'interface.</summary>
public static class AiSetup
{
    /// <summary>
    /// Prépare l'analyse IA. Le fournisseur renvoyé dans <see cref="AiPreparation.Options"/> doit être libéré par l'appelant
    /// (<c>(options.Analyzer.Provider as IDisposable)?.Dispose()</c>).
    /// </summary>
    public static async Task<AiPreparation> PrepareAsync(AiPreferences preferences, StaticAnalyzer analyzer, IHardwareProbe? probe = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        ArgumentNullException.ThrowIfNull(analyzer);
        var hardware = (probe ?? new HardwareProbe()).Probe();
        var recommendation = new ModelAdvisor().Recommend(hardware);
        var hint = Strings.Get("Cli.Ai.Hint");

        var auto = string.Equals(preferences.Provider, "auto", StringComparison.OrdinalIgnoreCase);
        IReadOnlyList<string> ids = auto ? LlmProviderFactory.ProviderIds : [preferences.Provider];
        foreach (var id in ids)
        {
            ILlmProvider provider;
            try
            {
                provider = LlmProviderFactory.Create(
                    new AiProviderSettings(id, auto ? null : preferences.Url, preferences.AllowRemote, preferences.ModelsDirectory) { Timeout = preferences.Timeout },
                    probe);
            }
            catch (ArgumentException ex)
            {
                return Fail(ex.Message, null);
            }

            if (!await provider.IsAvailableAsync(ct).ConfigureAwait(false))
            {
                var unavailable = provider is EmbeddedLlmProvider embedded
                    ? embedded.UnavailableReason!
                    : Strings.Format("Cli.Ai.Unavailable", provider.DisplayName);
                (provider as IDisposable)?.Dispose();
                if (!auto)
                {
                    return Fail(unavailable, hint);
                }

                continue;
            }

            string? model;
            try
            {
                model = await LlmProviderFactory.ResolveModelAsync(provider, preferences.Model, recommendation, ct).ConfigureAwait(false);
            }
            catch (LlmException ex)
            {
                (provider as IDisposable)?.Dispose();
                return Fail(ex.Message, null);
            }

            if (model is null)
            {
                var name = provider.DisplayName;
                (provider as IDisposable)?.Dispose();
                return Fail(Strings.Format("Cli.Ai.NoModel", name), null);
            }

            var warnings = new List<string>();
            if (!provider.IsLocal)
            {
                warnings.Add(Strings.Get("Cli.Ai.RemoteWarning"));
            }

            if (preferences.NoRedact)
            {
                warnings.Add(Strings.Get("Cli.Ai.NoRedactWarning"));
            }

            var context = ContextBudget.Clamp(preferences.ContextLength);
            if (provider.Id == "lmstudio" && context != ContextBudget.Default)
            {
                warnings.Add(Strings.Format("Cli.Ai.LmStudioContext", context));
            }

            var analyzerOptions = AiAnalyzerOptions.ForContext(
                context,
                new PromptOptions
                {
                    RedactSecrets = !preferences.NoRedact,
                    ExtraMask = analyzer.Masker.Mask,
                    RuleTitle = rule => analyzer.Describe(rule)?.Title,
                    RuleAdvice = rule => analyzer.Describe(rule)?.Fix,
                    SplitLongScripts = preferences.SplitLongScripts,
                });
            var options = new AiScanOptions(new AiScriptAnalyzer(provider, model, analyzerOptions))
            {
                Device = (provider as EmbeddedLlmProvider)?.DescribeDevice(model, context),
                MaxFiles = preferences.MaxFiles,
                OnlyWithFindings = preferences.OnlyWithFindings,
                Force = preferences.Force,
            };
            return new AiPreparation(options, null, null, warnings);
        }

        return Fail(Strings.Get("Cli.Ai.NoneAvailable"), hint);
    }

    /// <summary>Interroge chaque fournisseur (adresses par défaut, ou celle donnée pour <paramref name="urlFor"/>).</summary>
    public static async Task<IReadOnlyList<AiProviderStatus>> ProbeProvidersAsync(Func<string, string?>? urlFor = null, bool allowRemote = false, string? modelsDirectory = null, CancellationToken ct = default)
    {
        var result = new List<AiProviderStatus>();
        foreach (var id in LlmProviderFactory.ProviderIds)
        {
            ILlmProvider p;
            try
            {
                p = LlmProviderFactory.Create(new AiProviderSettings(id, urlFor?.Invoke(id), allowRemote, modelsDirectory) { Timeout = TimeSpan.FromSeconds(15) });
            }
            catch (ArgumentException ex)
            {
                result.Add(new AiProviderStatus(id, id, false, [], ex.Message));
                continue;
            }

            try
            {
                var available = await p.IsAvailableAsync(ct).ConfigureAwait(false);
                IReadOnlyList<LlmModelInfo> models = available ? await p.ListModelsAsync(ct).ConfigureAwait(false) : [];
                result.Add(new AiProviderStatus(id, p.DisplayName, available, models, (p as EmbeddedLlmProvider)?.UnavailableReason)
                {
                    NeedsModel = p is EmbeddedLlmProvider { HasModel: false } engine && engine.CheckEngine() is null,
                    Device = p is EmbeddedLlmProvider e && e.CheckEngine() is null ? e.DescribeDevice() : null,
                });
            }
            catch (LlmException ex)
            {
                result.Add(new AiProviderStatus(id, p.DisplayName, false, [], ex.Message));
            }
            finally
            {
                (p as IDisposable)?.Dispose();
            }
        }

        return result;
    }

    private static AiPreparation Fail(string error, string? hint) => new(null, error, hint, []);
}
