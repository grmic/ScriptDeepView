using System.Diagnostics;
using System.Text;
using LLama;
using LLama.Common;
using LLama.Native;
using LLama.Sampling;
using ScriptDeepView.AI.Analysis;
using ScriptDeepView.AI.Hardware;
using ScriptDeepView.AI.Models;

namespace ScriptDeepView.AI.Embedded;

/// <summary>
/// Moteur embarqué : llama.cpp via LLamaSharp, modèles GGUF stockés localement. Aucun service externe, aucune connexion réseau.
/// Les couches sont placées sur le GPU avec Metal (Apple Silicon) ou Vulkan (carte dédiée, si le modèle y tient) ; sur CPU sinon.
/// <c>SDV_LLAMA_GPU=0</c> impose le processeur.
/// La sortie est contrainte par une grammaire JSON (GBNF) : le modèle ne peut produire qu'un objet JSON.
/// </summary>
public sealed class EmbeddedLlmProvider : ILlmProvider, IDisposable
{
    private readonly string _modelsDirectory;
    private readonly HardwareProfile _hardware;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private LLamaWeights? _weights;
    private ModelParams? _params;
    private string? _loadedPath;
    private int _requestedContext;

    private static readonly Lock NativeConfigLock = new();
    private static bool _nativeConfigured;
    private static readonly Lazy<string?> EngineError = new(LoadEngine);
    private static readonly Lazy<EngineDevice?> Gpu = new(EngineDevice.FindDiscreteGpu);

    public EmbeddedLlmProvider(string modelsDirectory, HardwareProfile hardware)
    {
        ConfigureNativeLogging();
        _modelsDirectory = modelsDirectory;
        _hardware = hardware;
    }

    /// <summary>
    /// Coupe les journaux de llama.cpp (plusieurs centaines de Ko par analyse sur la console), sauf avec <c>SDV_LLAMA_LOG=1</c>.
    /// Doit être appelé avant tout chargement de la bibliothèque native.
    /// </summary>
    private static void ConfigureNativeLogging()
    {
        lock (NativeConfigLock)
        {
            if (_nativeConfigured)
            {
                return;
            }

            _nativeConfigured = true;
            if (GpuDisabled)
            {
                NativeLibraryConfig.All.WithVulkan(false);
            }

            if (Environment.GetEnvironmentVariable("SDV_LLAMA_LOG") == "1")
            {
                return;
            }

            try
            {
                NativeLibraryConfig.All.WithLogCallback((level, message) => { });
            }
            catch (InvalidOperationException)
            {
                // Bibliothèque déjà chargée : la configuration ne peut plus changer.
            }
        }
    }

    public string Id => "embedded";

    public string DisplayName => Core.Localization.Strings.Get("Ai.Provider.Embedded");

    /// <summary>Dossier où sont cherchés les modèles GGUF.</summary>
    public string ModelsDirectory => _modelsDirectory;

    public bool IsLocal => true;

    public Task<bool> IsAvailableAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(HasModel && CheckEngine() is null);

    /// <summary>Vrai si au moins un modèle GGUF est présent.</summary>
    public bool HasModel => Directory.Exists(_modelsDirectory) && Directory.EnumerateFiles(_modelsDirectory, "*.gguf").Any();

    /// <summary>Charge la bibliothèque llama.cpp (une seule fois). Renvoie la cause de l'échec, ou <c>null</c> si le moteur fonctionne.</summary>
    public string? CheckEngine() => EngineError.Value;

    /// <summary>Raison pour laquelle le moteur n'est pas utilisable (bibliothèque non chargée ou aucun modèle), ou <c>null</c>.</summary>
    public string? UnavailableReason =>
        CheckEngine() is { } error ? Core.Localization.Strings.Format(OperatingSystem.IsWindows() ? "Cli.Ai.EngineErrorWindows" : "Cli.Ai.EngineError", error)
        : HasModel ? null
        : Core.Localization.Strings.Format("Cli.Ai.NoEmbeddedModel", _modelsDirectory);

    /// <summary>Matériel qui exécutera ce modèle, tel que le moteur le voit : carte graphique ou processeur.</summary>
    public string DescribeDevice(string? model = null, int contextLength = ContextBudget.Default)
    {
        if (UseMetal)
        {
            return Core.Localization.Strings.Format("Cli.Ai.Device.Gpu", _hardware.GpuName ?? "Apple Silicon", "Metal");
        }

        if (CheckEngine() is not null || Gpu.Value is not { } gpu)
        {
            return Core.Localization.Strings.Get("Cli.Ai.Device.Cpu");
        }

        return model is null || Fits(gpu, ResolveModelPath(model), contextLength)
            ? Core.Localization.Strings.Format("Cli.Ai.Device.Gpu", gpu.Description, "Vulkan")
            : Core.Localization.Strings.Format("Cli.Ai.Device.TooBig", gpu.Description);
    }

    private static bool Fits(EngineDevice gpu, string path, int contextLength) =>
        gpu.Fits(new FileInfo(path).Length, contextLength, ModelCatalog.Find(Path.GetFileName(path))?.ContextBytesPerToken ?? ModelCatalog.UnknownContextBytesPerToken);

    private static bool GpuDisabled => Environment.GetEnvironmentVariable("SDV_LLAMA_GPU") == "0";

    private bool UseMetal => _hardware.Accelerator == Accelerator.Metal && !GpuDisabled;

    private static string? LoadEngine()
    {
        try
        {
            _ = NativeApi.llama_max_devices();
            return null;
        }
        catch (Exception ex) when (ex is TypeInitializationException or DllNotFoundException or EntryPointNotFoundException or BadImageFormatException or LLama.Exceptions.RuntimeError)
        {
            // Première phrase seulement : LLamaSharp ajoute de longs conseils destinés aux développeurs.
            return (ex.InnerException ?? ex).Message.Split('\n')[0].Split(". ")[0].Trim().TrimEnd('.') + ".";
        }
    }

    public Task<IReadOnlyList<LlmModelInfo>> ListModelsAsync(CancellationToken cancellationToken = default)
    {
        if (!Directory.Exists(_modelsDirectory))
        {
            return Task.FromResult<IReadOnlyList<LlmModelInfo>>([]);
        }

        IReadOnlyList<LlmModelInfo> list = Directory.EnumerateFiles(_modelsDirectory, "*.gguf")
            .Where(f => !Path.GetFileName(f).StartsWith("mmproj", StringComparison.OrdinalIgnoreCase))
            .Select(f => new FileInfo(f))
            .OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
            .Select(f => new LlmModelInfo(ModelCatalog.Find(f.Name)?.Id ?? f.Name, null, f.Length))
            .ToList();
        return Task.FromResult(list);
    }

    /// <summary>Chemin du modèle : identifiant du catalogue ou nom de fichier GGUF présent dans le dossier des modèles.</summary>
    internal string ResolveModelPath(string model)
    {
        var fileName = ModelCatalog.Find(model)?.FileName ?? model;
        var name = Path.GetFileName(fileName);
        if (name != fileName || !name.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase))
        {
            throw new LlmException($"Modèle invalide : {model}");
        }

        var path = Path.Combine(_modelsDirectory, name);
        if (!File.Exists(path))
        {
            throw new LlmException($"Modèle absent : {path}. Téléchargez-le avec « sdv ai download ».");
        }

        return path;
    }

    public async Task<LlmCompletion> CompleteAsync(LlmRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var sw = Stopwatch.StartNew();
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var weights = await LoadAsync(ResolveModelPath(request.Model), request.ContextLength ?? 8192, cancellationToken).ConfigureAwait(false);

            var template = new LLamaTemplate(weights) { AddAssistant = true };
            foreach (var (role, content) in request.AllMessages())
            {
                template.Add(role, content);
            }

            var prompt = Encoding.UTF8.GetString(template.Apply());
            if (!request.JsonOutput && SkipsThinking(weights))
            {
                prompt += "<think>\n\n</think>\n\n";
            }

            var promptTokens = weights.Tokenize(prompt, add_bos: false, special: true, Encoding.UTF8).Length;
            var maxTokens = Math.Min(request.MaxTokens, (int)_params!.ContextSize!.Value - promptTokens);
            if (maxTokens < Math.Min(request.MaxTokens, 512))
            {
                throw new LlmException(Core.Localization.Strings.Format("Ai.Error.TooLong", promptTokens)) { IsScriptSpecific = true };
            }

            var executor = new StatelessExecutor(weights, _params);
            var inference = new InferenceParams
            {
                MaxTokens = maxTokens,
                SamplingPipeline = new DefaultSamplingPipeline
                {
                    Temperature = (float)request.Temperature,
                    Seed = 42,
                    Grammar = request.JsonOutput ? new Grammar(JsonGrammar.FromSchema(request.JsonSchema), "root") : null,
                },
            };

            var sb = new StringBuilder();
            var generated = 0;
            var firstToken = TimeSpan.Zero;
            await foreach (var piece in executor.InferAsync(prompt, inference, cancellationToken).ConfigureAwait(false))
            {
                sb.Append(piece);
                generated++;
                request.PartialText?.Report(sb.ToString());
                if (generated == 1)
                {
                    // Le premier jeton arrive après le chargement du modèle et la lecture du prompt.
                    firstToken = sw.Elapsed;
                }
                else if (generated % 8 == 0)
                {
                    request.Speed?.Report((generated - 1) / (sw.Elapsed - firstToken).TotalSeconds);
                }
            }

            return new LlmCompletion(sb.ToString(), promptTokens, generated, sw.Elapsed)
            {
                // Intervalle mesuré entre le premier et le dernier jeton, ramené au nombre total de jetons.
                GenerationDuration = generated > 1 ? (sw.Elapsed - firstToken) * ((double)generated / (generated - 1)) : null,
            };
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Modèle à raisonnement facultatif (Qwen3, Qwen3.5…) : comme son propre gabarit avec <c>enable_thinking=false</c>, un raisonnement
    /// vide est placé en tête de réponse. Avec une sortie JSON, la grammaire empêche déjà le raisonnement.
    /// </summary>
    private static bool SkipsThinking(LLamaWeights weights) =>
        weights.Metadata.TryGetValue("tokenizer.chat_template", out var template)
        && template.Contains("enable_thinking", StringComparison.Ordinal)
        && template.Contains("</think>", StringComparison.Ordinal);

    private async Task<LLamaWeights> LoadAsync(string path, int contextLength, CancellationToken ct)
    {
        if (_weights is not null && _loadedPath == path && _requestedContext >= contextLength)
        {
            return _weights;
        }

        _weights?.Dispose();
        _weights = null;
        var gpu = !UseMetal && CheckEngine() is null && Gpu.Value is { } device && Fits(device, path, contextLength) ? device : null;
        _params = new ModelParams(path)
        {
            ContextSize = (uint)contextLength,
            // Tout le modèle sur le GPU (Metal, ou carte Vulkan dédiée où il tient), ou aucune couche.
            GpuLayerCount = gpu is not null || UseMetal ? 999 : 0,
            Threads = Math.Max(1, Environment.ProcessorCount - 1),
        };
        if (gpu is not null)
        {
            // Une seule carte, choisie explicitement : un PC portable a souvent aussi un GPU intégré.
            _params.Devices.Add(gpu.Id);
            _params.SplitMode = GPUSplitMode.None;
        }
        else if (!UseMetal)
        {
            // Sans cela, llama.cpp déporterait quand même une partie des calculs sur un GPU Vulkan.
            _params.OpOffload = false;
            _params.NoKqvOffload = true;
        }

        try
        {
            _weights = await LLamaWeights.LoadFromFileAsync(_params, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new LlmException($"Chargement du modèle impossible ({Path.GetFileName(path)}) : {ex.Message}", ex);
        }

        if (_weights.ContextSize > 0 && _params.ContextSize > (uint)_weights.ContextSize)
        {
            // Au-delà du contexte prévu à l'entraînement, les réponses se dégradent.
            _params.ContextSize = (uint)_weights.ContextSize;
        }

        _loadedPath = path;
        _requestedContext = contextLength;
        return _weights;
    }

    public void Dispose()
    {
        _weights?.Dispose();
        _gate.Dispose();
    }
}
