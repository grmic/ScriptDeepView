using System.Globalization;
using System.Text;
using ScriptDeepView.Cli;
using ScriptDeepView.Core.Localization;

Console.OutputEncoding = Encoding.UTF8;

// La langue doit être fixée avant de construire les commandes (les descriptions sont localisées).
var culture = LanguageSelector.Resolve(args, Environment.GetEnvironmentVariable("SDV_LANG"));
CultureInfo.CurrentUICulture = culture;
CultureInfo.DefaultThreadCurrentUICulture = culture;
Strings.Culture = culture;

var root = CliCommands.Build();
var parsed = root.Parse(args);
var exitCode = await parsed.InvokeAsync();

// Erreur d'utilisation : code 2, pour ne pas la confondre avec « constats trouvés » (1).
return parsed.Errors.Count > 0 ? CliCommands.ExitError : exitCode;
