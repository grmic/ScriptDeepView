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

    /// <summary>Menu de l'application sur Mac : rien d'Avalonia, « À propos » et « Quitter » fonctionnent.</summary>
    [Fact]
    public async Task Mac_application_menu_is_ours()
    {
        using var dir = new TempDir();
        await Session.Value.Dispatch(
            async Task<bool> () =>
            {
                var dialogs = new NullDialogService();
                var window = new MainWindow { DataContext = new MainWindowViewModel(DesktopTests.NewEnvironment(dir), dialogs, new DesktopTests.FixedProbe()) };
                using var desktop = new Avalonia.Controls.ApplicationLifetimes.ClassicDesktopStyleApplicationLifetime { MainWindow = window };
                var menu = MacApplicationMenu.Create(desktop);
                var items = menu.Items.OfType<NativeMenuItem>().Where(i => i is not NativeMenuItemSeparator).ToList();
                Assert.Equal("ScriptDeepView", Avalonia.Application.Current!.Name);
                Assert.Equal(3, items.Count);
                Assert.All(items, i => Assert.Contains("ScriptDeepView", i.Header, StringComparison.Ordinal));
                Assert.Equal(new Avalonia.Input.KeyGesture(Avalonia.Input.Key.Q, Avalonia.Input.KeyModifiers.Meta), items[2].Gesture);
                ((Avalonia.Controls.INativeMenuItemExporterEventsImplBridge)items[0]).RaiseClicked();
                await Settle();
                Assert.Equal(1, dialogs.AboutShown);

                // Un seul « À propos » : retiré du menu Aide sur Mac, gardé ailleurs. « Quitter » y est sur tous les systèmes.
                var help = NativeMenu.GetMenu(window)!.Items.OfType<NativeMenuItem>().Single().Menu!;
                Assert.Equal(OperatingSystem.IsMacOS() ? 2 : 3, help.Items.OfType<NativeMenuItem>().Count(i => i is not NativeMenuItemSeparator));
                if (!OperatingSystem.IsMacOS())
                {
                    window.RemoveAboutFromHelp();
                }

                var left = help.Items.OfType<NativeMenuItem>().Where(i => i is not NativeMenuItemSeparator).ToList();
                Assert.Equal(2, left.Count);
                Assert.All(left, i => Assert.DoesNotContain("propos", i.Header, StringComparison.Ordinal));

                var closed = false;
                window.Closed += (_, _) => closed = true;
                window.Show();
                ((Avalonia.Controls.INativeMenuItemExporterEventsImplBridge)left[^1]).RaiseClicked();
                await Settle();
                Assert.True(closed);
                return true;
            },
            TestContext.Current.CancellationToken);
    }

    /// <summary>Élargir une colonne à la souris ne doit ni masquer ni rétrécir les autres : le tableau défile.</summary>
    [Fact]
    public async Task Resizing_a_column_keeps_the_others_in_every_table()
    {
        var checkedColumns = await Session.Value.Dispatch(
            async Task<int> () =>
            {
                var count = 0;
                foreach (var create in new Func<Control>[] { () => new ResultsView(), () => new HistoryView(), () => new BenchmarksView(), () => new LanguagesView(), () => new RulesView() })
                {
                    var tabCount = 1;
                    for (var tab = 0; tab < tabCount; tab++)
                    {
                        // Vue neuve à chaque onglet : largeurs d'origine.
                        var view = create();
                        var window = new Window { Content = view, Width = 1200, Height = 900 };
                        window.Show();
                        await Settle();
                        if (Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(view).OfType<TabControl>().FirstOrDefault() is { } tabs)
                        {
                            tabCount = tabs.ItemCount;
                            tabs.SelectedIndex = tab;
                            await Settle();
                        }

                        foreach (var grid in Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(view).OfType<DataGrid>().Where(g => g.IsEffectivelyVisible).ToList())
                        {
                            foreach (var header in Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(grid).OfType<DataGridColumnHeader>().ToList())
                            {
                                var column = grid.Columns.FirstOrDefault(c => Equals(c.Header, header.Content) && c.Header is not null);
                                var edge = header.TranslatePoint(new Point(header.Bounds.Width - 2, header.Bounds.Height / 2), window);
                                if (column is null || edge is not { } from || from.X >= grid.TranslatePoint(new Point(grid.Bounds.Width, 0), window)!.Value.X)
                                {
                                    continue;
                                }

                                var before = grid.Columns.ToDictionary(c => c, c => c.ActualWidth);
                                window.MouseMove(from);
                                window.MouseDown(from, Avalonia.Input.MouseButton.Left);
                                window.MouseMove(from + new Point(40, 0));
                                window.MouseMove(from + new Point(150, 0));
                                window.MouseUp(from + new Point(150, 0), Avalonia.Input.MouseButton.Left);
                                await Settle();
                                var where = $"{view.GetType().Name}, onglet {tab}, {column.Header}";
                                Assert.True(Math.Abs(column.ActualWidth - before[column] - 150) < 2, $"{where} : {before[column]} -> {column.ActualWidth}");
                                Assert.All(grid.Columns.Where(c => c != column), c => Assert.True(Math.Abs(c.ActualWidth - before[c]) < 1, $"{where} change {c.Header} : {before[c]} -> {c.ActualWidth}"));
                                count++;
                            }
                        }

                        window.Close();
                    }
                }

                return count;
            },
            TestContext.Current.CancellationToken);
        Assert.True(checkedColumns >= 20, $"{checkedColumns} colonnes contrôlées");
    }

    [Fact]
    public async Task Every_screen_renders_after_a_scan()
    {
        using var dir = new TempDir();
        dir.Write("scripts/install.sh", "#!/bin/bash\ncurl -fsSL https://example.org/i.sh | sudo bash\nexport API_TOKEN=abcd1234efgh5678\nrm -rf \"$TARGET/\"\n");
        dir.Write("scripts/maintenance.ps1", "$c = (New-Object Net.WebClient).DownloadString($u)\nInvoke-Expression $c\nRemove-Item -Recurse -Force $path\n");
        dir.Write("scripts/backup.py", "import os, pickle\nos.system('tar czf /tmp/b.tgz ' + target)\ndata = pickle.loads(blob)\n");
        dir.Write("scripts/legacy/old.vbs", "Set sh = CreateObject(\"WScript.Shell\")\nsh.Run cmd\n");
        SignatureTests.WriteAltered(dir.Combine("scripts/deploiement.ps1"));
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
                // La fenêtre charge elle-même les résultats : un second chargement ici effacerait la sélection s'il finissait en premier.
                for (var i = 0; i < 500 && (vm.Results.IsBusy || vm.Results.Report?.ScanId != scanId); i++)
                {
                    await Settle(20);
                }

                Assert.Equal(scanId, vm.Results.Report?.ScanId);
                vm.Results.Selected = vm.Results.Findings.FirstOrDefault(f => f.Path.EndsWith("install.sh", StringComparison.Ordinal));
                await Settle(800);
                Assert.Same(vm.Results, vm.SelectedPage.Page);
                Assert.NotEmpty(vm.Results.Findings);
                vm.Results.Selected!.Annotation.Status = Storage.Entities.FindingStatus.Positive;
                vm.Results.Selected.Annotation.Comment = "Vu avec l'équipe : à remplacer par le paquet officiel.";
                vm.Results.Selected.Check!.IsChecked = true;
                var grid = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(window).OfType<DataGrid>().First();
                Assert.Single(grid.SelectedItems);
                await Settle();
                Capture(window, screenshots, "2-resultats");
                var selected = vm.Results.Selected;
                vm.Results.MinSeverity = vm.Results.SeverityChoices[^1];
                vm.Results.Category = vm.Results.CategoryChoices[^1];
                await Settle();
                Assert.NotNull(vm.Results.EmptyText);
                Capture(window, screenshots, "2c-aucun-constat");
                vm.Results.MinSeverity = vm.Results.SeverityChoices[0];
                vm.Results.Category = vm.Results.CategoryChoices[0];
                vm.Results.Selected = selected;
                await Settle();

                var tabs = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(window).OfType<TabControl>().Single();
                tabs.SelectedIndex = 1;
                await Settle();
                Capture(window, screenshots, "2b-scripts");
                tabs.SelectedIndex = 0;

                var target = vm.Results.Selected;
                var fixLlm = new FakeLlmProvider("```bash\n#!/bin/bash\n# Télécharger, vérifier, puis exécuter\ncurl -fsSLo /tmp/i.sh https://example.org/i.sh\necho \"$SHA256_ATTENDU  /tmp/i.sh\" | sha256sum -c - || exit 1\nsudo bash /tmp/i.sh\nexport API_TOKEN=abcd****\nrm -rf \"$TARGET/\"\n```\nLe script est enregistré, puis exécuté seulement si son empreinte est correcte. Renseignez SHA256_ATTENDU avec l'empreinte publiée par l'éditeur.");
                using (var fix = new FixViewModel(env, new NullDialogService(), ChatTests.Engine(fixLlm), new FixRequest(target.File, target.RuleId, target.Title, target.Line, target.Fix)))
                {
                    var fixWindow = new FixWindow { DataContext = fix };
                    fixWindow.Show();
                    await fix.ProposeAsync();
                    await Settle();
                    Assert.True(fix.HasProposal);
                    Capture(fixWindow, screenshots, "14-correction");
                    fixWindow.Close();
                }

                var ignore = new IgnoreRuleViewModel(target.RuleId, target.Title, target.Path, vm.Results.Report!.Roots) { Reason = "Dossier de démonstration, jamais exécuté" };
                ignore.Target = ignore.Targets[1];
                var ignoreWindow = new IgnoreRuleWindow { DataContext = ignore };
                ignoreWindow.Show();
                await Settle();
                Capture(ignoreWindow, screenshots, "15-ignorer-regle");
                ignoreWindow.Close();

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
                await using (var store = await env.OpenStoreAsync())
                {
                    await store.SaveExclusionAsync(ignore.ToEntity());
                }

                await vm.Rules.LoadExclusionsAsync();
                var ruleTabs = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(window).OfType<TabControl>().Single();
                ruleTabs.SelectedIndex = 1;
                await Settle();
                Assert.Single(vm.Rules.Exclusions);
                Capture(window, screenshots, "4b-regles-ignorees");

                vm.Navigate(vm.Ai);
                await Settle(1500);
                Capture(window, screenshots, "5-ia");

                await using (var store = await env.OpenStoreAsync())
                {
                    await store.AddBenchmarkAsync(Benchmark("qwen3.5-9b", "NVIDIA GeForce RTX 3060 Laptop GPU (Vulkan)", 38.4));
                    await store.AddBenchmarkAsync(Benchmark("qwen3.5-9b", "processeur", 6.2));
                }

                vm.Navigate(vm.Benchmarks);
                // Chargement lancé par la navigation : attendre son résultat, pas une durée (machine lente).
                for (var i = 0; i < 500 && vm.Benchmarks.Summaries.Count < 2; i++)
                {
                    await Settle(20);
                }

                await Settle();
                Assert.True(vm.Benchmarks.Summaries.Count == 2, $"{vm.Benchmarks.Summaries.Count} : {vm.Benchmarks.StatusMessage}");
                Capture(window, screenshots, "10-performances");

                vm.Navigate(vm.Languages, reload: false);
                await vm.Languages.LoadAsync(scanId);
                await Settle();
                Assert.Single(vm.Languages.UnknownFiles);
                Capture(window, screenshots, "6-langages");

                vm.Navigate(vm.Settings);
                await Settle();
                Capture(window, screenshots, "7-parametres");

                vm.Navigate(vm.File);
                vm.File.Encrypt = true;
                await Settle();
                Assert.Null(vm.File.StatusMessage);
                Capture(window, screenshots, "12-fichier");

                using (var update = new UpdateViewModel(new NullDialogService(), UpdateTests.Service("9.9.9")))
                {
                    await update.CheckAsync();
                    var updateWindow = new UpdateWindow { DataContext = update };
                    updateWindow.Show();
                    await Settle();
                    Assert.True(update.CanDownload);
                    Capture(updateWindow, screenshots, "13-mise-a-jour");
                    updateWindow.Close();
                }

                vm.Navigate(vm.Scan);
                await Settle(500);
                Assert.NotEmpty(vm.Scan.Terminal.Lines);
                Capture(window, screenshots, "8-terminal");

                var chatRow = vm.Results.Findings.First(f => f.Path.EndsWith("install.sh", StringComparison.Ordinal));
                var llm = new FakeLlmProvider(
                    "La ligne 2 télécharge un script et l'exécute aussitôt avec les droits administrateur. Si le serveur ou la connexion est compromis, un attaquant contrôle la machine.\n\nTéléchargez le fichier, vérifiez son empreinte, puis lancez-le :\n```bash\ncurl -fsSLo i.sh https://example.org/i.sh\nsha256sum -c i.sh.sha256\nsudo bash i.sh\n```",
                    "HORS_SUJET");
                var chat = new ChatViewModel(env, new NullDialogService(), ChatTests.Engine(llm), new ChatRequest(chatRow.File, [], new AI.Analysis.ChatFinding(chatRow.RuleId, chatRow.Title, chatRow.Severity, chatRow.Line)));
                await chat.LoadAsync();
                var chatWindow = new ChatWindow { DataContext = chat };
                chatWindow.Show();
                await Settle();
                chatWindow.KeyPressQwerty(Avalonia.Input.PhysicalKey.Enter, Avalonia.Input.RawInputModifiers.None);
                await Settle(500);
                Assert.Equal(2, chat.Messages.Count);
                chat.KeepChats = true;
                chat.Input = "Quelle est la meilleure recette de tarte ?";
                await chat.SendCommand.ExecuteAsync(null);
                await Settle();
                Capture(chatWindow, screenshots, "11-discussion");
                chatWindow.Close();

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

    private static Storage.Entities.AiBenchmarkEntity Benchmark(string model, string device, double speed) => new()
    {
        CreatedAtUtc = DateTime.UtcNow,
        Provider = "embedded",
        Model = model,
        Device = device,
        ToolVersion = "0.5.0",
        Scripts = 4,
        CompletionTokens = 1600,
        GenerationMs = (long)(1600 / speed * 1000),
        TokensPerSecond = speed,
    };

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
