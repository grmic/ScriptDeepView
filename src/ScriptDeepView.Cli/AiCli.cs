using System.CommandLine;
using System.Globalization;
using ScriptDeepView.AI;
using ScriptDeepView.AI.Analysis;
using ScriptDeepView.AI.Embedded;
using ScriptDeepView.AI.Hardware;
using ScriptDeepView.AI.Models;
using ScriptDeepView.Application;
using ScriptDeepView.Application.Settings;
using ScriptDeepView.Core.Localization;

namespace ScriptDeepView.Cli;

/// <summary>Options d'IA communes à <c>scan --ai</c> et <c>ai analyze</c>.</summary>
internal sealed class AiCliOptions
{
    public Option<string> Provider { get; } = new("--ai-provider")
    {
        Description = Strings.Get("Cli.Ai.Provider"),
        HelpName = "auto|embedded|ollama|lmstudio",
        DefaultValueFactory = _ => Environment.GetEnvironmentVariable("SDV_AI_PROVIDER") ?? "auto",
    };

    public Option<string?> Model { get; } = new("--ai-model")
    {
        Description = Strings.Get("Cli.Ai.Model"),
        HelpName = "modèle",
        DefaultValueFactory = _ => Environment.GetEnvironmentVariable("SDV_AI_MODEL"),
    };

    public Option<string?> Url { get; } = new("--ai-url") { Description = Strings.Get("Cli.Ai.Url"), HelpName = "url" };

    public Option<bool> AllowRemote { get; } = new("--ai-allow-remote") { Description = Strings.Get("Cli.Ai.AllowRemote") };

    public Option<int?> MaxFiles { get; } = new("--ai-max-files") { Description = Strings.Get("Cli.Ai.MaxFiles"), HelpName = "N" };

    public Option<bool> OnlyFindings { get; } = new("--ai-only-findings") { Description = Strings.Get("Cli.Ai.OnlyFindings") };

    public Option<bool> NoRedact { get; } = new("--ai-no-redact") { Description = Strings.Get("Cli.Ai.NoRedact") };

    public Option<bool> Force { get; } = new("--ai-force") { Description = Strings.Get("Cli.Ai.Force") };

    public Option<int> Timeout { get; } = new("--ai-timeout")
    {
        Description = Strings.Get("Cli.Ai.Timeout"),
        HelpName = "s",
        DefaultValueFactory = _ => 300,
    };

    public Option<int> Context { get; } = new("--ai-context")
    {
        Description = Strings.Get("Cli.Ai.Context"),
        HelpName = "tokens",
        DefaultValueFactory = _ => ContextBudget.Default,
    };

    public Option<bool> NoSplit { get; } = new("--ai-no-split") { Description = Strings.Get("Cli.Ai.NoSplit") };

    public AiCliOptions()
    {
        Context.Validators.Add(r =>
        {
            if (r.GetValueOrDefault<int>() is < ContextBudget.Min or > ContextBudget.Max)
            {
                r.AddError(Strings.Format("Cli.Error.Context", ContextBudget.Min, ContextBudget.Max));
            }
        });
        MaxFiles.Validators.Add(r =>
        {
            if (r.GetValueOrDefault<int?>() is < 1)
            {
                r.AddError(Strings.Get("Cli.Error.Positive"));
            }
        });
        Timeout.Validators.Add(r =>
        {
            if (r.GetValueOrDefault<int>() < 1)
            {
                r.AddError(Strings.Get("Cli.Error.Positive"));
            }
        });
    }

    public IEnumerable<Option> All => [Provider, Model, Url, AllowRemote, MaxFiles, OnlyFindings, NoRedact, Force, Timeout, Context, NoSplit];

    /// <summary>
    /// Prépare l'analyse IA : fournisseur (« auto » = premier disponible : moteur embarqué avec un modèle, Ollama, LM Studio),
    /// modèle (demandé, sinon recommandé s'il est installé, sinon le premier). <c>null</c> + message si l'IA est indisponible.
    /// </summary>
    public async Task<AiScanOptions?> BuildAsync(ParseResult parse, Analyzers.StaticAnalyzer analyzer, CancellationToken ct)
    {
        var preferences = new AiPreferences(parse.GetValue(Provider) ?? "auto", parse.GetValue(Model), parse.GetValue(Url), parse.GetValue(AllowRemote))
        {
            MaxFiles = parse.GetValue(MaxFiles),
            OnlyWithFindings = parse.GetValue(OnlyFindings),
            NoRedact = parse.GetValue(NoRedact),
            Force = parse.GetValue(Force),
            ContextLength = parse.GetValue(Context),
            SplitLongScripts = !parse.GetValue(NoSplit),
            Timeout = TimeSpan.FromSeconds(parse.GetValue(Timeout)),
            ModelsDirectory = ModelLocation.Current(),
        };
        var prepared = await AiSetup.PrepareAsync(preferences, analyzer, ct: ct);
        if (!prepared.Succeeded)
        {
            ConsoleOutput.Error(prepared.Error!);
            if (prepared.Hint is { } hint)
            {
                ConsoleOutput.Warning(hint);
            }

            return null;
        }

        foreach (var w in prepared.Warnings)
        {
            ConsoleOutput.Warning(w);
        }

        Console.Error.WriteLine(Strings.Format("Cli.Ai.Using", prepared.ProviderName, ConsoleOutput.Safe(prepared.Model!)));
        return prepared.Options;
    }
}

/// <summary>Commandes <c>sdv ai …</c> : état, modèles, téléchargement, analyse d'un scan existant.</summary>
internal static class AiCommands
{
    public static Command Build(Option<FileInfo> db, CliCommands.RuleOptions rules, Func<FileInfo?, CancellationToken, Task<Storage.ScanStore>> openStore)
    {
        var ai = new Command("ai", Strings.Get("Cli.Ai.Description"));
        ai.Add(BuildStatus());
        ai.Add(BuildDownload());
        ai.Add(BuildAnalyze(db, rules, openStore));
        return ai;
    }

    private static Command BuildStatus()
    {
        var command = new Command("status", Strings.Get("Cli.Ai.Status.Description"));
        command.SetAction(async (parse, ct) =>
        {
            var modelsDirectory = ModelLocation.Current();
            var hardware = new HardwareProbe().Probe();
            var rec = new ModelAdvisor().Recommend(hardware);
            ConsoleOutput.PrintHardware(hardware, rec);

            var exitCode = CliCommands.ExitOk;
            Console.WriteLine();
            Console.WriteLine(Strings.Get("Cli.Ai.Status.Providers"));
            foreach (var id in LlmProviderFactory.ProviderIds)
            {
                var p = LlmProviderFactory.Create(new AiProviderSettings(id, ModelsDirectory: modelsDirectory));
                try
                {
                    var available = await p.IsAvailableAsync(ct);
                    IReadOnlyList<LlmModelInfo> models = available ? await p.ListModelsAsync(ct) : [];
                    var embedded = p as EmbeddedLlmProvider;
                    var engineError = embedded?.CheckEngine();
                    ConsoleOutput.PrintProvider(p, available, models, needsModel: embedded is { HasModel: false } && engineError is null);
                    if (embedded is not null && engineError is null)
                    {
                        Console.WriteLine("      " + ConsoleOutput.Safe(embedded.DescribeDevice()));
                    }

                    if (engineError is not null)
                    {
                        ConsoleOutput.Error("    " + ConsoleOutput.Safe(embedded!.UnavailableReason!));
                        exitCode = CliCommands.ExitError;
                    }
                }
                catch (LlmException ex)
                {
                    ConsoleOutput.PrintProvider(p, false, []);
                    ConsoleOutput.Warning("    " + ex.Message);
                }
                finally
                {
                    (p as IDisposable)?.Dispose();
                }
            }

            Console.WriteLine();
            Console.WriteLine(Strings.Get("Cli.Ai.Status.Catalog"));
            Console.WriteLine("  " + Strings.Format("Cli.Ai.Status.Folder", ConsoleOutput.Safe(modelsDirectory)));
            if (ModelLocation.IsMissing(modelsDirectory, ModelDownloader.DefaultModelsDirectory))
            {
                ConsoleOutput.Warning(Strings.Format("Ai.ModelsFolderMissing", ConsoleOutput.Safe(modelsDirectory)));
            }

            foreach (var m in ModelCatalog.Models)
            {
                var installed = File.Exists(ModelDownloader.PathFor(m, modelsDirectory));
                var mark = m == rec.Model ? "★" : " ";
                Console.WriteLine($" {mark} {m.Id,-12} {Gb(m.SizeBytes),8}  ollama: {m.OllamaTag,-12} {(installed ? Strings.Get("Cli.Ai.Status.Installed") : string.Empty)}");
            }

            return exitCode;
        });
        return command;
    }

    private static Command BuildDownload()
    {
        var model = new Argument<string?>("modèle") { Description = Strings.Get("Cli.Ai.Download.Model"), Arity = ArgumentArity.ZeroOrOne };
        var yes = new Option<bool>("--yes", "-y") { Description = Strings.Get("Cli.Ai.Download.Yes") };
        var command = new Command("download", Strings.Get("Cli.Ai.Download.Description")) { model, yes };
        command.SetAction(async (parse, ct) =>
        {
            CatalogModel? target;
            if (parse.GetValue(model) is { } id)
            {
                target = ModelCatalog.Find(id);
                if (target is null)
                {
                    ConsoleOutput.Error(Strings.Format("Cli.Ai.Download.Unknown", ConsoleOutput.Safe(id), string.Join(", ", ModelCatalog.Models.Select(m => m.Id))));
                    return CliCommands.ExitError;
                }
            }
            else
            {
                var rec = new ModelAdvisor().Recommend(new HardwareProbe().Probe());
                target = rec.Model;
                if (target is null)
                {
                    ConsoleOutput.Error(Strings.Get("Ai.Reason.TooSmall"));
                    return CliCommands.ExitError;
                }
            }

            var dir = ModelLocation.Current();
            if (ModelLocation.IsMissing(dir, ModelDownloader.DefaultModelsDirectory))
            {
                ConsoleOutput.Error(Strings.Format("Ai.ModelsFolderMissing", dir));
                return CliCommands.ExitError;
            }

            var path = ModelDownloader.PathFor(target, dir);
            if (File.Exists(path))
            {
                Console.WriteLine(Strings.Format("Cli.Ai.Download.Already", path));
                return CliCommands.ExitOk;
            }

            Console.WriteLine(Strings.Format("Cli.Ai.Download.Confirm", target.DisplayName, Gb(target.SizeBytes), ModelDownloader.SourceUri(target), dir));
            if (!parse.GetValue(yes) && !ConsoleOutput.Confirm(Strings.Get("Cli.Ai.Download.Prompt")))
            {
                Console.WriteLine(Strings.Get("Cli.Ai.Download.Cancelled"));
                return CliCommands.ExitCancelled;
            }

            using var downloader = new ModelDownloader();
            using var progress = new DownloadConsoleProgress();
            try
            {
                var file = await downloader.DownloadAsync(target, dir, progress, ct);
                progress.Complete();
                Console.WriteLine(Strings.Format("Cli.Ai.Download.Done", file));
                return CliCommands.ExitOk;
            }
            catch (OperationCanceledException)
            {
                progress.Complete();
                ModelDownloader.CleanupPartial(target, dir);
                return CliCommands.ExitCancelled;
            }
            catch (Exception ex) when (ex is HttpRequestException or InvalidDataException or IOException or UnauthorizedAccessException)
            {
                progress.Complete();
                ConsoleOutput.Error(Strings.Format("Cli.Ai.Download.Failed", ex.Message));
                return CliCommands.ExitError;
            }
        });
        return command;
    }

    private static Command BuildAnalyze(Option<FileInfo> db, CliCommands.RuleOptions rules, Func<FileInfo?, CancellationToken, Task<Storage.ScanStore>> openStore)
    {
        var id = new Argument<long>("id") { Description = Strings.Get("Cli.Show.Id") };
        var options = new AiCliOptions();
        var command = new Command("analyze", Strings.Get("Cli.Ai.Analyze.Description")) { id };
        foreach (var o in options.All)
        {
            command.Add(o);
        }

        command.SetAction(async (parse, ct) =>
        {
            var analyzer = rules.LoadAnalyzer(parse);
            if (analyzer is null)
            {
                return CliCommands.ExitError;
            }

            var ai = await options.BuildAsync(parse, analyzer, ct);
            if (ai is null)
            {
                return CliCommands.ExitError;
            }

            await using var store = await openStore(parse.GetValue(db), ct);
            using var progress = new ConsoleProgress();
            AiEnrichmentSummary? summary;
            try
            {
                summary = await AiEnrichmentService.RunAsync(parse.GetValue(id), store, ai, progress: progress, ct: ct);
            }
            catch (OperationCanceledException)
            {
                progress.Complete();
                return CliCommands.ExitCancelled;
            }
            finally
            {
                (ai.Analyzer.Provider as IDisposable)?.Dispose();
            }

            progress.Complete();
            if (summary is null)
            {
                ConsoleOutput.Error(Strings.Format("Cli.Error.ScanNotFound", parse.GetValue(id)));
                return CliCommands.ExitError;
            }

            ConsoleOutput.PrintIssues(summary.Issues);
            Console.WriteLine(Strings.Format("Cli.Ai.Analyze.Done", summary.ScanId, summary.Analyzed, summary.NewAnalyses));
            if (summary.TokensPerSecond is { } speed)
            {
                Console.WriteLine(Strings.Format("Ai.Speed", speed.ToString("0.0", CultureInfo.CurrentCulture)));
            }

            return CliCommands.ExitOk;
        });
        return command;
    }

    internal static string Gb(long bytes) => (bytes / (double)ModelCatalog.GiB).ToString("0.0", CultureInfo.CurrentCulture) + " Go";
}

/// <summary>Avancement d'un téléchargement sur une ligne (stderr).</summary>
internal sealed class DownloadConsoleProgress : IProgress<DownloadProgress>, IDisposable
{
    private bool _written;

    public void Report(DownloadProgress value)
    {
        if (Console.IsErrorRedirected)
        {
            return;
        }

        var text = value.Total is { } t and > 0
            ? Strings.Format("Cli.Ai.Download.Progress", AiCommands.Gb(value.Received), AiCommands.Gb(t), (100.0 * value.Received / t).ToString("0", CultureInfo.CurrentCulture))
            : AiCommands.Gb(value.Received);
        Console.Error.Write("\r" + text.PadRight(60));
        _written = true;
    }

    public void Complete()
    {
        if (_written)
        {
            Console.Error.WriteLine();
            _written = false;
        }
    }

    public void Dispose() => Complete();
}
