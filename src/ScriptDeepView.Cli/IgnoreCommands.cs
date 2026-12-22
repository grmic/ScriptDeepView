using System.CommandLine;
using System.Globalization;
using ScriptDeepView.Core.Archives;
using ScriptDeepView.Core.Localization;
using ScriptDeepView.Storage;
using ScriptDeepView.Storage.Entities;

namespace ScriptDeepView.Cli;

/// <summary>Commandes <c>sdv ignore …</c> : ignorer une règle dans un fichier ou un dossier, lister et retirer ces exclusions.</summary>
internal static class IgnoreCommands
{
    public static Command Build(Option<FileInfo> db, CliCommands.RuleOptions rules, Func<FileInfo?, CancellationToken, Task<ScanStore>> openStore)
    {
        var ignore = new Command("ignore", Strings.Get("Cli.Ignore.Description"));
        ignore.Add(BuildAdd(db, rules, openStore));
        ignore.Add(BuildList(db, openStore));
        ignore.Add(BuildRemove(db, openStore));
        return ignore;
    }

    private static Command BuildAdd(Option<FileInfo> db, CliCommands.RuleOptions rules, Func<FileInfo?, CancellationToken, Task<ScanStore>> openStore)
    {
        var rule = new Argument<string>("règle") { Description = Strings.Get("Cli.Ignore.Add.Rule") };
        var path = new Argument<string>("chemin") { Description = Strings.Get("Cli.Ignore.Add.Path") };
        var reason = new Option<string>("--reason", "-m") { Description = Strings.Get("Cli.Ignore.Add.Reason"), Required = true, HelpName = "texte" };
        reason.Validators.Add(r =>
        {
            if (string.IsNullOrWhiteSpace(r.GetValueOrDefault<string>()))
            {
                r.AddError(Strings.Get("Cli.Ignore.Add.NoReason"));
            }
        });
        var command = new Command("add", Strings.Get("Cli.Ignore.Add.Description")) { rule, path, reason };
        command.SetAction(async (parse, ct) =>
        {
            var analyzer = rules.LoadAnalyzer(parse);
            if (analyzer is null)
            {
                return CliCommands.ExitError;
            }

            var known = analyzer.Rules.FirstOrDefault(r => string.Equals(r.Descriptor.Id, parse.GetValue(rule), StringComparison.OrdinalIgnoreCase));
            if (known is null)
            {
                ConsoleOutput.Error(Strings.Format("Cli.Ignore.Add.UnknownRule", ConsoleOutput.Safe(parse.GetValue(rule)!)));
                return CliCommands.ExitError;
            }

            // Une archive vaut dossier : tout son contenu est concerné. Un chemin interne (a.zip!/x.sh) désigne un script.
            var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(parse.GetValue(path)!));
            var cut = full.IndexOf(ArchiveExplorer.Separator, StringComparison.Ordinal);
            var inArchive = cut > 0;
            var physical = inArchive ? full[..cut] : full;
            if (!Directory.Exists(physical) && !File.Exists(physical))
            {
                ConsoleOutput.Error(Strings.Format("Cli.Warning.PathNotFound", ConsoleOutput.Safe(full)));
                return CliCommands.ExitError;
            }

            await using var store = await openStore(parse.GetValue(db), ct);
            var saved = await store.SaveExclusionAsync(
                new RuleExclusionEntity
                {
                    RuleId = known.Descriptor.Id,
                    Path = full,
                    IsFolder = !inArchive && (Directory.Exists(full) || ArchiveOptions.IsArchiveExtension(Path.GetExtension(full))),
                    Reason = parse.GetValue(reason)!,
                },
                ct);
            Console.WriteLine(Strings.Format(saved.IsFolder ? "Cli.Ignore.Add.DoneFolder" : "Cli.Ignore.Add.DoneFile", saved.RuleId, ConsoleOutput.Safe(saved.Path)));
            return CliCommands.ExitOk;
        });
        return command;
    }

    private static Command BuildList(Option<FileInfo> db, Func<FileInfo?, CancellationToken, Task<ScanStore>> openStore)
    {
        var command = new Command("list", Strings.Get("Cli.Ignore.List.Description"));
        command.SetAction(async (parse, ct) =>
        {
            await using var store = await openStore(parse.GetValue(db), ct);
            var list = await store.ListExclusionsAsync(ct);
            if (list.Count == 0)
            {
                Console.WriteLine(Strings.Get("Cli.Ignore.List.Empty"));
            }

            foreach (var e in list)
            {
                var date = e.CreatedAtUtc.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);
                Console.WriteLine($"{e.Id,5}  {ConsoleOutput.Safe(e.RuleId),-14} {date,-17} {ConsoleOutput.Safe(e.Path)}{(e.IsFolder ? "/*" : string.Empty)}");
                Console.WriteLine("       " + ConsoleOutput.Safe(e.Reason.Replace('\n', ' ')));
            }

            return CliCommands.ExitOk;
        });
        return command;
    }

    private static Command BuildRemove(Option<FileInfo> db, Func<FileInfo?, CancellationToken, Task<ScanStore>> openStore)
    {
        var id = new Argument<long>("id") { Description = Strings.Get("Cli.Ignore.Remove.Id") };
        var command = new Command("remove", Strings.Get("Cli.Ignore.Remove.Description")) { id };
        command.SetAction(async (parse, ct) =>
        {
            await using var store = await openStore(parse.GetValue(db), ct);
            if (!await store.DeleteExclusionAsync(parse.GetValue(id), ct))
            {
                ConsoleOutput.Error(Strings.Format("Cli.Ignore.Remove.NotFound", parse.GetValue(id)));
                return CliCommands.ExitError;
            }

            Console.WriteLine(Strings.Format("Cli.Ignore.Remove.Done", parse.GetValue(id)));
            return CliCommands.ExitOk;
        });
        return command;
    }
}
