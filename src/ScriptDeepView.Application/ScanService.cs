using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using ScriptDeepView.Core.Analysis;
using ScriptDeepView.Core.Archives;
using ScriptDeepView.Core.Detection;
using ScriptDeepView.Core.Discovery;
using ScriptDeepView.Core.Hashing;
using ScriptDeepView.Core.Model;
using ScriptDeepView.Core.Signatures;
using ScriptDeepView.Core.Vintage;
using ScriptDeepView.Storage;
using ScriptDeepView.Storage.Entities;

namespace ScriptDeepView.Application;

/// <summary>
/// Orchestration d'un scan : découverte → lecture/hash → détection → analyse statique → stockage SQLite.
/// Ne dépend d'aucune interface : utilisable par la CLI, l'application de bureau ou un futur service web.
/// </summary>
public sealed class ScanService
{
    private const int BatchSize = 64;

    private readonly IScriptAnalyzer _analyzer;
    private readonly LanguageDetector _detector = new();
    private readonly VersionDetector _versionDetector = new();
    private readonly SignatureVerifier _signatures = new();

    public ScanService(IScriptAnalyzer analyzer) => _analyzer = analyzer;

    public static string ToolVersion { get; } =
        typeof(ScanService).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0.0.0";

    public IScriptAnalyzer Analyzer => _analyzer;

    public async Task<ScanSummary> RunAsync(ScanRequest request, ScanStore store, IProgress<ScanProgress>? progress = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(store);
        var stopwatch = Stopwatch.StartNew();
        var learned = await LoadLearnedAsync(store, ct).ConfigureAwait(false);
        var options = learned.Extensions.Count == 0
            ? request.Discovery
            : request.Discovery with { AdditionalExtensions = [.. request.Discovery.AdditionalExtensions.Union(learned.Extensions, StringComparer.OrdinalIgnoreCase)] };
        var scan = await store.BeginScanAsync(options.Roots.Select(r => r.MaxDepth is null ? r.Path : $"{r.Path} (≤{r.MaxDepth})"), ToolVersion, _analyzer.RulesetVersion, options.Archives.Enabled, ct).ConfigureAwait(false);
        var state = new RunState(request, scan.Id, progress, request.Ai is null ? null : new AiEnricher(request.Ai), learned);
        var status = ScanStatus.Completed;

        try
        {
            var discovery = new ScriptDiscovery(options);
            var batch = new List<DiscoveredFile>(BatchSize);
            await foreach (var file in discovery.DiscoverAsync(ct).ConfigureAwait(false))
            {
                batch.Add(file);
                if (batch.Count == BatchSize)
                {
                    await ProcessBatchAsync(batch, state, store, ct).ConfigureAwait(false);
                    batch.Clear();
                }
            }

            if (batch.Count > 0)
            {
                await ProcessBatchAsync(batch, state, store, ct).ConfigureAwait(false);
            }

            if (discovery.InaccessibleCount > 0)
            {
                state.Issues.Add(new ScanIssue(string.Empty, "Inaccessible", discovery.InaccessibleCount.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            }
        }
        catch (OperationCanceledException)
        {
            status = ScanStatus.Cancelled;
        }
        catch (Exception ex)
        {
            status = ScanStatus.Failed;
            state.Issues.Add(new ScanIssue(string.Empty, "Fatal", ex.Message));
        }

        await store.CompleteScanAsync(scan.Id, status, state.Files, state.Reused, state.Findings, state.Errors, CancellationToken.None).ConfigureAwait(false);
        if (state.Ai is { } ai)
        {
            await store.SetScanAiAsync(scan.Id, ai.ProviderId, ai.Model, ai.Analyzed, CancellationToken.None).ConfigureAwait(false);
            await ai.SaveBenchmarkAsync(scan.Id, store, CancellationToken.None).ConfigureAwait(false);
        }

        return new ScanSummary(scan.Id, status, state.Files, state.Reused, state.Findings, state.Errors, [.. state.Issues], stopwatch.Elapsed, state.Ai?.Analyzed ?? 0, state.Unknown, state.Ai?.AverageTokensPerSecond);
    }

    private async Task ProcessBatchAsync(List<DiscoveredFile> batch, RunState state, ScanStore store, CancellationToken ct)
    {
        var request = state.Request;
        var parallel = new ParallelOptions
        {
            CancellationToken = ct,
            MaxDegreeOfParallelism = request.MaxParallelism ?? Environment.ProcessorCount,
        };

        // 1. Lecture, hash, décodage, détection du langage (en parallèle).
        var prepared = new ConcurrentBag<PreparedScript>();
        var unknown = new ConcurrentBag<PreparedScript>();
        await Parallel.ForEachAsync(batch, parallel, async (file, token) =>
        {
            var ext = Path.GetExtension(file.FullPath);
            if (request.Discovery.Archives.Enabled && ArchiveOptions.IsArchiveExtension(ext))
            {
                var warnings = new List<ArchiveWarning>();
                var explorer = new ArchiveExplorer(request.Discovery.Archives, request.Discovery.MaxFileSizeBytes, request.Discovery.IncludeExtensionlessFiles);
                foreach (var entry in explorer.Explore(file.FullPath, warnings, token))
                {
                    if (request.OnlyPaths?.Contains(entry.VirtualPath) == false)
                    {
                        continue;
                    }

                    Prepare(entry.VirtualPath, entry.Content, entry.LastWriteTimeUtc, inArchive: true, prepared, unknown, state.Learned, state.Issues);
                }

                foreach (var w in warnings)
                {
                    state.Issues.Add(new ScanIssue(w.Path, "Archive" + w.Kind, w.Detail));
                    if (w.Kind == ArchiveWarningKind.Unreadable)
                    {
                        state.AddError();
                    }
                }

                return;
            }

            byte[] data;
            try
            {
                data = await File.ReadAllBytesAsync(file.FullPath, token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                state.Issues.Add(new ScanIssue(file.FullPath, "Unreadable", ex.Message));
                state.AddError();
                return;
            }

            Prepare(file.FullPath, data, file.LastWriteTimeUtc, inArchive: false, prepared, unknown, state.Learned, state.Issues);
        }).ConfigureAwait(false);

        // 1 bis. Fichiers non reconnus : l'IA, si elle est active, propose un langage ; sinon ils sont enregistrés comme inconnus.
        var unknownEntities = new List<ScriptFileEntity>();
        foreach (var u in unknown.OrderBy(u => u.Source.Path, StringComparer.Ordinal))
        {
            var guess = state.Ai is { } enricher
                ? await enricher.IdentifyLanguageAsync(u.Source, state.Learned, state.Issues.Add, ct).ConfigureAwait(false)
                : null;
            if (guess is not null)
            {
                prepared.Add(u with { Source = new ScriptSource(u.Source.Path, u.Source.Content, guess.Language), Detection = guess });
                state.AddUnknown(); // supposition de l'IA : à confirmer par l'utilisateur
                continue;
            }

            unknownEntities.Add(new ScriptFileEntity
            {
                ScanId = state.ScanId,
                Path = u.Source.Path,
                InArchive = u.InArchive,
                SizeBytes = u.Size,
                LastWriteTimeUtc = u.LastWriteUtc,
                Sha256 = u.Sha256,
                Language = ScriptLanguage.Unknown,
                DetectionMethod = DetectionMethod.None,
                LineCount = u.Source.Lines.Count,
            });
            state.AddUnknown();
        }

        if (unknownEntities.Count > 0)
        {
            await store.AddFilesAsync(unknownEntities, ct).ConfigureAwait(false);
        }

        if (prepared.IsEmpty)
        {
            return;
        }

        // 2. Contenus déjà analysés avec les mêmes règles : pas de réanalyse.
        var known = request.Force
            ? []
            : await store.FindKnownAsync(prepared.Select(p => p.Sha256).ToArray(), _analyzer.RulesetVersion, ct).ConfigureAwait(false);

        // 3. Analyse statique (en parallèle) et construction des entités.
        var entities = new ConcurrentBag<ScriptFileEntity>();
        var aiCandidates = new ConcurrentBag<AiCandidate>();
        await Parallel.ForEachAsync(prepared, parallel, (p, token) =>
        {
            token.ThrowIfCancellationRequested();
            IReadOnlyList<Finding> findings;
            bool reused;
            var skipped = new List<SkippedCheck>();
            // Résultats repris seulement si le langage n'a pas changé (une correction de l'utilisateur peut l'avoir modifié).
            if (known.TryGetValue(p.Sha256, out var k) && k.Language == p.Detection.Language)
            {
                findings = k.Findings;
                reused = true;
            }
            else if (state.SessionCache.TryGetValue(p.Sha256 + "|" + p.Detection.Language, out var cached))
            {
                findings = cached;
                reused = false;
            }
            else
            {
                findings = _analyzer.Analyze(p.Source, skipped);
                if (skipped.Count == 0)
                {
                    state.SessionCache.TryAdd(p.Sha256 + "|" + p.Detection.Language, findings);
                }
                else
                {
                    state.Issues.Add(new ScanIssue(p.Source.Path, "RuleTimeout", DescribeSkipped(skipped)));
                }

                reused = false;
            }

            var version = _versionDetector.Detect(p.Detection.Language, p.Source.Content, p.Source.Dialect);
            if (state.Ai is not null)
            {
                aiCandidates.Add(new AiCandidate(p.Source, p.Sha256, version?.Version, findings));
            }

            entities.Add(new ScriptFileEntity
            {
                ScanId = state.ScanId,
                Path = p.Source.Path,
                InArchive = p.InArchive,
                SizeBytes = p.Size,
                LastWriteTimeUtc = p.LastWriteUtc,
                Sha256 = p.Sha256,
                Language = p.Detection.Language,
                LanguageVersion = version?.Version,
                LanguageVersionEvidence = version?.Evidence,
                DetectionConfidence = p.Detection.Confidence,
                DetectionMethod = p.Detection.Method,
                LineCount = p.Source.Lines.Count,
                Signature = p.Source.Signature?.Status,
                SignatureSigner = p.Source.Signature?.Signer,
                SignatureIssuer = p.Source.Signature?.Issuer,
                SignatureThumbprint = p.Source.Signature?.Thumbprint,
                SignatureTimestampUtc = p.Source.Signature?.TimestampUtc,
                Reused = reused,
                Incomplete = skipped.Count > 0,
                Findings = findings.Select(f => new FindingEntity
                {
                    RuleId = f.RuleId,
                    Category = f.Category,
                    Severity = f.Severity,
                    Line = f.Line,
                    Column = f.Column,
                    Snippet = f.Snippet,
                }).ToList(),
            });
            state.Add(reused, findings.Count, p.Source.Path);
            return ValueTask.CompletedTask;
        }).ConfigureAwait(false);

        // 4. Écriture en base (un seul écrivain).
        await store.AddFilesAsync(entities.OrderBy(e => e.Path, StringComparer.Ordinal), ct).ConfigureAwait(false);

        // 5. Analyse IA des nouveaux contenus (séquentielle : le modèle local occupe déjà toute la machine).
        if (state.Ai is { } ai)
        {
            await ai.ProcessAsync(
                aiCandidates.OrderBy(c => c.Source.Path, StringComparer.Ordinal),
                store,
                state.Issues.Add,
                state.ReportAi,
                ct).ConfigureAwait(false);
            state.ReportAi(null, ai.AverageTokensPerSecond);
        }
    }

    /// <summary>« SDV-SH-001:12, SDV-SH-004:3+ » : règle et ligne (« + » : et les suivantes ; sans ligne : fichier entier).</summary>
    private static string DescribeSkipped(List<SkippedCheck> skipped)
    {
        const int max = 5;
        var text = string.Join(", ", skipped.Take(max).Select(s => s.Line == 0 ? s.RuleId : $"{s.RuleId}:{s.Line}{(s.AndAfter ? "+" : string.Empty)}"));
        return skipped.Count > max ? $"{text}, +{skipped.Count - max}" : text;
    }

    private void Prepare(string path, byte[] data, DateTime? lastWriteUtc, bool inArchive, ConcurrentBag<PreparedScript> output, ConcurrentBag<PreparedScript> unknown, LearnedLanguages learned, ConcurrentBag<ScanIssue> issues)
    {
        var decoded = TextDecoder.Decode(data, path);
        if (decoded is null)
        {
            // Un vieux programme illisible est signalé, plutôt que d'être passé sous silence.
            var format = TokenizedBasic.UnsupportedFormat(data);
            var isBasic = Path.GetExtension(path).Equals(".bas", StringComparison.OrdinalIgnoreCase);
            if (isBasic || (format is not null && Path.GetExtension(path).Length == 0))
            {
                issues.Add(new ScanIssue(path, "BasicFormat", format));
            }

            return;
        }

        var text = decoded.Text;

        var sha = FileHasher.Sha256(data);
        var detection = learned.Refine(
            decoded.Dialect == BasicDialect.Unknown ? _detector.Detect(path, text) : new LanguageDetection(ScriptLanguage.Basic, 0.95, DetectionMethod.Content),
            sha,
            path,
            text);
        if (detection.Language == ScriptLanguage.Unknown)
        {
            // Seuls les fichiers qui se déclarent exécutables (shebang) sont signalés comme scripts non reconnus :
            // les autres fichiers texte sans extension (README, LICENSE…) restent ignorés.
            if (Shebang.GetInterpreter(text) is not null)
            {
                unknown.Add(new PreparedScript(new ScriptSource(path, text, ScriptLanguage.Unknown), detection, sha, data.LongLength, lastWriteUtc, inArchive));
            }

            return;
        }

        output.Add(new PreparedScript(
            new ScriptSource(path, text, detection.Language)
            {
                Dialect = decoded.Dialect,
                Signature = detection.Language == ScriptLanguage.PowerShell ? _signatures.Verify(data, text) : null,
            },
            detection,
            sha,
            data.LongLength,
            lastWriteUtc,
            inArchive));
    }

    private static async Task<LearnedLanguages> LoadLearnedAsync(ScanStore store, CancellationToken ct)
    {
        var corrections = await store.ListCorrectionsAsync(ct).ConfigureAwait(false);
        return corrections.Count == 0 ? LearnedLanguages.Empty : new LearnedLanguages(corrections.Select(LanguageLearning.ToExample));
    }

    private sealed record PreparedScript(ScriptSource Source, LanguageDetection Detection, string Sha256, long Size, DateTime? LastWriteUtc, bool InArchive);

    private sealed class RunState(ScanRequest request, long scanId, IProgress<ScanProgress>? progress, AiEnricher? ai, LearnedLanguages learned)
    {
        private int _files;
        private int _unknown;
        private int _reused;
        private int _findings;
        private int _errors;

        public ScanRequest Request { get; } = request;

        public AiEnricher? Ai { get; } = ai;

        public LearnedLanguages Learned { get; } = learned;

        public int Unknown => _unknown;

        public void AddUnknown() => Interlocked.Increment(ref _unknown);

        public long ScanId { get; } = scanId;

        public ConcurrentBag<ScanIssue> Issues { get; } = [];

        public ConcurrentDictionary<string, IReadOnlyList<Finding>> SessionCache { get; } = new(StringComparer.Ordinal);

        public int Files => _files;

        public int Reused => _reused;

        public int Findings => _findings;

        public int Errors => _errors;

        public void AddError() => Interlocked.Increment(ref _errors);

        public void Add(bool reused, int findings, string path)
        {
            var files = Interlocked.Increment(ref _files);
            if (reused)
            {
                Interlocked.Increment(ref _reused);
            }

            Interlocked.Add(ref _findings, findings);
            progress?.Report(new ScanProgress(files, _reused, _findings, _errors, path, Ai?.Analyzed ?? 0));
        }

        public void ReportAi(string? path, double? speed) =>
            progress?.Report(new ScanProgress(_files, _reused, _findings, _errors, null, Ai?.Analyzed ?? 0, path, speed));
    }
}
