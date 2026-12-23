using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using ScriptDeepView.Core.Model;
using ScriptDeepView.Storage.Entities;

namespace ScriptDeepView.Storage;

/// <summary>Accès à la base des scans. Une instance par opération ; non partagée entre threads.</summary>
public sealed partial class ScanStore : IAsyncDisposable, IDisposable
{
    /// <summary>Longueur maximale d'un commentaire.</summary>
    public const int MaxCommentLength = 4000;

    /// <summary>Longueur maximale du motif d'une règle ignorée.</summary>
    public const int MaxReasonLength = 500;

    /// <summary>Longueur maximale de l'exemple gardé avec un avis.</summary>
    public const int MaxExampleLength = 500;

    private readonly ScriptDeepViewDbContext _db;

    private ScanStore(ScriptDeepViewDbContext db) => _db = db;

    public ScriptDeepViewDbContext Context => _db;

    /// <summary>Emplacement par défaut de la base, dans le dossier de données de l'utilisateur.</summary>
    public static string DefaultDatabasePath
    {
        get
        {
            var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create);
            return Path.Combine(root, "ScriptDeepView", "scans.db");
        }
    }

    /// <summary>Ouvre (et crée ou met à jour si besoin) la base SQLite.</summary>
    public static Task<ScanStore> OpenAsync(string databasePath, CancellationToken ct = default) => OpenAsync(databasePath, automaticBackup: true, ct);

    internal static async Task<ScanStore> OpenAsync(string databasePath, bool automaticBackup, CancellationToken ct)
    {
        var full = Path.GetFullPath(databasePath);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = full,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
        }.ToString();

        var options = new DbContextOptionsBuilder<ScriptDeepViewDbContext>()
            .UseSqlite(connectionString)
            .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking)
            .Options;
        var db = new ScriptDeepViewDbContext(options);
        try
        {
            if (automaticBackup && File.Exists(full)
                && (await db.Database.GetAppliedMigrationsAsync(ct).ConfigureAwait(false)).Any()
                && (await db.Database.GetPendingMigrationsAsync(ct).ConfigureAwait(false)).Any())
            {
                // Mise à jour de la structure : l'état d'avant reste récupérable.
                await DatabaseMaintenance.AutomaticBackupAsync(full, "update", ct).ConfigureAwait(false);
            }

            await db.Database.MigrateAsync(ct).ConfigureAwait(false);
        }
        catch
        {
            await db.DisposeAsync().ConfigureAwait(false);
            throw;
        }

        await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;", ct).ConfigureAwait(false);
        return new ScanStore(db);
    }

    public async Task<ScanEntity> BeginScanAsync(IEnumerable<string> roots, string toolVersion, string rulesetVersion, bool archives, CancellationToken ct = default)
    {
        var scan = new ScanEntity
        {
            StartedAtUtc = DateTime.UtcNow,
            Status = ScanStatus.Running,
            Roots = string.Join('\n', roots),
            ToolVersion = toolVersion,
            RulesetVersion = rulesetVersion,
            ArchivesScanned = archives,
        };
        _db.Scans.Add(scan);
        await _db.SaveChangesAsync(ct).ConfigureAwait(false);
        _db.ChangeTracker.Clear();
        return scan;
    }

    /// <summary>
    /// Pour chaque hash donné déjà analysé avec la même version de règles, renvoie les constats existants.
    /// Permet de ne pas réanalyser un fichier inchangé.
    /// </summary>
    public async Task<Dictionary<string, KnownContent>> FindKnownAsync(IReadOnlyCollection<string> hashes, string rulesetVersion, CancellationToken ct = default)
    {
        var result = new Dictionary<string, KnownContent>(StringComparer.Ordinal);
        if (hashes.Count == 0)
        {
            return result;
        }

        // Dernier fichier analysé (non repris) pour chaque hash, avec ces règles.
        foreach (var chunk in hashes.Distinct().Chunk(500))
        {
            var files = await _db.ScriptFiles
                .Where(f => chunk.Contains(f.Sha256) && !f.Reused && !f.Incomplete && f.Scan!.RulesetVersion == rulesetVersion)
                .GroupBy(f => f.Sha256)
                .Select(g => g.OrderByDescending(f => f.Id).First().Id)
                .ToListAsync(ct)
                .ConfigureAwait(false);

            var loaded = await _db.ScriptFiles
                .Where(f => files.Contains(f.Id))
                .Include(f => f.Findings)
                .ToListAsync(ct)
                .ConfigureAwait(false);

            foreach (var f in loaded)
            {
                result[f.Sha256] = new KnownContent(
                    f.Language,
                    f.LanguageVersion,
                    f.LanguageVersionEvidence,
                    f.DetectionConfidence,
                    f.DetectionMethod,
                    f.LineCount,
                    f.Findings.Select(x => new Finding(x.RuleId, x.Category, x.Severity, x.Line, x.Column, x.Snippet)).ToList());
            }
        }

        return result;
    }

    /// <summary>Enregistre un lot de fichiers analysés.</summary>
    public async Task AddFilesAsync(IEnumerable<ScriptFileEntity> files, CancellationToken ct = default)
    {
        _db.ScriptFiles.AddRange(files);
        await _db.SaveChangesAsync(ct).ConfigureAwait(false);
        _db.ChangeTracker.Clear();
    }

    public async Task CompleteScanAsync(long scanId, ScanStatus status, int files, int reused, int findings, int errors, CancellationToken ct = default)
    {
        await _db.Scans.Where(s => s.Id == scanId).ExecuteUpdateAsync(
            s => s.SetProperty(x => x.Status, status)
                .SetProperty(x => x.CompletedAtUtc, DateTime.UtcNow)
                .SetProperty(x => x.FileCount, files)
                .SetProperty(x => x.ReusedCount, reused)
                .SetProperty(x => x.FindingCount, findings)
                .SetProperty(x => x.ErrorCount, errors),
            ct).ConfigureAwait(false);
    }

    /// <summary>Analyses IA existantes pour ces contenus, avec ce fournisseur, ce modèle, cette langue et cette version de prompt.</summary>
    public async Task<Dictionary<string, AiAnalysisEntity>> FindAiAnalysesAsync(IReadOnlyCollection<string> hashes, string provider, string model, string culture, string promptVersion, CancellationToken ct = default)
    {
        var result = new Dictionary<string, AiAnalysisEntity>(StringComparer.Ordinal);
        foreach (var chunk in hashes.Distinct().Chunk(500))
        {
            var found = await _db.AiAnalyses
                .Where(a => chunk.Contains(a.Sha256) && a.Provider == provider && a.Model == model && a.Culture == culture && a.PromptVersion == promptVersion)
                .ToListAsync(ct)
                .ConfigureAwait(false);
            foreach (var a in found)
            {
                result[a.Sha256] = a;
            }
        }

        return result;
    }

    /// <summary>Enregistre (ou remplace) l'analyse IA d'un contenu.</summary>
    public async Task SaveAiAnalysisAsync(AiAnalysisEntity analysis, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(analysis);
        await _db.AiAnalyses
            .Where(a => a.Sha256 == analysis.Sha256 && a.Provider == analysis.Provider && a.Model == analysis.Model && a.Culture == analysis.Culture && a.PromptVersion == analysis.PromptVersion)
            .ExecuteDeleteAsync(ct)
            .ConfigureAwait(false);
        _db.AiAnalyses.Add(analysis);
        await _db.SaveChangesAsync(ct).ConfigureAwait(false);
        _db.ChangeTracker.Clear();
    }

    /// <summary>Note le fournisseur et le modèle d'IA utilisés pour un scan.</summary>
    public Task SetScanAiAsync(long scanId, string provider, string model, int analyzed, CancellationToken ct = default) =>
        _db.Scans.Where(s => s.Id == scanId).ExecuteUpdateAsync(
            s => s.SetProperty(x => x.AiProvider, provider)
                .SetProperty(x => x.AiModel, model)
                .SetProperty(x => x.AiAnalyzedCount, analyzed),
            ct);

    /// <summary>
    /// Analyses IA des fichiers d'un scan, pour le fournisseur et le modèle du scan. Si plusieurs langues ou versions de prompt
    /// existent, la langue demandée est préférée, puis l'analyse la plus récente.
    /// </summary>
    public async Task<Dictionary<string, AiAnalysisEntity>> GetAiAnalysesForScanAsync(ScanEntity scan, string preferredCulture, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(scan);
        var result = new Dictionary<string, AiAnalysisEntity>(StringComparer.Ordinal);
        if (scan.AiProvider is null || scan.AiModel is null)
        {
            return result;
        }

        var hashes = await _db.ScriptFiles.Where(f => f.ScanId == scan.Id).Select(f => f.Sha256).Distinct().ToListAsync(ct).ConfigureAwait(false);
        foreach (var chunk in hashes.Chunk(500))
        {
            var found = await _db.AiAnalyses
                .Where(a => chunk.Contains(a.Sha256) && a.Provider == scan.AiProvider && a.Model == scan.AiModel)
                .ToListAsync(ct)
                .ConfigureAwait(false);
            foreach (var g in found.GroupBy(a => a.Sha256))
            {
                result[g.Key] = g.OrderByDescending(a => a.Culture == preferredCulture).ThenByDescending(a => a.Id).First();
            }
        }

        return result;
    }

    /// <summary>Enregistre (ou remplace, pour le même contenu) une correction de langage.</summary>
    public async Task<LanguageCorrectionEntity> SaveCorrectionAsync(LanguageCorrectionEntity correction, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(correction);
        await _db.LanguageCorrections.Where(c => c.Sha256 == correction.Sha256).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        _db.LanguageCorrections.Add(correction);
        await _db.SaveChangesAsync(ct).ConfigureAwait(false);
        _db.ChangeTracker.Clear();
        return correction;
    }

    public Task<List<LanguageCorrectionEntity>> ListCorrectionsAsync(CancellationToken ct = default) =>
        _db.LanguageCorrections.OrderBy(c => c.Id).ToListAsync(ct);

    public async Task<bool> DeleteCorrectionAsync(long id, CancellationToken ct = default) =>
        await _db.LanguageCorrections.Where(c => c.Id == id).ExecuteDeleteAsync(ct).ConfigureAwait(false) > 0;

    /// <summary>
    /// Fichiers d'un scan à faire confirmer par l'utilisateur : langage inconnu, ou deviné par l'IA
    /// (une supposition n'est jamais apprise sans confirmation).
    /// </summary>
    public Task<List<ScriptFileEntity>> GetUnknownFilesAsync(long scanId, CancellationToken ct = default) =>
        _db.ScriptFiles
            .Where(f => f.ScanId == scanId && (f.Language == ScriptLanguage.Unknown || f.DetectionMethod == DetectionMethod.Ai))
            .OrderBy(f => f.Path)
            .ToListAsync(ct);

    public Task<long?> LatestScanIdAsync(CancellationToken ct = default) =>
        _db.Scans.OrderByDescending(s => s.Id).Select(s => (long?)s.Id).FirstOrDefaultAsync(ct);

    public Task<List<ScanEntity>> ListScansAsync(int take, CancellationToken ct = default) =>
        _db.Scans.OrderByDescending(s => s.Id).Take(take).ToListAsync(ct);

    public Task<ScanEntity?> GetScanAsync(long id, CancellationToken ct = default) =>
        _db.Scans.FirstOrDefaultAsync(s => s.Id == id, ct);

    public Task<List<ScriptFileEntity>> GetFilesAsync(long scanId, CancellationToken ct = default) =>
        _db.ScriptFiles.Where(f => f.ScanId == scanId).Include(f => f.Findings).OrderBy(f => f.Path).AsSplitQuery().ToListAsync(ct);

    public async Task<bool> DeleteScanAsync(long id, CancellationToken ct = default) =>
        await _db.Scans.Where(s => s.Id == id).ExecuteDeleteAsync(ct).ConfigureAwait(false) > 0;

    /// <summary>
    /// Retire des fichiers d'un scan (jamais du disque) et recalcule ses compteurs. Renvoie le nombre de fichiers retirés.
    /// </summary>
    public async Task<int> DeleteFilesAsync(long scanId, IReadOnlyCollection<string> paths, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(paths);
        await using var transaction = await _db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
        var removed = 0;
        foreach (var chunk in paths.Distinct().Chunk(500))
        {
            removed += await _db.ScriptFiles.Where(f => f.ScanId == scanId && chunk.Contains(f.Path)).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        }

        // Comme à la fin d'un scan, les scripts non reconnus ne sont pas comptés.
        var files = await _db.ScriptFiles.CountAsync(f => f.ScanId == scanId && f.Language != ScriptLanguage.Unknown, ct).ConfigureAwait(false);
        var reused = await _db.ScriptFiles.CountAsync(f => f.ScanId == scanId && f.Reused, ct).ConfigureAwait(false);
        var findings = await _db.Findings.CountAsync(x => x.ScriptFile!.ScanId == scanId, ct).ConfigureAwait(false);
        await _db.Scans.Where(s => s.Id == scanId).ExecuteUpdateAsync(
            s => s.SetProperty(x => x.FileCount, files).SetProperty(x => x.ReusedCount, reused).SetProperty(x => x.FindingCount, findings),
            ct).ConfigureAwait(false);
        await transaction.CommitAsync(ct).ConfigureAwait(false);
        return removed;
    }

    /// <summary>
    /// Efface tous les scans et les analyses de l'IA. Les avis de l'utilisateur, ses discussions, les langages appris et les
    /// mesures de vitesse sont conservés. L'espace est rendu au disque : les données effacées ne restent pas dans le fichier.
    /// </summary>
    public async Task<int> DeleteAllScansAsync(CancellationToken ct = default)
    {
        int removed;
        await using (var transaction = await _db.Database.BeginTransactionAsync(ct).ConfigureAwait(false))
        {
            removed = await _db.Scans.ExecuteDeleteAsync(ct).ConfigureAwait(false);
            await _db.AiAnalyses.ExecuteDeleteAsync(ct).ConfigureAwait(false);
            await transaction.CommitAsync(ct).ConfigureAwait(false);
        }

        await CompactAsync(ct).ConfigureAwait(false);
        return removed;
    }

    /// <summary>Avis de l'utilisateur pour ces constats, par clé.</summary>
    public async Task<Dictionary<string, FindingAnnotationEntity>> FindAnnotationsAsync(IReadOnlyCollection<string> keys, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(keys);
        var result = new Dictionary<string, FindingAnnotationEntity>(StringComparer.Ordinal);
        foreach (var chunk in keys.Distinct().Chunk(500))
        {
            foreach (var a in await _db.FindingAnnotations.Where(a => chunk.Contains(a.Key)).ToListAsync(ct).ConfigureAwait(false))
            {
                result[a.Key] = a;
            }
        }

        return result;
    }

    /// <summary>Enregistre (ou remplace) un avis ; un avis vide (à vérifier, sans commentaire) est supprimé.</summary>
    public async Task SaveAnnotationAsync(FindingAnnotationEntity annotation, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(annotation);
        await using var transaction = await _db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
        await _db.FindingAnnotations.Where(a => a.Key == annotation.Key).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        if (annotation.Status != FindingStatus.ToReview || annotation.Comment.Length > 0)
        {
            if (annotation.Comment.Length > MaxCommentLength)
            {
                annotation.Comment = annotation.Comment[..MaxCommentLength];
            }

            if (annotation.Example?.Length > MaxExampleLength)
            {
                annotation.Example = annotation.Example[..MaxExampleLength];
            }

            annotation.UpdatedAtUtc = DateTime.UtcNow;
            _db.FindingAnnotations.Add(annotation);
            await _db.SaveChangesAsync(ct).ConfigureAwait(false);
            _db.ChangeTracker.Clear();
        }

        await transaction.CommitAsync(ct).ConfigureAwait(false);
    }

    /// <summary>Constats jugés par l'utilisateur (positif ou faux positif), du plus récent au plus ancien.</summary>
    public Task<List<FindingAnnotationEntity>> ListReviewedAsync(int take, CancellationToken ct = default) =>
        _db.FindingAnnotations.Where(a => a.Status != FindingStatus.ToReview).OrderByDescending(a => a.UpdatedAtUtc).ThenByDescending(a => a.Id).Take(take).ToListAsync(ct);

    /// <summary>Complète un avis enregistré sans son exemple.</summary>
    public Task SetAnnotationExampleAsync(long id, string example, ScriptLanguage language, CancellationToken ct = default) =>
        _db.FindingAnnotations.Where(a => a.Id == id).ExecuteUpdateAsync(s => s.SetProperty(x => x.Example, example).SetProperty(x => x.Language, language), ct);

    /// <summary>Versions connues d'un fichier dans les scans enregistrés, la plus récente d'abord.</summary>
    public Task<List<ScriptFileEntity>> GetVersionsAsync(string path, int take, CancellationToken ct = default) =>
        _db.ScriptFiles.Where(f => f.Path == path).OrderByDescending(f => f.Id).Take(take).Include(f => f.Findings).ToListAsync(ct);

    /// <summary>Règles ignorées par l'utilisateur, de la plus récente à la plus ancienne.</summary>
    public Task<List<RuleExclusionEntity>> ListExclusionsAsync(CancellationToken ct = default) =>
        _db.RuleExclusions.OrderByDescending(e => e.Id).ToListAsync(ct);

    /// <summary>Ignore une règle dans un fichier ou un dossier ; remplace l'exclusion de la même règle au même endroit. Le motif est obligatoire.</summary>
    public async Task<RuleExclusionEntity> SaveExclusionAsync(RuleExclusionEntity exclusion, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(exclusion);
        exclusion.Reason = exclusion.Reason.Trim();
        ArgumentException.ThrowIfNullOrEmpty(exclusion.Reason);
        ArgumentException.ThrowIfNullOrEmpty(exclusion.RuleId);
        ArgumentException.ThrowIfNullOrEmpty(exclusion.Path);
        if (exclusion.Reason.Length > MaxReasonLength)
        {
            exclusion.Reason = exclusion.Reason[..MaxReasonLength];
        }

        exclusion.CreatedAtUtc = DateTime.UtcNow;
        await using var transaction = await _db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
        await _db.RuleExclusions.Where(e => e.RuleId == exclusion.RuleId && e.Path == exclusion.Path).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        _db.RuleExclusions.Add(exclusion);
        await _db.SaveChangesAsync(ct).ConfigureAwait(false);
        _db.ChangeTracker.Clear();
        await transaction.CommitAsync(ct).ConfigureAwait(false);
        return exclusion;
    }

    public async Task<bool> DeleteExclusionAsync(long id, CancellationToken ct = default) =>
        await _db.RuleExclusions.Where(e => e.Id == id).ExecuteDeleteAsync(ct).ConfigureAwait(false) > 0;

    public async Task AddBenchmarkAsync(AiBenchmarkEntity benchmark, CancellationToken ct = default)
    {
        _db.AiBenchmarks.Add(benchmark);
        await _db.SaveChangesAsync(ct).ConfigureAwait(false);
        _db.ChangeTracker.Clear();
    }

    /// <summary>Mesures de vitesse, de la plus récente à la plus ancienne.</summary>
    public Task<List<AiBenchmarkEntity>> ListBenchmarksAsync(CancellationToken ct = default) =>
        _db.AiBenchmarks.OrderByDescending(b => b.Id).ToListAsync(ct);

    public void Dispose() => _db.Dispose();

    public ValueTask DisposeAsync() => _db.DisposeAsync();
}

/// <summary>Résultats connus pour un contenu déjà analysé.</summary>
public sealed record KnownContent(
    ScriptLanguage Language,
    string? LanguageVersion,
    string? LanguageVersionEvidence,
    double DetectionConfidence,
    DetectionMethod DetectionMethod,
    int LineCount,
    IReadOnlyList<Finding> Findings);
