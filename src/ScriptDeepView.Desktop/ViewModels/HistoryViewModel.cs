using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ScriptDeepView.Application.Reporting;
using ScriptDeepView.Core.Localization;
using ScriptDeepView.Core.Model;
using ScriptDeepView.Desktop.Localization;
using ScriptDeepView.Desktop.Services;
using ScriptDeepView.Storage.Entities;

namespace ScriptDeepView.Desktop.ViewModels;

/// <summary>Ligne de l'historique.</summary>
public sealed record ScanRow(long Id, DateTime StartedAtUtc, ScanStatus Status, string Roots, int Files, int Findings, string? Ai)
{
    public string Date => StartedAtUtc.ToLocalTime().ToString("g", Strings.EffectiveCulture);

    public string StatusLabel => Strings.ForEnum(Status);

    public string Label => Loc.Format("History.ScanLabel", Id, Date, Findings);

    public override string ToString() => Label;
}

/// <summary>Scan effacé ; <c>null</c> = tous.</summary>
public sealed record DeletedScan(long? Id);

/// <summary>Ligne d'une comparaison : constat nouveau ou corrigé.</summary>
public sealed record DiffRow(bool IsNew, Severity Severity, string Path, int Line, string RuleId, string Title)
{
    public string Change => IsNew ? Loc.Get("History.New") : Loc.Get("History.Fixed");

    public string SeverityLabel => Strings.ForEnum(Severity);

    public string SeverityClass => Severity.ToString();
}

/// <summary>Écran « Historique » : scans enregistrés, ouverture, suppression et comparaison de deux scans.</summary>
public sealed partial class HistoryViewModel : ViewModelBase
{
    private readonly AppEnvironment _env;
    private readonly IDialogService _dialogs;

    public HistoryViewModel(AppEnvironment env, IDialogService dialogs)
    {
        _env = env;
        _dialogs = dialogs;
    }

    /// <summary>Demande d'affichage d'un scan dans l'écran « Résultats ».</summary>
    public event EventHandler<long>? OpenRequested;

    /// <summary>Un scan a été effacé (<c>null</c> = tous).</summary>
    public event EventHandler<DeletedScan>? ScanDeleted;

    /// <summary>Indique si un scan est en cours : rien n'est alors effacé.</summary>
    public Func<bool> IsScanRunning { get; set; } = () => false;

    public ObservableCollection<ScanRow> Scans { get; } = [];

    public ObservableCollection<DiffRow> DiffRows { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenCommand))]
    [NotifyCanExecuteChangedFor(nameof(DeleteCommand))]
    public partial ScanRow? Selected { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CompareCommand))]
    public partial ScanRow? Baseline { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CompareCommand))]
    public partial ScanRow? Current { get; set; }

    [ObservableProperty]
    public partial string? DiffSummary { get; set; }

    [ObservableProperty]
    public partial ScanDiff? Diff { get; set; }

    [RelayCommand]
    public async Task RefreshAsync()
    {
        IsBusy = true;
        try
        {
            var scans = await Task.Run(async () =>
            {
                await using var store = await _env.OpenStoreAsync().ConfigureAwait(false);
                return await store.ListScansAsync(500).ConfigureAwait(false);
            });
            var selected = Selected?.Id;
            Scans.Clear();
            foreach (var s in scans)
            {
                Scans.Add(new ScanRow(
                    s.Id,
                    s.StartedAtUtc,
                    s.Status,
                    string.Join(" · ", s.Roots.Split('\n', StringSplitOptions.RemoveEmptyEntries)),
                    s.FileCount,
                    s.FindingCount,
                    s.AiProvider is null ? null : $"{s.AiProvider} ({s.AiModel})"));
            }

            Selected = Scans.FirstOrDefault(s => s.Id == selected);
            var (current, baseline) = (Current?.Id, Baseline?.Id);
            Current = Scans.FirstOrDefault(s => s.Id == current) ?? Scans.FirstOrDefault();
            Baseline = Scans.FirstOrDefault(s => s.Id == baseline) ?? Scans.Skip(1).FirstOrDefault();
            SetStatus(Scans.Count == 0 ? Loc.Get("History.Empty") : null);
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

    private bool HasSelected() => Selected is not null;

    [RelayCommand(CanExecute = nameof(HasSelected))]
    private void Open()
    {
        if (Selected is { } s)
        {
            OpenRequested?.Invoke(this, s.Id);
        }
    }

    [RelayCommand(CanExecute = nameof(HasSelected))]
    private async Task DeleteAsync()
    {
        if (IsScanRunning())
        {
            SetStatus(Loc.Get("Results.ScanRunning"), error: true);
            return;
        }

        if (Selected is not { } s || !await _dialogs.ConfirmAsync(Loc.Get("History.DeleteTitle"), Loc.Format("History.DeleteConfirm", s.Id)))
        {
            return;
        }

        await using (var store = await _env.OpenStoreAsync())
        {
            await store.DeleteScanAsync(s.Id);
        }

        if (Baseline?.Id == s.Id)
        {
            Baseline = null;
        }

        if (Current?.Id == s.Id)
        {
            Current = null;
        }

        await RefreshAsync();
        ScanDeleted?.Invoke(this, new DeletedScan(s.Id));
        SetStatus(Loc.Format("History.Deleted", s.Id));
    }

    [RelayCommand]
    private async Task DeleteAllAsync()
    {
        if (IsScanRunning())
        {
            SetStatus(Loc.Get("Results.ScanRunning"), error: true);
            return;
        }

        if (!await _dialogs.ConfirmAsync(Loc.Get("Results.DeleteTitle"), Loc.Get("History.DeleteAllConfirm")))
        {
            return;
        }

        try
        {
            await Task.Run(async () =>
            {
                await using var store = await _env.OpenStoreAsync().ConfigureAwait(false);
                await store.DeleteAllScansAsync().ConfigureAwait(false);
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or Microsoft.Data.Sqlite.SqliteException)
        {
            SetStatus(Loc.Format("Common.Error", ex.Message), error: true);
            return;
        }

        Diff = null;
        DiffRows.Clear();
        DiffSummary = null;
        await RefreshAsync();
        ScanDeleted?.Invoke(this, new DeletedScan(null));
        SetStatus(Loc.Get("History.DeletedAll"));
    }

    private bool CanCompare() => Baseline is not null && Current is not null && Baseline.Id != Current.Id;

    [RelayCommand(CanExecute = nameof(CanCompare))]
    private async Task CompareAsync()
    {
        if (Baseline is not { } a || Current is not { } b)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var analyzer = _env.CreateAnalyzer(out _);
            var diff = await Task.Run(async () =>
            {
                await using var store = await _env.OpenStoreAsync().ConfigureAwait(false);
                var before = await ScanReportBuilder.BuildAsync(store, a.Id, analyzer.Describe).ConfigureAwait(false);
                var after = await ScanReportBuilder.BuildAsync(store, b.Id, analyzer.Describe).ConfigureAwait(false);
                return before is null || after is null ? null : ScanComparison.Compare(ReportFilter.Apply(before), ReportFilter.Apply(after));
            });
            Diff = diff;
            DiffRows.Clear();
            if (diff is null)
            {
                DiffSummary = null;
                SetStatus(Loc.Get("History.CompareFailed"), error: true);
                return;
            }

            foreach (var f in diff.NewFindings)
            {
                DiffRows.Add(ToRow(true, f));
            }

            foreach (var f in diff.FixedFindings)
            {
                DiffRows.Add(ToRow(false, f));
            }

            DiffSummary = Loc.Format(
                "History.DiffSummary",
                diff.Baseline,
                diff.Current,
                diff.NewFindings.Count,
                diff.FixedFindings.Count,
                diff.Persisting,
                diff.AddedFiles.Count,
                diff.RemovedFiles.Count,
                diff.ChangedFiles.Count);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private static DiffRow ToRow(bool isNew, LocatedFinding f) =>
        new(isNew, Enum.TryParse<Severity>(f.Finding.Severity, out var s) ? s : Severity.Info, f.Path, f.Finding.Line, f.Finding.RuleId, f.Finding.Title);
}
