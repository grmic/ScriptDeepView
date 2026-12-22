using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

namespace ScriptDeepView.AI.Hardware;

/// <summary>
/// Détection du matériel : mémoire (via le ramasse-miettes, qui connaît les limites du système ou du conteneur),
/// Apple Silicon (Metal, mémoire unifiée), GPU NVIDIA via <c>nvidia-smi</c> s'il est installé.
/// </summary>
public sealed class HardwareProbe : IHardwareProbe
{
    public HardwareProfile Probe()
    {
        var memory = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
        var cores = Environment.ProcessorCount;

        if (OperatingSystem.IsMacOS() && RuntimeInformation.OSArchitecture == Architecture.Arm64)
        {
            // Mémoire unifiée partagée entre CPU et GPU.
            return new HardwareProfile(memory, memory, Accelerator.Metal, cores, "Apple Silicon");
        }

        if (TryQueryNvidia(out var vram, out var name))
        {
            return new HardwareProfile(memory, vram, Accelerator.Cuda, cores, name);
        }

        return new HardwareProfile(memory, null, Accelerator.Cpu, cores);
    }

    /// <summary>Interroge <c>nvidia-smi</c> (chemin absolu résolu dans le PATH, jamais le dossier courant), 5 s maximum.</summary>
    private static bool TryQueryNvidia(out long vramBytes, out string? name)
    {
        vramBytes = 0;
        name = null;
        var exe = FindInPath(OperatingSystem.IsWindows() ? "nvidia-smi.exe" : "nvidia-smi");
        if (exe is null)
        {
            return false;
        }

        try
        {
            var psi = new ProcessStartInfo(exe)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("--query-gpu=name,memory.total");
            psi.ArgumentList.Add("--format=csv,noheader,nounits");
            using var process = Process.Start(psi);
            if (process is null)
            {
                return false;
            }

            var output = process.StandardOutput.ReadToEnd();
            if (!process.WaitForExit(5000))
            {
                process.Kill(entireProcessTree: true);
                return false;
            }

            return ParseNvidiaSmi(output, out vramBytes, out name);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return false;
        }
    }

    /// <summary>Lit la première ligne « nom, Mio ». Plusieurs GPU : le plus doté en mémoire est retenu.</summary>
    internal static bool ParseNvidiaSmi(string output, out long vramBytes, out string? name)
    {
        vramBytes = 0;
        name = null;
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var idx = line.LastIndexOf(',');
            if (idx <= 0 || !long.TryParse(line.AsSpan(idx + 1).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var mib) || mib <= 0)
            {
                continue;
            }

            var bytes = mib * 1024 * 1024;
            if (bytes > vramBytes)
            {
                vramBytes = bytes;
                name = line[..idx].Trim();
            }
        }

        return vramBytes > 0;
    }

    internal static string? FindInPath(string fileName)
    {
        var path = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrEmpty(path))
        {
            return null;
        }

        foreach (var dir in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            // Les entrées relatives (« . », « bin ») sont ignorées : elles dépendraient du dossier courant.
            if (!Path.IsPathFullyQualified(dir))
            {
                continue;
            }

            var candidate = Path.Combine(dir, fileName);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }
}
