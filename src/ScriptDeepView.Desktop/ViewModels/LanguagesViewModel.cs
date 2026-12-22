using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ScriptDeepView.Application;
using ScriptDeepView.Core.Localization;
using ScriptDeepView.Core.Model;
using ScriptDeepView.Desktop.Localization;
using ScriptDeepView.Desktop.Services;
using ScriptDeepView.Storage.Entities;

namespace ScriptDeepView.Desktop.ViewModels;

/// <summary>Fichier dont le langage n'a pas été reconnu, ou deviné par l'IA (à confirmer).</summary>
public sealed partial class UnknownFileViewModel : ObservableObject
{
    public UnknownFileViewModel(string path, ScriptLanguage detected, DetectionMethod method, Choice<ScriptLanguage>? initial)
    {
        Path = path;
        Detected = method == DetectionMethod.Ai
            ? Loc.Format("Languages.AiGuess", Strings.ForEnum(detected))
            : Strings.ForEnum(detected);
        Language = initial;
    }

    public string Path { get; }

    public string Detected { get; }

    public bool InArchive => Path.Contains("!/", StringComparison.Ordinal);

    [ObservableProperty]
    public partial Choice<ScriptLanguage>? Language { get; set; }
}

/// <summary>Langage indiqué par l'utilisateur.</summary>
public sealed record CorrectionRow(long Id, string Path, ScriptLanguage Language, DateTime CreatedAtUtc)
{
    public string LanguageLabel => Strings.ForEnum(Language);

    public string Date => CreatedAtUtc.ToLocalTime().ToString("g", Strings.EffectiveCulture);
}

/// <summary>
/// Écran « Langages » : scripts non reconnus du dernier scan (ou suppositions de l'IA) et langages appris.
/// Seul l'utilisateur enseigne : les suppositions de l'IA ne sont jamais enregistrées comme exemples.
/// </summary>
public sealed partial class LanguagesViewModel : ViewModelBase
{
    private readonly AppEnvironment _env;
    private readonly IDialogService _dialogs;

    public LanguagesViewModel(AppEnvironment env, IDialogService dialogs)
    {
        _env = env;
        _dialogs = dialogs;
        LanguageChoices = [.. Enum.GetValues<ScriptLanguage>()
            .Where(l => l != ScriptLanguage.Unknown)
            .Select(l => new Choice<ScriptLanguage>(l, Strings.ForEnum(l)))
            .OrderBy(c => c.Label, StringComparer.CurrentCulture)];
    }

    public IReadOnlyList<Choice<ScriptLanguage>> LanguageChoices { get; }

    public ObservableCollection<UnknownFileViewModel> UnknownFiles { get; } = [];

    public ObservableCollection<CorrectionRow> Corrections { get; } = [];

    [ObservableProperty]
    public partial string? ScanText { get; set; }

    [ObservableProperty]
    public partial UnknownFileViewModel? SelectedFile { get; set; }

    [ObservableProperty]
    public partial CorrectionRow? SelectedCorrection { get; set; }

    /// <summary>Recharge les fichiers non reconnus du scan donné (le plus récent par défaut) et les corrections.</summary>
    public async Task LoadAsync(long? scanId = null)
    {
        IsBusy = true;
        try
        {
            await using var store = await _env.OpenStoreAsync();
            var id = scanId ?? await store.LatestScanIdAsync();
            UnknownFiles.Clear();
            if (id is { } sid)
            {
                var unknown = await store.GetUnknownFilesAsync(sid);
                var guessed = (await store.GetFilesAsync(sid)).Where(f => f.DetectionMethod == DetectionMethod.Ai);
                foreach (var f in unknown.Concat(guessed).DistinctBy(f => f.Path).OrderBy(f => f.Path, StringComparer.Ordinal))
                {
                    UnknownFiles.Add(new UnknownFileViewModel(f.Path, f.Language, f.DetectionMethod, LanguageChoices.FirstOrDefault(c => c.Value == f.Language)));
                }

                ScanText = Loc.Format("Languages.ScanText", sid, UnknownFiles.Count);
            }
            else
            {
                ScanText = Loc.Get("History.Empty");
            }

            await LoadCorrectionsAsync(store);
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

    private async Task LoadCorrectionsAsync(Storage.ScanStore store)
    {
        Corrections.Clear();
        foreach (var c in (await store.ListCorrectionsAsync()).OrderByDescending(c => c.CreatedAtUtc))
        {
            Corrections.Add(new CorrectionRow(c.Id, c.Path, c.Language, c.CreatedAtUtc));
        }
    }

    /// <summary>Ajoute un fichier à corriger (depuis l'écran « Résultats » ou un choix de fichier).</summary>
    public void AddFile(string path)
    {
        var existing = UnknownFiles.FirstOrDefault(f => f.Path == path);
        if (existing is null)
        {
            existing = new UnknownFileViewModel(path, ScriptLanguage.Unknown, DetectionMethod.None, null);
            UnknownFiles.Insert(0, existing);
        }

        SelectedFile = existing;
    }

    [RelayCommand]
    private async Task PickFileAsync()
    {
        foreach (var p in await _dialogs.PickFilesAsync(Loc.Get("Languages.PickFile")))
        {
            AddFile(p);
        }
    }

    /// <summary>Enregistre le langage choisi pour un fichier : utilisé dès le prochain scan.</summary>
    [RelayCommand]
    private async Task TeachAsync(UnknownFileViewModel? file)
    {
        file ??= SelectedFile;
        if (file?.Language is not { } choice)
        {
            SetStatus(Loc.Get("Languages.ChooseLanguage"), error: true);
            return;
        }

        if (file.InArchive)
        {
            SetStatus(Loc.Get("Languages.ArchiveNotSupported"), error: true);
            return;
        }

        try
        {
            await using var store = await _env.OpenStoreAsync();
            await LanguageLearning.TeachAsync(store, file.Path, choice.Value, (long)(_env.Settings.MaxFileSizeMb * 1024 * 1024));
            UnknownFiles.Remove(file);
            await LoadCorrectionsAsync(store);
            SetStatus(Loc.Format("Languages.Taught", file.Path, choice.Label));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentOutOfRangeException)
        {
            SetStatus(Loc.Format("Common.Error", ex.Message), error: true);
        }
    }

    [RelayCommand]
    private async Task DeleteCorrectionAsync(CorrectionRow? row)
    {
        row ??= SelectedCorrection;
        if (row is null || !await _dialogs.ConfirmAsync(Loc.Get("Languages.DeleteTitle"), Loc.Format("Languages.DeleteConfirm", row.Path, row.LanguageLabel)))
        {
            return;
        }

        await using var store = await _env.OpenStoreAsync();
        await store.DeleteCorrectionAsync(row.Id);
        await LoadCorrectionsAsync(store);
    }
}
