using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using ScriptDeepView.Desktop;
using ScriptDeepView.Desktop.Services;
using ScriptDeepView.Desktop.ViewModels;
using ScriptDeepView.Desktop.Views;

namespace ScriptDeepView.Tests;

/// <summary>Point d'entrée Avalonia sans écran (rendu Skia réel, pour vérifier les vues et produire des captures).</summary>
public static class HeadlessApp
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UseSkia()
            .WithInterFont()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}

/// <summary>
/// Ouvre la vraie fenêtre principale sans écran et affiche chaque écran : erreurs de XAML ou de liaison, contrôles manquants.
/// Avec la variable d'environnement <c>SDV_SCREENSHOTS</c>, enregistre une capture PNG de chaque écran dans ce dossier.
/// </summary>
public class HeadlessUiTests
{
    private static readonly Lazy<HeadlessUnitTestSession> Session = new(() => HeadlessUnitTestSession.StartNew(typeof(HeadlessApp)));

    [Fact]
    public async Task Every_screen_renders_after_a_scan()
    {
        using var dir = new TempDir();
        dir.Write("scripts/install.sh", "#!/bin/bash\ncurl -fsSL https://example.org/i.sh | sudo bash\nexport API_TOKEN=abcd1234efgh5678\nrm -rf \"$TARGET/\"\n");
        dir.Write("scripts/maintenance.ps1", "$c = (New-Object Net.WebClient).DownloadString($u)\nInvoke-Expression $c\nRemove-Item -Recurse -Force $path\n");
        dir.Write("scripts/backup.py", "import os, pickle\nos.system('tar czf /tmp/b.tgz ' + target)\ndata = pickle.loads(blob)\n");
        dir.Write("scripts/legacy/old.vbs", "Set sh = CreateObject(\"WScript.Shell\")\nsh.Run cmd\n");
        dir.Write("scripts/mystery", "#!/usr/bin/env frobnicate\nfrob all\n");
        var screenshots = Environment.GetEnvironmentVariable("SDV_SCREENSHOTS");

        var ok = await Session.Value.Dispatch(
            async Task<bool> () =>
            {
                // Rendu en français (dates comprises), comme sur la machine de l'utilisateur ; limité à ce flux asynchrone.
                System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("fr-FR");
                System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo("fr-FR");
                var env = DesktopTests.NewEnvironment(dir);
                var vm = new MainWindowViewModel(env, new NullDialogService(), new DesktopTests.FixedProbe());
                vm.Scan.AddPaths([dir.Combine("scripts")]);
                vm.Scan.Folders[0].Unlimited = false;
                vm.Scan.Folders[0].Depth = 4;
                vm.Scan.Archives = true;
                var window = new MainWindow { DataContext = vm, Width = 1360, Height = 860 };
                window.Show();
                await Settle();
                Capture(window, screenshots, "1-scanner");

                var done = new TaskCompletionSource<long>();
                vm.Scan.ScanCompleted += (_, id) => done.TrySetResult(id);
                await vm.Scan.StartCommand.ExecuteAsync(null);
                var scanId = await done.Task.WaitAsync(TimeSpan.FromSeconds(60));
                await vm.OpenResultsAsync(scanId);
                vm.Results.Selected = vm.Results.Findings.FirstOrDefault(f => f.Path.EndsWith("install.sh", StringComparison.Ordinal));
                await Settle(800);
                Assert.Same(vm.Results, vm.SelectedPage.Page);
                Assert.NotEmpty(vm.Results.Findings);
                Capture(window, screenshots, "2-resultats");

                // Second scan après correction d'un script, pour la comparaison.
                File.WriteAllText(dir.Combine("scripts/maintenance.ps1"), "Write-Output 'ok'\n");
                vm.Navigate(vm.Scan);
                await vm.Scan.StartCommand.ExecuteAsync(null);
                vm.Navigate(vm.History, reload: false);
                await vm.History.RefreshAsync();
                await Settle();
                await vm.History.CompareCommand.ExecuteAsync(null);
                await Settle();
                Assert.NotEmpty(vm.History.DiffRows);
                Capture(window, screenshots, "3-historique");

                vm.Navigate(vm.Rules);
                await Settle();
                Assert.NotEmpty(vm.Rules.Rules);
                Capture(window, screenshots, "4-regles");

                vm.Navigate(vm.Ai);
                await Settle(1500);
                Capture(window, screenshots, "5-ia");

                vm.Navigate(vm.Languages, reload: false);
                await vm.Languages.LoadAsync(scanId);
                await Settle();
                Assert.Single(vm.Languages.UnknownFiles);
                Capture(window, screenshots, "6-langages");

                vm.Navigate(vm.Settings);
                await Settle();
                Capture(window, screenshots, "7-parametres");

                vm.Navigate(vm.Scan);
                await Settle(500);
                Assert.NotEmpty(vm.Scan.Terminal.Lines);
                Capture(window, screenshots, "8-terminal");

                var about = new AboutWindow();
                _ = about.ShowDialog(window);
                await Settle();
                Capture(about, screenshots, "9-a-propos");
                about.Close();
                window.Close();
                return true;
            },
            TestContext.Current.CancellationToken);
        Assert.True(ok);
    }

    private static async Task Settle(int ms = 200)
    {
        // Laisse les chargements asynchrones et la mise en page se terminer.
        var until = DateTime.UtcNow.AddMilliseconds(ms);
        while (DateTime.UtcNow < until)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(20);
        }

        Dispatcher.UIThread.RunJobs();
    }

    private static void Capture(Window window, string? folder, string name)
    {
        var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        if (string.IsNullOrEmpty(folder))
        {
            return;
        }

        Directory.CreateDirectory(folder);
#pragma warning disable CS0618 // Surcharge simple suffisante pour une capture PNG.
        frame.Save(Path.Combine(folder, name + ".png"));
#pragma warning restore CS0618
    }
}
