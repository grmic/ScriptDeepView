using System.Runtime.InteropServices;

namespace ScriptDeepView.AI.Hardware;

/// <summary>Capacités matérielles utilisées pour recommander un modèle.</summary>
/// <param name="TotalMemoryBytes">Mémoire vive disponible pour le processus (tient compte des limites de conteneur).</param>
/// <param name="GpuMemoryBytes">Mémoire GPU dédiée (CUDA) ou unifiée (Apple Silicon), si connue.</param>
/// <param name="Accelerator">Accélération disponible.</param>
/// <param name="LogicalCores">Nombre de cœurs logiques.</param>
/// <param name="GpuName">Nom du GPU, si connu.</param>
public sealed record HardwareProfile(long TotalMemoryBytes, long? GpuMemoryBytes, Accelerator Accelerator, int LogicalCores, string? GpuName = null)
{
    public Architecture Architecture { get; init; } = RuntimeInformation.OSArchitecture;

    public string OperatingSystem { get; init; } = RuntimeInformation.OSDescription;
}

/// <summary>Type d'accélération matérielle.</summary>
public enum Accelerator
{
    Cpu,
    Metal,
    Cuda,
}

/// <summary>Détecte le matériel de la machine.</summary>
public interface IHardwareProbe
{
    HardwareProfile Probe();
}
