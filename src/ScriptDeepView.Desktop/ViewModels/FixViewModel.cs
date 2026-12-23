using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ScriptDeepView.AI;
using ScriptDeepView.AI.Analysis;
using ScriptDeepView.Analyzers;
using ScriptDeepView.Application;
using ScriptDeepView.Application.Reporting;
using ScriptDeepView.Core.Model;
using ScriptDeepView.Desktop.Localization;
using ScriptDeepView.Desktop.Services;

namespace ScriptDeepView.Desktop.ViewModels;

/// <summary>Constat à faire corriger par l'IA.</summary>
/// <param name="Advice">Correction conseillée par la règle, ou explication de l'IA.</param>
public sealed record FixRequest(FileReport File, string RuleId, string Title, int Line, string? Advice);

/// <summary>Ligne de la comparaison avant / après.</summary>
public sealed record FixDiffRow(DiffLine Line)
{
    public string BeforeNumber => Line.BeforeNumber?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;

    public string AfterNumber => Line.AfterNumber?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;

    /// <summary>Signe à côté des lignes modifiées : la couleur seule ne suffit pas à tout le monde.</summary>
    public string BeforeSign => IsRemoved ? "−" : " ";

    public string AfterSign => IsAdded ? "+" : " ";

    public string Before => Line.Before ?? string.Empty;

    public string After => Line.After ?? string.Empty;

    public bool IsRemoved => Line.Kind is DiffKind.Changed or DiffKind.Removed;

    public bool IsAdded => Line.Kind is DiffKind.Changed or DiffKind.Added;
}

/// <summary>
/// Fenêtre « Correction proposée » : le passage avant et après, l'explication du modèle et le contrôle par les règles. Le fichier
/// n'est jamais modifié ; l'utilisateur copie le code qu'il veut garder.
/// </summary>
public sealed partial class FixViewModel(AppEnvironment env, IDialogService dialogs, ScriptChatEngine engine, FixRequest request) : ViewModelBase, IDisposable
{
    private CancellationTokenSource? _cts;
    private FixProposal? _proposal;

    public string Title => request.Title;

    public string Location => request.Line > 0 ? Loc.Format("Fix.Location", request.File.Path, request.Line) : request.File.Path;

    public ObservableCollection<FixDiffRow> Rows { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProposal))]
    [NotifyCanExecuteChangedFor(nameof(CopyCommand))]
    [NotifyCanExecuteChangedFor(nameof(ProposeCommand))]
    [NotifyCanExecuteChangedFor(nameof(StopCommand))]
    public partial bool IsWorking { get; set; }

    public bool HasProposal => Rows.Count > 0;

    [ObservableProperty]
    public partial string? Explanation { get; set; }

    /// <summary>Résultat du contrôle par les règles statiques.</summary>
    [ObservableProperty]
    public partial string? CheckText { get; set; }

    [ObservableProperty]
    public partial bool CheckIsWarning { get; set; }

    /// <summary>Secrets masqués à remettre.</summary>
    [ObservableProperty]
    public partial string? SecretNote { get; set; }

    [ObservableProperty]
    public partial string? ModelText { get; set; }

    private bool CanPropose() => !IsWorking;

    /// <summary>Demande une correction, ou une autre si une proposition est déjà affichée.</summary>
    [RelayCommand(CanExecute = nameof(CanPropose))]
    public async Task ProposeAsync()
    {
        var retry = _proposal is not null;
        IsWorking = true;
        SetStatus(Loc.Get("Fix.Working"));
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        try
        {
            var analyzer = env.CreateAnalyzer(out _);
            var script = await Task.Run(() => ScriptPreview.LoadAsync(request.File.Path, request.File.Sha256, analyzer, ct: ct), ct);
            if (script.Text is not { } content)
            {
                SetStatus(Loc.Get("Results.Preview." + script.Reason), error: true);
                return;
            }

            if (script.Changed)
            {
                // La ligne du constat peut désigner un autre code : corriger au hasard serait pire que ne rien proposer.
                SetStatus(Loc.Get("Fix.Changed"), error: true);
                return;
            }

            var subject = new FixSubject(FileName(request.File.Path), request.File.Language, request.File.LanguageVersion, content, request.Line, request.Title, request.Advice, FixVerifier.Example(request.RuleId));
            var preferences = env.Settings.ToAiPreferences() with { ModelsDirectory = env.ModelsDirectory };
            var (proposal, check) = await Task.Run(
                async () =>
                {
                    var p = await engine.FixAsync(subject, preferences, retry, c => FixVerifier.Problem(c, Check(analyzer, content, c)), ct).ConfigureAwait(false);
                    return (p, Check(analyzer, content, p));
                },
                ct);
            Show(proposal, check, analyzer);
            SetStatus(null);
        }
        catch (OperationCanceledException)
        {
            SetStatus(Loc.Get("Fix.Stopped"));
        }
        catch (Exception ex) when (ex is LlmException or ChatUnavailableException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            SetStatus(ex.Message, error: true);
        }
        finally
        {
            _cts.Dispose();
            _cts = null;
            IsWorking = false;
        }
    }

    private FixCheck Check(StaticAnalyzer analyzer, string content, FixProposal proposal) =>
        FixVerifier.Check(analyzer, content, proposal, Enum.TryParse<ScriptLanguage>(request.File.Language, out var l) ? l : ScriptLanguage.Unknown, request.RuleId);

    private void Show(FixProposal proposal, FixCheck check, StaticAnalyzer analyzer)
    {
        _proposal = proposal;
        Rows.Clear();
        foreach (var line in SideBySideDiff.Compare(proposal.Block.Text, proposal.Code, proposal.Block.StartLine))
        {
            Rows.Add(new FixDiffRow(line));
        }

        OnPropertyChanged(nameof(HasProposal));
        Explanation = proposal.Explanation;
        ModelText = Loc.Format("Fix.Model", proposal.Model);
        SecretNote = proposal.HasMaskedSecret ? Loc.Get("Fix.Secret") : null;

        if (proposal.IsUnchanged)
        {
            CheckText = Loc.Get("Fix.Unchanged");
            CheckIsWarning = true;
            return;
        }

        var parts = new List<string>
        {
            check.Resolved switch
            {
                true => Loc.Format("Fix.Resolved", request.RuleId),
                false => Loc.Format("Fix.NotResolved", request.RuleId),
                null => Loc.Get("Fix.NotChecked"),
            },
        };
        if (check.NewRules.Count > 0)
        {
            parts.Add(Loc.Format("Fix.NewFindings", string.Join(", ", check.NewRules.Select(id => $"{analyzer.Describe(id)?.Title ?? id} ({id})"))));
        }

        if (check.UnverifiedDownload)
        {
            parts.Add(Loc.Get("Fix.Unverified"));
        }

        if (check.MissingImports.Count > 0)
        {
            parts.Add(Loc.Format("Fix.MissingImports", string.Join(", ", check.MissingImports.Select(m => "import " + m))));
        }

        if (request.File.Signature is { } signature && signature.Status != nameof(Core.Signatures.SignatureStatus.NotSigned))
        {
            parts.Add(Loc.Get("Fix.Signed"));
        }

        CheckText = string.Join(" ", parts);
        CheckIsWarning = FixVerifier.Problem(proposal, check) != FixProblem.None || check.MissingImports.Count > 0;
    }

    private bool CanCopy() => !IsWorking && _proposal is not null;

    [RelayCommand(CanExecute = nameof(CanCopy))]
    private async Task CopyAsync()
    {
        await dialogs.CopyToClipboardAsync(_proposal!.Code);
        SetStatus(Loc.Get("Fix.Copied"));
    }

    private bool CanStop() => IsWorking;

    [RelayCommand(CanExecute = nameof(CanStop))]
    private void Stop() => _cts?.Cancel();

    /// <summary>La fenêtre est fermée : la réponse en cours ne sert plus.</summary>
    public void Dispose() => _cts?.Cancel();

    private static string FileName(string path) => Path.GetFileName(path.Replace('\\', '/'));
}
