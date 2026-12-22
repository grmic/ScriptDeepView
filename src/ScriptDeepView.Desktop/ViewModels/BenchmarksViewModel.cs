using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ScriptDeepView.Core.Localization;
using ScriptDeepView.Desktop.Localization;
using ScriptDeepView.Desktop.Services;
using ScriptDeepView.Storage.Entities;

namespace ScriptDeepView.Desktop.ViewModels;

/// <summary>Une mesure de vitesse de l'IA.</summary>
public sealed record BenchmarkRow(AiBenchmarkEntity Entity)
{
    public DateTime CreatedAtUtc => Entity.CreatedAtUtc;

    public string Date => Entity.CreatedAtUtc.ToLocalTime().ToString("g", Strings.EffectiveCulture);

    public string Model => Entity.Model;

    public string Engine => BenchmarksViewModel.EngineLabel(Entity.Provider, Entity.Device);

    public int Scripts => Entity.Scripts;

    public long Tokens => Entity.CompletionTokens;

    public double TokensPerSecond => Entity.TokensPerSecond;

    public string Speed => BenchmarksViewModel.Format(Entity.TokensPerSecond);

    public string Version => Entity.ToolVersion;
}

/// <summary>Bilan des mesures d'un même modèle sur un même matériel.</summary>
public sealed record BenchmarkSummary(string Model, string Engine, int Runs, int Scripts, double Average, double Best)
{
    public string AverageText => BenchmarksViewModel.Format(Average);

    public string BestText => BenchmarksViewModel.Format(Best);
}

/// <summary>Écran « Performances » : vitesse de l'IA par modèle et par matériel.</summary>
public sealed partial class BenchmarksViewModel(AppEnvironment env) : ViewModelBase
{
    public ObservableCollection<BenchmarkSummary> Summaries { get; } = [];

    public ObservableCollection<BenchmarkRow> Rows { get; } = [];

    [ObservableProperty]
    public partial bool IsEmpty { get; set; }

    [RelayCommand]
    public async Task RefreshAsync()
    {
        IsBusy = true;
        try
        {
            var all = await Task.Run(async () =>
            {
                await using var store = await env.OpenStoreAsync().ConfigureAwait(false);
                return await store.ListBenchmarksAsync().ConfigureAwait(false);
            });
            Rows.Clear();
            foreach (var b in all)
            {
                Rows.Add(new BenchmarkRow(b));
            }

            // Moyenne pondérée : total des jetons sur total du temps, pour qu'un script très court ne la fausse pas.
            Summaries.Clear();
            foreach (var s in all
                .GroupBy(b => (b.Model, b.Provider, b.Device))
                .Select(g => new BenchmarkSummary(
                    g.Key.Model,
                    EngineLabel(g.Key.Provider, g.Key.Device),
                    g.Count(),
                    g.Sum(b => b.Scripts),
                    g.Sum(b => b.CompletionTokens) / Math.Max(0.001, g.Sum(b => b.CompletionTokens / b.TokensPerSecond)),
                    g.Max(b => b.TokensPerSecond)))
                .OrderByDescending(s => s.Average))
            {
                Summaries.Add(s);
            }

            IsEmpty = all.Count == 0;
            SetStatus(null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or Microsoft.Data.Sqlite.SqliteException)
        {
            SetStatus(Loc.Format("Common.Error", ex.Message), error: true);
        }
        finally
        {
            IsBusy = false;
        }
    }

    internal static string Format(double tokensPerSecond) => tokensPerSecond.ToString("0.0", Strings.EffectiveCulture);

    internal static string EngineLabel(string provider, string? device)
    {
        var name = provider switch
        {
            "embedded" => Strings.Get("Ai.Provider.Embedded"),
            "ollama" => "Ollama",
            "lmstudio" => "LM Studio",
            _ => provider,
        };
        return device is null ? name : $"{name}, {device}";
    }
}
