using System.CommandLine;
using System.Globalization;
using ScriptDeepView.Application;
using ScriptDeepView.Core.Localization;
using ScriptDeepView.Core.Model;
using ScriptDeepView.Storage;

namespace ScriptDeepView.Cli;

/// <summary>Commandes <c>sdv lang …</c> : enseigner le langage d'un fichier non reconnu, lister et retirer les corrections.</summary>
internal static class LangCommands
{
    public static Command Build(Option<FileInfo> db, Func<FileInfo?, CancellationToken, Task<ScanStore>> openStore)
    {
        var lang = new Command("lang", Strings.Get("Cli.Lang.Description"));
        lang.Add(BuildSet(db, openStore));
        lang.Add(BuildList(db, openStore));
        lang.Add(BuildRemove(db, openStore));
        lang.Add(BuildUnknown(db, openStore));
        return lang;
    }

    private static Command BuildSet(Option<FileInfo> db, Func<FileInfo?, CancellationToken, Task<ScanStore>> openStore)
    {
        var file = new Argument<FileInfo>("fichier") { Description = Strings.Get("Cli.Lang.Set.File") };
        var language = new Argument<ScriptLanguage>("langage") { Description = Strings.Format("Cli.Lang.Set.Language", string.Join(", ", Enum.GetValues<ScriptLanguage>().Where(l => l != ScriptLanguage.Unknown))) };
        language.Validators.Add(r =>
        {
            if (r.GetValueOrDefault<ScriptLanguage>() == ScriptLanguage.Unknown)
            {
                r.AddError(Strings.Get("Cli.Lang.Set.NotUnknown"));
            }
        });
        var command = new Command("set", Strings.Get("Cli.Lang.Set.Description")) { file, language };
        command.SetAction(async (parse, ct) =>
        {
            await using var store = await openStore(parse.GetValue(db), ct);
            try
            {
                var c = await LanguageLearning.TeachAsync(store, parse.GetValue(file)!.FullName, parse.GetValue(language), ct: ct);
                Console.WriteLine(Strings.Format("Cli.Lang.Set.Done", ConsoleOutput.Safe(c.Path), Strings.ForEnum(c.Language)));
                var hints = new List<string>();
                if (c.Extension is not null)
                {
                    hints.Add(Strings.Format("Cli.Lang.Set.HintExt", c.Extension));
                }

                if (c.Interpreter is not null)
                {
                    hints.Add(Strings.Format("Cli.Lang.Set.HintShebang", ConsoleOutput.Safe(c.Interpreter)));
                }

                hints.Add(Strings.Get("Cli.Lang.Set.HintSimilar"));
                Console.WriteLine(Strings.Format("Cli.Lang.Set.Hint", string.Join(", ", hints)));
                return CliCommands.ExitOk;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                ConsoleOutput.Error(ConsoleOutput.Safe(ex.Message));
                return CliCommands.ExitError;
            }
        });
        return command;
    }

    private static Command BuildList(Option<FileInfo> db, Func<FileInfo?, CancellationToken, Task<ScanStore>> openStore)
    {
        var command = new Command("list", Strings.Get("Cli.Lang.List.Description"));
        command.SetAction(async (parse, ct) =>
        {
            await using var store = await openStore(parse.GetValue(db), ct);
            var list = await store.ListCorrectionsAsync(ct);
            if (list.Count == 0)
            {
                Console.WriteLine(Strings.Get("Cli.Lang.List.Empty"));
                return CliCommands.ExitOk;
            }

            Console.WriteLine(Strings.Get("Cli.Lang.List.Header"));
            foreach (var c in list)
            {
                var date = c.CreatedAtUtc.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);
                Console.WriteLine($"{c.Id,5}  {Strings.ForEnum(c.Language),-18} {c.Extension ?? "—",-8} {ConsoleOutput.Safe(c.Interpreter ?? "—"),-10} {date,-17} {ConsoleOutput.Safe(c.Path)}");
            }

            return CliCommands.ExitOk;
        });
        return command;
    }

    private static Command BuildRemove(Option<FileInfo> db, Func<FileInfo?, CancellationToken, Task<ScanStore>> openStore)
    {
        var id = new Argument<long>("id") { Description = Strings.Get("Cli.Lang.Remove.Id") };
        var command = new Command("remove", Strings.Get("Cli.Lang.Remove.Description")) { id };
        command.SetAction(async (parse, ct) =>
        {
            await using var store = await openStore(parse.GetValue(db), ct);
            if (!await store.DeleteCorrectionAsync(parse.GetValue(id), ct))
            {
                ConsoleOutput.Error(Strings.Format("Cli.Lang.Remove.NotFound", parse.GetValue(id)));
                return CliCommands.ExitError;
            }

            Console.WriteLine(Strings.Format("Cli.Lang.Remove.Done", parse.GetValue(id)));
            return CliCommands.ExitOk;
        });
        return command;
    }

    private static Command BuildUnknown(Option<FileInfo> db, Func<FileInfo?, CancellationToken, Task<ScanStore>> openStore)
    {
        var scan = new Option<long?>("--scan") { Description = Strings.Get("Cli.Lang.Unknown.Scan"), HelpName = "id" };
        var command = new Command("unknown", Strings.Get("Cli.Lang.Unknown.Description")) { scan };
        command.SetAction(async (parse, ct) =>
        {
            await using var store = await openStore(parse.GetValue(db), ct);
            var id = parse.GetValue(scan) ?? await store.LatestScanIdAsync(ct);
            if (id is null)
            {
                Console.WriteLine(Strings.Get("Cli.History.Empty"));
                return CliCommands.ExitOk;
            }

            var files = await store.GetUnknownFilesAsync(id.Value, ct);
            if (files.Count == 0)
            {
                Console.WriteLine(Strings.Format("Cli.Lang.Unknown.None", id));
                return CliCommands.ExitOk;
            }

            Console.WriteLine(Strings.Format("Cli.Lang.Unknown.Header", id, files.Count));
            foreach (var f in files)
            {
                Console.WriteLine("  " + ConsoleOutput.Safe(f.Path) + (f.Language == ScriptLanguage.Unknown
                    ? string.Empty
                    : "  " + Strings.Format("Cli.Lang.Unknown.AiGuess", Strings.ForEnum(f.Language), f.DetectionConfidence.ToString("0.00", CultureInfo.CurrentCulture))));
            }

            Console.WriteLine(Strings.Get("Cli.Lang.Unknown.Hint"));
            return CliCommands.ExitOk;
        });
        return command;
    }
}
