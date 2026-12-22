using System.CommandLine;
using System.Globalization;
using System.Text;
using ScriptDeepView.Cli;
using ScriptDeepView.Core.Localization;
using ScriptDeepView.Storage;

Console.OutputEncoding = Encoding.UTF8;

// La langue doit être fixée avant de construire les commandes (les descriptions sont localisées).
var culture = LanguageSelector.Resolve(args, Environment.GetEnvironmentVariable("SDV_LANG"));
CultureInfo.CurrentUICulture = culture;
CultureInfo.DefaultThreadCurrentUICulture = culture;
Strings.Culture = culture;

var root = CliCommands.Build();
var parsed = root.Parse(args);
int exitCode;
try
{
    exitCode = await parsed.InvokeAsync(new InvocationConfiguration { EnableDefaultExceptionHandler = false });
}
catch (OperationCanceledException)
{
    return CliCommands.ExitCancelled;
}
catch (DatabaseException ex)
{
    ConsoleOutput.Error(ConsoleOutput.Safe(ex.Message));
    return CliCommands.ExitError;
}
catch (Exception ex)
{
    // Erreur imprévue : code 2, pour ne pas la confondre avec « constats trouvés » (1).
    ConsoleOutput.Error(ConsoleOutput.Safe(ex.ToString()));
    return CliCommands.ExitError;
}

// Erreur d'utilisation : code 2, pour ne pas la confondre avec « constats trouvés » (1).
return parsed.Errors.Count > 0 ? CliCommands.ExitError : exitCode;
