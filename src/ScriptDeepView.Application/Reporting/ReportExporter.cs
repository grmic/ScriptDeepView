namespace ScriptDeepView.Application.Reporting;

/// <summary>Formats d'export d'un rapport.</summary>
public enum ReportFormat
{
    Html,
    Json,
    Sarif,
}

/// <summary>Écriture d'un rapport dans un fichier, quel que soit le format.</summary>
public static class ReportExporter
{
    /// <summary>Extension conventionnelle du format (sans le point).</summary>
    public static string Extension(ReportFormat format) => format switch
    {
        ReportFormat.Html => "html",
        ReportFormat.Json => "json",
        ReportFormat.Sarif => "sarif",
        _ => throw new ArgumentOutOfRangeException(nameof(format)),
    };

    /// <summary>Format déduit de l'extension d'un fichier ; <c>null</c> si elle n'est pas reconnue.</summary>
    public static ReportFormat? FromPath(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".html" or ".htm" => ReportFormat.Html,
        ".json" => ReportFormat.Json,
        ".sarif" => ReportFormat.Sarif,
        _ => null,
    };

    public static async Task WriteAsync(ScanReport report, ReportFormat format, Stream output, string? sarifBaseDirectory = null, CancellationToken ct = default)
    {
        switch (format)
        {
            case ReportFormat.Html:
                await HtmlReportWriter.WriteAsync(report, output, ct).ConfigureAwait(false);
                break;
            case ReportFormat.Json:
                await ScanReportBuilder.WriteJsonAsync(report, output, ct).ConfigureAwait(false);
                break;
            case ReportFormat.Sarif:
                await SarifReportWriter.WriteAsync(report, output, sarifBaseDirectory, ct: ct).ConfigureAwait(false);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(format));
        }
    }

    /// <summary>Écrit le rapport dans un fichier (créé ou remplacé) ; crée le dossier parent si besoin.</summary>
    public static async Task<string> WriteFileAsync(ScanReport report, ReportFormat format, string path, string? sarifBaseDirectory = null, CancellationToken ct = default)
    {
        var full = Path.GetFullPath(path);
        if (Path.GetDirectoryName(full) is { } dir)
        {
            Directory.CreateDirectory(dir);
        }

        // Écriture dans un fichier temporaire puis remplacement : pas de rapport à moitié écrit en cas d'erreur.
        var temp = full + ".tmp-" + Guid.NewGuid().ToString("N")[..8];
        try
        {
            await using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                await WriteAsync(report, format, stream, sarifBaseDirectory, ct).ConfigureAwait(false);
            }

            File.Move(temp, full, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }
        }

        return full;
    }
}
