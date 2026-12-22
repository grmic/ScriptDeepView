using System.Runtime.InteropServices;
using LLama.Native;
using ScriptDeepView.AI.Analysis;
using ScriptDeepView.AI.Models;

namespace ScriptDeepView.AI.Embedded;

/// <summary>Carte graphique vue par le moteur llama.cpp chargé.</summary>
/// <param name="Id">Nom interne (<c>Vulkan0</c>…), à passer au chargement du modèle.</param>
/// <param name="Description">Nom commercial de la carte.</param>
/// <param name="MemoryBytes">Mémoire vidéo totale.</param>
public sealed record EngineDevice(string Id, string Description, long MemoryBytes)
{
    private const int GpuType = 1; // enum ggml_backend_dev_type : 0 = CPU, 1 = GPU dédié, 2 = GPU intégré.

    /// <summary>Vrai si le modèle et sa mémoire de travail (contexte et calcul) tiennent dans 90 % de la mémoire vidéo.</summary>
    public bool Fits(long modelBytes, int contextLength = ContextBudget.Default, int contextBytesPerToken = ModelCatalog.UnknownContextBytesPerToken) =>
        modelBytes + ModelCatalog.WorkingMemory(contextLength, contextBytesPerToken) <= (long)(MemoryBytes * 0.9);

    /// <summary>
    /// Carte Vulkan dédiée la plus dotée en mémoire, ou <c>null</c>. Un GPU intégré au processeur est ignoré : il partage la mémoire
    /// vive et n'est en général pas plus rapide que le processeur. À appeler une fois la bibliothèque llama.cpp chargée.
    /// </summary>
    internal static EngineDevice? FindDiscreteGpu()
    {
        if (OperatingSystem.IsMacOS())
        {
            return null;
        }

        var handles = Enumerable.Range(0, (int)NativeApi.ggml_backend_dev_count())
            .Select(i => NativeApi.ggml_backend_dev_get((nuint)i))
            .Select(h => (Handle: h, Name: Marshal.PtrToStringUTF8(NativeApi.ggml_backend_dev_name(h)) ?? string.Empty))
            .Where(d => d.Name.StartsWith("Vulkan", StringComparison.Ordinal))
            .ToList();
        if (handles.Count == 0)
        {
            return null;
        }

        // LLamaSharp n'expose ni la description ni la mémoire des cartes : fonctions lues dans la bibliothèque déjà chargée.
        var library = Path.Combine(
            AppContext.BaseDirectory,
            "runtimes",
            OperatingSystem.IsWindows() ? "win-x64" : "linux-x64",
            "native",
            "vulkan",
            OperatingSystem.IsWindows() ? "ggml-base.dll" : "libggml-base.so");
        if (!NativeLibrary.TryLoad(library, out var ggml))
        {
            return null;
        }

        var type = Marshal.GetDelegateForFunctionPointer<DeviceType>(NativeLibrary.GetExport(ggml, "ggml_backend_dev_type"));
        var description = Marshal.GetDelegateForFunctionPointer<DeviceDescription>(NativeLibrary.GetExport(ggml, "ggml_backend_dev_description"));
        var memory = Marshal.GetDelegateForFunctionPointer<DeviceMemory>(NativeLibrary.GetExport(ggml, "ggml_backend_dev_memory"));
        return handles
            .Where(d => type(d.Handle) == GpuType)
            .Select(d =>
            {
                memory(d.Handle, out _, out var total);
                return new EngineDevice(d.Name, Marshal.PtrToStringUTF8(description(d.Handle)) ?? d.Name, (long)total);
            })
            .MaxBy(d => d.MemoryBytes);
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int DeviceType(IntPtr device);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr DeviceDescription(IntPtr device);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void DeviceMemory(IntPtr device, out nuint free, out nuint total);
}
