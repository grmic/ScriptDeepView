using System.CommandLine;
using System.Globalization;
using ScriptDeepView.Analyzers;
using ScriptDeepView.Analyzers.Loading;
using ScriptDeepView.Application;
using ScriptDeepView.Application.Reporting;
using ScriptDeepView.Application.Settings;
using ScriptDeepView.Core.Archives;
using ScriptDeepView.Core.Discovery;
using ScriptDeepView.Core.Localization;
using ScriptDeepView.Core.Model;
using ScriptDeepView.Storage;

namespace ScriptDeepView.Cli;

/// <summary>Définition des commandes de <c>sdv</c>.</summary>
internal static class CliCommands
{
    public const int ExitOk = 0;
    public const int ExitFindings = 1;
    public const int ExitError = 2;
    public const int ExitCancelled = 3;

    public static RootCommand Build()
    {
        var lang = new Option<string>("--lang", "-l")
        {
            Description = Strings.Get("Cli.Option.Lang"),
            Recursive = true,
            HelpName = "fr|en",
        };
        var db = new Option<FileInfo>("--db")
        {
            Description = Strings.Format("Cli.Option.Db", DatabaseLocation.Resolve(AppSettingsStore.Load(AppSettingsStore.DefaultPath), ScanStore.DefaultDatabasePath)),
            Recursive = true,
            HelpName = "fichier",
        };

        var rules = new RuleOptions(
            new Option<string[]>("--rules", "-r") { Description = Strings.Format("Cli.Option.Rules", RuleSources.DefaultUserDirectory), Recursive = true, HelpName = "chemin" },
            new Option<string[]>("--disable-rule") { Description = Strings.Get("Cli.Option.DisableRule"), Recursive = true, HelpName = "id" },
            new Option<bool>("--no-user-rules") { Description = Strings.Get("Cli.Option.NoUserRules"), Recursive = true });

        var root = new RootCommand(Strings.Get("Cli.Root.Description")) { lang, db, rules.Paths, rules.Disabled, rules.NoUserRules };
        root.Add(BuildScan(db, rules));
        root.Add(BuildHistory(db));
        root.Add(BuildShow(db, rules));
        root.Add(BuildDelete(db));
        root.Add(BuildDiff(db, rules));
        root.Add(BuildRules(rules));
        root.Add(AiCommands.Build(db, rules, OpenStoreAsync));
        root.Add(LangCommands.Build(db, OpenStoreAsync));
        root.Add(IgnoreCommands.Build(db, rules, OpenStoreAsync));
        return root;
    }

    /// <summary>Options communes de sélection des règles.</summary>
    internal sealed record RuleOptions(Option<string[]> Paths, Option<string[]> Disabled, Option<bool> NoUserRules)
    {
        /// <summary>Charge les règles ; affiche les erreurs et renvoie <c>null</c> si un fichier est invalide.</summary>
        public StaticAnalyzer? LoadAnalyzer(ParseResult parse)
        {
            var set = RuleLoader.Load(new RuleSources
            {
                Paths = parse.GetValue(Paths) ?? [],
                Disabled = parse.GetValue(Disabled) ?? [],
                IncludeUserDirectory = !parse.GetValue(NoUserRules),
            });
            if (!set.IsValid)
            {
                ConsoleOutput.Error(Strings.Format("Cli.Error.Rules", set.Errors.Count));
                foreach (var e in set.Errors)
                {
                    ConsoleOutput.Error("  " + ConsoleOutput.Safe(e.ToString()));
                }

                return null;
            }

            return new StaticAnalyzer(set.Rules);
        }
    }

    private static Command BuildScan(Option<FileInfo> db, RuleOptions rules)
    {
        var paths = new Argument<string[]>("chemins") { Description = Strings.Get("Cli.Scan.Paths"), Arity = ArgumentArity.OneOrMore };
        var depth = new Option<int?>("--depth", "-d") { Description = Strings.Get("Cli.Scan.Depth"), HelpName = "N" };
        var depthFor = new Option<string[]>("--depth-for") { Description = Strings.Get("Cli.Scan.DepthFor"), HelpName = "chemin=N", AllowMultipleArgumentsPerToken = false };
        var archives = new Option<bool>("--archives", "-a") { Description = Strings.Get("Cli.Scan.Archives") };
        var archiveDepth = new Option<int>("--archive-depth") { Description = Strings.Get("Cli.Scan.ArchiveDepth"), HelpName = "N", DefaultValueFactory = _ => new ArchiveOptions().MaxDepth };
        var exclude = new Option<string[]>("--exclude", "-x") { Description = Strings.Get("Cli.Scan.Exclude"), HelpName = "glob" };
        var excludeDir = new Option<string[]>("--exclude-dir") { Description = Strings.Get("Cli.Scan.ExcludeDir"), HelpName = "nom" };
        var noDefaultExcludes = new Option<bool>("--no-default-excludes") { Description = Strings.Format("Cli.Scan.NoDefaultExcludes", string.Join(", ", DiscoveryOptions.DefaultExcludedDirectories)) };
        var maxSize = new Option<double>("--max-size") { Description = Strings.Get("Cli.Scan.MaxSize"), DefaultValueFactory = _ => 5, HelpName = "Mo" };
        var noExtensionless = new Option<bool>("--no-extensionless") { Description = Strings.Get("Cli.Scan.NoExtensionless") };
        var force = new Option<bool>("--force", "-f") { Description = Strings.Get("Cli.Scan.Force") };
        var json = new Option<FileInfo?>("--json") { Description = Strings.Get("Cli.Option.Json"), HelpName = "fichier" };
        var exports = new ExportOptions();
        var minSeverity = MinSeverityOption();
        var failOn = new Option<Severity?>("--fail-on") { Description = Strings.Get("Cli.Scan.FailOn") };
        var parallel = new Option<int?>("--parallel", "-p") { Description = Strings.Get("Cli.Scan.Parallel"), HelpName = "N" };
        var quiet = new Option<bool>("--quiet", "-q") { Description = Strings.Get("Cli.Scan.Quiet") };
        var ai = new Option<bool>("--ai") { Description = Strings.Get("Cli.Scan.Ai") };
        var aiOptions = new AiCliOptions();

        depth.Validators.Add(r =>
        {
            if (r.GetValueOrDefault<int?>() is < 0)
            {
                r.AddError(Strings.Get("Cli.Error.NegativeDepth"));
            }
        });

        maxSize.Validators.Add(r =>
        {
            if (r.GetValueOrDefault<double>() <= 0)
            {
                r.AddError(Strings.Get("Cli.Error.Positive"));
            }
        });
        parallel.Validators.Add(r =>
        {
            if (r.GetValueOrDefault<int?>() is < 1)
            {
                r.AddError(Strings.Get("Cli.Error.Positive"));
            }
        });
        archiveDepth.Validators.Add(r =>
        {
            if (r.GetValueOrDefault<int>() < 1)
            {
                r.AddError(Strings.Get("Cli.Error.Positive"));
            }
        });

        var command = new Command("scan", Strings.Get("Cli.Scan.Description"))
        {
            paths, depth, depthFor, archives, archiveDepth, exclude, excludeDir, noDefaultExcludes, maxSize, noExtensionless,
            force, json, exports.Html, exports.Sarif, exports.SarifBase, exports.IncludeFalsePositives, minSeverity, failOn, parallel, quiet, ai,
        };
        foreach (var o in aiOptions.All)
        {
            command.Add(o);
        }

        command.SetAction(async (parse, ct) =>
        {
            List<ScanRoot> roots;
            try
            {
                roots = RootParser.Parse(parse.GetValue(paths) ?? [], parse.GetValue(depthFor) ?? []);
            }
            catch (FormatException ex)
            {
                ConsoleOutput.Error(ex.Message);
                return ExitError;
            }

            var excludedDirs = parse.GetValue(noDefaultExcludes) ? new List<string>() : [.. DiscoveryOptions.DefaultExcludedDirectories];
            excludedDirs.AddRange(parse.GetValue(excludeDir) ?? []);
            var options = new DiscoveryOptions
            {
                Roots = roots,
                MaxDepth = parse.GetValue(depth),
                ExcludedDirectoryNames = excludedDirs,
                SkipBuildOutput = !parse.GetValue(noDefaultExcludes),
                ExcludePatterns = parse.GetValue(exclude) ?? [],
                MaxFileSizeBytes = (long)(parse.GetValue(maxSize) * 1024 * 1024),
                IncludeExtensionlessFiles = !parse.GetValue(noExtensionless),
                Archives = new ArchiveOptions { Enabled = parse.GetValue(archives), MaxDepth = parse.GetValue(archiveDepth) },
            };

            var missing = roots.Where(r => !Directory.Exists(r.Path) && !File.Exists(r.Path)).ToList();
            foreach (var m in missing)
            {
                ConsoleOutput.Warning(Strings.Format("Cli.Warning.PathNotFound", m.Path));
            }

            if (missing.Count == roots.Count)
            {
                return ExitError;
            }

            var analyzer = rules.LoadAnalyzer(parse);
            if (analyzer is null)
            {
                return ExitError;
            }

            AiScanOptions? aiScan = null;
            if (parse.GetValue(ai))
            {
                aiScan = await aiOptions.BuildAsync(parse, analyzer, ct);
                if (aiScan is null)
                {
                    return ExitError;
                }
            }

            await using var store = await OpenStoreAsync(parse.GetValue(db), ct);
            var service = new ScanService(analyzer);
            var isQuiet = parse.GetValue(quiet);
            using var progress = isQuiet ? null : new ConsoleProgress();
            ScanSummary summary;
            try
            {
                summary = await service.RunAsync(new ScanRequest(options, parse.GetValue(force), parse.GetValue(parallel), aiScan), store, progress, ct);
            }
            finally
            {
                (aiScan?.Analyzer.Provider as IDisposable)?.Dispose();
            }

            progress?.Complete();

            var report = await ScanReportBuilder.BuildAsync(store, summary.ScanId, analyzer.Describe, parse.GetValue(minSeverity), CancellationToken.None);
            if (report is null)
            {
                return ExitError;
            }

            report = ReportFilter.Apply(report, parse.GetValue(exports.IncludeFalsePositives));
            if (!isQuiet)
            {
                ConsoleOutput.PrintReport(report);
                ConsoleOutput.PrintIssues(summary.Issues);
                ConsoleOutput.PrintSummary(summary);
            }

            if (parse.GetValue(json) is { } jsonFile)
            {
                await WriteReportAsync(report, ReportFormat.Json, jsonFile);
            }

            await exports.WriteAsync(parse, report);

            if (summary.Status == Storage.Entities.ScanStatus.Cancelled)
            {
                return ExitCancelled;
            }

            if (summary.Status == Storage.Entities.ScanStatus.Failed)
            {
                return ExitError;
            }

            var threshold = parse.GetValue(failOn);
            return threshold is { } t && report.Files.SelectMany(f => f.Findings).Any(f => !ReportFilter.IsFalsePositive(f.UserStatus) && f.ExclusionReason is null && Enum.Parse<Severity>(f.Severity) >= t) ? ExitFindings : ExitOk;
        });
        return command;
    }

    private static Command BuildHistory(Option<FileInfo> db)
    {
        var limit = new Option<int>("--limit", "-n") { Description = Strings.Get("Cli.History.Limit"), DefaultValueFactory = _ => 20 };
        var command = new Command("history", Strings.Get("Cli.History.Description")) { limit };
        command.SetAction(async (parse, ct) =>
        {
            await using var store = await OpenStoreAsync(parse.GetValue(db), ct);
            ConsoleOutput.PrintHistory(await store.ListScansAsync(Math.Max(1, parse.GetValue(limit)), ct));
            return ExitOk;
        });
        return command;
    }

    private static Command BuildShow(Option<FileInfo> db, RuleOptions rules)
    {
        var id = new Argument<long>("id") { Description = Strings.Get("Cli.Show.Id") };
        var json = new Option<FileInfo?>("--json") { Description = Strings.Get("Cli.Option.Json"), HelpName = "fichier" };
        var minSeverity = MinSeverityOption();
        var exports = new ExportOptions();
        var command = new Command("show", Strings.Get("Cli.Show.Description")) { id, json, exports.Html, exports.Sarif, exports.SarifBase, exports.IncludeFalsePositives, minSeverity };
        command.SetAction(async (parse, ct) =>
        {
            var analyzer = rules.LoadAnalyzer(parse);
            if (analyzer is null)
            {
                return ExitError;
            }

            await using var store = await OpenStoreAsync(parse.GetValue(db), ct);
            var report = await ScanReportBuilder.BuildAsync(store, parse.GetValue(id), analyzer.Describe, parse.GetValue(minSeverity), ct);
            if (report is null)
            {
                ConsoleOutput.Error(Strings.Format("Cli.Error.ScanNotFound", parse.GetValue(id)));
                return ExitError;
            }

            report = ReportFilter.Apply(report, parse.GetValue(exports.IncludeFalsePositives));
            var exported = await exports.WriteAsync(parse, report);
            if (parse.GetValue(json) is { } file)
            {
                await WriteReportAsync(report, ReportFormat.Json, file);
            }
            else if (!exported)
            {
                ConsoleOutput.PrintReport(report);
            }

            return ExitOk;
        });
        return command;
    }

    private static Command BuildDelete(Option<FileInfo> db)
    {
        var id = new Argument<long>("id") { Description = Strings.Get("Cli.Show.Id") };
        var command = new Command("delete", Strings.Get("Cli.Delete.Description")) { id };
        command.SetAction(async (parse, ct) =>
        {
            await using var store = await OpenStoreAsync(parse.GetValue(db), ct);
            if (!await store.DeleteScanAsync(parse.GetValue(id), ct))
            {
                ConsoleOutput.Error(Strings.Format("Cli.Error.ScanNotFound", parse.GetValue(id)));
                return ExitError;
            }

            Console.WriteLine(Strings.Format("Cli.Delete.Done", parse.GetValue(id)));
            return ExitOk;
        });
        return command;
    }

    private static Command BuildRules(RuleOptions rules)
    {
        var language = new Option<ScriptLanguage?>("--language") { Description = Strings.Get("Cli.Rules.Language") };
        var validate = new Option<string?>("--validate") { Description = Strings.Get("Cli.Rules.Validate"), HelpName = "chemin" };
        var command = new Command("rules", Strings.Get("Cli.Rules.Description")) { language, validate };
        command.SetAction(parse =>
        {
            if (parse.GetValue(validate) is { } path)
            {
                var set = RuleLoader.Validate(path);
                if (!set.IsValid)
                {
                    ConsoleOutput.Error(Strings.Format("Cli.Error.Rules", set.Errors.Count));
                    foreach (var e in set.Errors)
                    {
                        ConsoleOutput.Error("  " + ConsoleOutput.Safe(e.ToString()));
                    }

                    return ExitError;
                }

                Console.WriteLine(Strings.Format("Cli.Rules.Valid", set.Rules.Count, set.Files.Count));
                return ExitOk;
            }

            var analyzer = rules.LoadAnalyzer(parse);
            if (analyzer is null)
            {
                return ExitError;
            }

            var filter = parse.GetValue(language);
            ConsoleOutput.PrintRules(analyzer.Rules.Where(r => filter is null || r.Descriptor.AppliesTo(filter.Value)), analyzer.RulesetVersion);
            return ExitOk;
        });
        return command;
    }

    private static Option<Severity> MinSeverityOption() => new("--min-severity", "-s")
    {
        Description = Strings.Get("Cli.Option.MinSeverity"),
        DefaultValueFactory = _ => Severity.Info,
    };

    private static Task<ScanStore> OpenStoreAsync(FileInfo? db, CancellationToken ct) =>
        db is not null
            ? ScanStore.OpenAsync(db.FullName, ct)
            : DatabaseLocation.OpenAsync(AppSettingsStore.Load(AppSettingsStore.DefaultPath), ScanStore.DefaultDatabasePath, ct);

    internal static async Task WriteReportAsync(ScanReport report, ReportFormat format, FileInfo file, string? sarifBase = null)
    {
        var path = await ReportExporter.WriteFileAsync(report, format, file.FullName, sarifBase);
        Console.WriteLine(Strings.Format("Cli.Report.Written", ReportExporter.Extension(format).ToUpperInvariant(), path));
    }

    private static Command BuildDiff(Option<FileInfo> db, RuleOptions rules)
    {
        var baseline = new Argument<long>("ancien") { Description = Strings.Get("Cli.Diff.Baseline") };
        var current = new Argument<long>("récent") { Description = Strings.Get("Cli.Diff.Current") };
        var command = new Command("diff", Strings.Get("Cli.Diff.Description")) { baseline, current };
        command.SetAction(async (parse, ct) =>
        {
            var analyzer = rules.LoadAnalyzer(parse);
            if (analyzer is null)
            {
                return ExitError;
            }

            await using var store = await OpenStoreAsync(parse.GetValue(db), ct);
            var a = await ScanReportBuilder.BuildAsync(store, parse.GetValue(baseline), analyzer.Describe, ct: ct);
            var b = await ScanReportBuilder.BuildAsync(store, parse.GetValue(current), analyzer.Describe, ct: ct);
            if (a is null || b is null)
            {
                ConsoleOutput.Error(Strings.Format("Cli.Error.ScanNotFound", a is null ? parse.GetValue(baseline) : parse.GetValue(current)));
                return ExitError;
            }

            var diff = ScanComparison.Compare(ReportFilter.Apply(a), ReportFilter.Apply(b));
            ConsoleOutput.PrintDiff(diff);
            return diff.NewFindings.Count > 0 ? ExitFindings : ExitOk;
        });
        return command;
    }

    /// <summary>Options d'export HTML et SARIF communes à <c>scan</c> et <c>show</c>.</summary>
    internal sealed class ExportOptions
    {
        public Option<FileInfo?> Html { get; } = new("--html") { Description = Strings.Get("Cli.Option.Html"), HelpName = "fichier" };

        public Option<FileInfo?> Sarif { get; } = new("--sarif") { Description = Strings.Get("Cli.Option.Sarif"), HelpName = "fichier" };

        public Option<DirectoryInfo?> SarifBase { get; } = new("--sarif-base") { Description = Strings.Get("Cli.Option.SarifBase"), HelpName = "dossier" };

        public Option<bool> IncludeFalsePositives { get; } = new("--include-false-positives") { Description = Strings.Get("Cli.Option.IncludeFalsePositives") };

        /// <summary>Écrit les exports demandés ; vrai si au moins un fichier a été écrit.</summary>
        public async Task<bool> WriteAsync(ParseResult parse, ScanReport report)
        {
            var any = false;
            if (parse.GetValue(Html) is { } html)
            {
                await WriteReportAsync(report, ReportFormat.Html, html);
                any = true;
            }

            if (parse.GetValue(Sarif) is { } sarif)
            {
                await WriteReportAsync(report, ReportFormat.Sarif, sarif, parse.GetValue(SarifBase)?.FullName);
                any = true;
            }

            return any;
        }
    }
}

/// <summary>Analyse des chemins et des profondeurs par chemin (<c>--depth-for chemin=N</c>).</summary>
internal static class RootParser
{
    public static List<ScanRoot> Parse(IEnumerable<string> paths, IEnumerable<string> depthFor)
    {
        var depths = new Dictionary<string, int>(OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase);
        foreach (var spec in depthFor)
        {
            var idx = spec.LastIndexOf('=');
            if (idx <= 0 || !int.TryParse(spec.AsSpan(idx + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var n))
            {
                throw new FormatException(Strings.Format("Cli.Error.DepthFor", spec));
            }

            depths[Normalize(spec[..idx])] = n;
        }

        var roots = new List<ScanRoot>();
        foreach (var p in paths)
        {
            var full = Normalize(p);
            roots.Add(new ScanRoot(full, depths.TryGetValue(full, out var d) ? d : null));
            depths.Remove(full);
        }

        // Un chemin présent uniquement dans --depth-for est ajouté aux emplacements.
        roots.AddRange(depths.Select(kv => new ScanRoot(kv.Key, kv.Value)));
        return roots;
    }

    private static string Normalize(string path) =>
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
}
