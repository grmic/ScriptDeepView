using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ScriptDeepView.AI;
using ScriptDeepView.AI.Analysis;
using ScriptDeepView.Analyzers;
using ScriptDeepView.Application;
using ScriptDeepView.Application.Reporting;
using ScriptDeepView.Core.Localization;
using ScriptDeepView.Desktop.Localization;
using ScriptDeepView.Desktop.Services;
using ScriptDeepView.Storage.Entities;

namespace ScriptDeepView.Desktop.ViewModels;

/// <summary>Demande d'ouverture d'une discussion.</summary>
/// <param name="Findings">Constats du script, avec l'avis de l'utilisateur.</param>
/// <param name="Focus">Constat à discuter ; <c>null</c> pour le script en général.</param>
public sealed record ChatRequest(FileReport File, IReadOnlyList<ChatFinding> Findings, ChatFinding? Focus);

/// <summary>Morceau d'un message : texte, ou bloc de code.</summary>
public sealed record ChatSegment(string Text, bool IsCode);

/// <summary>Message affiché. Le texte du modèle n'est jamais interprété (ni lien, ni mise en forme), sauf les blocs de code.</summary>
public sealed partial class ChatMessageViewModel(bool isUser, string text) : ObservableObject
{
    public bool IsUser { get; } = isUser;

    public string Author => Loc.Get(IsUser ? "Chat.You" : "Chat.Ai");

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Segments))]
    public partial string Text { get; set; } = text;

    /// <summary>Précisions sur la réponse : modèle, vitesse, script lu en partie…</summary>
    [ObservableProperty]
    public partial string? Note { get; set; }

    public IReadOnlyList<ChatSegment> Segments => Split(Text);

    internal static IReadOnlyList<ChatSegment> Split(string text)
    {
        var result = new List<ChatSegment>();
        var current = new StringBuilder();
        var code = false;
        void Flush()
        {
            var part = current.ToString().Trim('\n');
            if (part.Trim().Length > 0)
            {
                result.Add(new ChatSegment(part, code));
            }

            current.Clear();
        }

        foreach (var line in text.ReplaceLineEndings("\n").Split('\n'))
        {
            if (line.TrimStart().StartsWith("```", StringComparison.Ordinal))
            {
                Flush();
                code = !code;
                continue;
            }

            current.Append(line).Append('\n');
        }

        Flush();
        return result;
    }
}

/// <summary>Discussion enregistrée, dans la liste de choix.</summary>
public sealed record SavedChat(ChatConversationEntity Entity)
{
    public string Label => $"{Entity.UpdatedAtUtc.ToLocalTime().ToString("g", Strings.EffectiveCulture)} · {Entity.Title}";

    public override string ToString() => Label;
}

/// <summary>
/// Fenêtre de discussion avec le modèle sur un script. Les questions portent sur le contenu actuel du fichier, relu à chaque
/// question, secrets masqués. Rien n'est enregistré tant que l'utilisateur n'a pas coché « Conserver les discussions ».
/// </summary>
public sealed partial class ChatViewModel : ViewModelBase
{
    private readonly AppEnvironment _env;
    private readonly IDialogService _dialogs;
    private readonly ScriptChatEngine _engine;
    private readonly Func<bool> _scanRunning;
    private readonly StaticAnalyzer _analyzer;
    private readonly SemaphoreSlim _saving = new(1, 1);

    /// <summary>Échanges terminés de la discussion affichée ; les <see cref="_savedCount"/> premiers sont en base.</summary>
    private readonly List<ChatMessageEntity> _exchanges = [];
    private int _savedCount;
    private ChatConversationEntity? _conversation;
    private string? _currentSha;
    private CancellationTokenSource? _cts;
    private ChatRequest _request;
    private bool _loading;
    private string? _suggestion;

    public ChatViewModel(AppEnvironment env, IDialogService dialogs, ScriptChatEngine engine, ChatRequest request, Func<bool>? scanRunning = null)
    {
        ArgumentNullException.ThrowIfNull(env);
        ArgumentNullException.ThrowIfNull(request);
        _env = env;
        _dialogs = dialogs;
        _engine = engine;
        _scanRunning = scanRunning ?? (() => false);
        _analyzer = env.CreateAnalyzer(out _);
        _request = request;
        Focus(request);
    }

    /// <summary>Messages de la discussion affichée.</summary>
    public ObservableCollection<ChatMessageViewModel> Messages { get; } = [];

    /// <summary>Discussions enregistrées pour ce script.</summary>
    public ObservableCollection<SavedChat> SavedChats { get; } = [];

    public string Path => _request.File.Path;

    public string FileName => System.IO.Path.GetFileName(Path.Replace('\\', '/'));

    public string Title => Loc.Format("Chat.Title", FileName);

    public bool IsEmpty => Messages.Count == 0;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SendCommand))]
    public partial string Input { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    [NotifyCanExecuteChangedFor(nameof(SendCommand))]
    [NotifyCanExecuteChangedFor(nameof(StopCommand))]
    [NotifyCanExecuteChangedFor(nameof(NewCommand))]
    [NotifyCanExecuteChangedFor(nameof(DeleteCommand))]
    [NotifyCanExecuteChangedFor(nameof(ExportCommand))]
    public partial bool IsAnswering { get; set; }

    public bool IsIdle => !IsAnswering;

    /// <summary>Conserve la discussion affichée et les suivantes sur ce script.</summary>
    [ObservableProperty]
    public partial bool KeepChats { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DeleteCommand))]
    public partial SavedChat? SelectedChat { get; set; }

    /// <summary>Avertissement : script modifié depuis l'analyse ou depuis la discussion, ou contenu indisponible.</summary>
    [ObservableProperty]
    public partial string? Warning { get; set; }

    /// <summary>Réglage de tolérance appliqué, rappelé sous la zone de saisie.</summary>
    [ObservableProperty]
    public partial string? ToleranceText { get; set; }

    /// <summary>Charge le choix de conservation, les discussions enregistrées et l'état du script.</summary>
    public async Task LoadAsync()
    {
        UpdateTolerance();
        try
        {
            await ReadScriptAsync(CancellationToken.None);
            var (keep, chats) = await Task.Run(async () =>
            {
                await using var store = await _env.OpenStoreAsync().ConfigureAwait(false);
                return (await store.KeepsChatsAsync(Path).ConfigureAwait(false), await store.ListChatsAsync(Path).ConfigureAwait(false));
            });
            _loading = true;
            KeepChats = keep;
            ShowSaved(chats);
        }
        catch (Exception ex) when (IsStorageError(ex))
        {
            SetStatus(Loc.Format("Common.Error", ex.Message), error: true);
        }
        finally
        {
            _loading = false;
        }
    }

    /// <summary>La fenêtre est déjà ouverte et l'utilisateur demande à discuter d'un (autre) constat du même script.</summary>
    public void Focus(ChatRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        _request = request;
        // Une question proposée et non modifiée peut être remplacée ; un texte saisi par l'utilisateur, jamais.
        if (Input.Trim().Length > 0 && Input != _suggestion)
        {
            return;
        }

        if (request.Focus is { } f)
        {
            Input = _suggestion = Loc.Format("Chat.FindingQuestion", f.Title, f.Line);
        }
        else if (IsEmpty)
        {
            Input = _suggestion = Loc.Get("Chat.ScriptQuestion");
        }
    }

    private void UpdateTolerance() =>
        ToleranceText = Loc.Format("Chat.Tolerance", Loc.Get("Settings.Tolerance." + _env.Settings.Ai.ChatTolerance));

    // ---- Questions et réponses ---------------------------------------------------------------------------------------

    private bool CanSend() => !IsAnswering && Input.Trim().Length > 0;

    [RelayCommand(CanExecute = nameof(CanSend))]
    private async Task SendAsync()
    {
        if (_scanRunning())
        {
            SetStatus(Loc.Get("Chat.ScanRunning"), error: true);
            return;
        }

        IsAnswering = true;
        SetStatus(Loc.Get("Chat.Thinking"));
        UpdateTolerance();
        var typed = Input;
        // Un secret collé dans la question n'est ni envoyé ni enregistré.
        var question = SecretRedactor.RedactProse(_analyzer.Masker.Mask(typed.Trim()));
        Input = string.Empty;
        var asked = new ChatMessageViewModel(true, question);
        var answer = new ChatMessageViewModel(false, string.Empty);
        Messages.Add(asked);
        OnPropertyChanged(nameof(IsEmpty));
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        var partial = string.Empty;
        try
        {
            var script = await ReadScriptAsync(ct);
            var history = _exchanges.Where(e => !e.Refused).Select(e => new ChatExchange(e.Question, e.Answer)).ToList();
            var focus = _request.Focus is { } f && question.Contains(f.Title, StringComparison.Ordinal) ? f.Line : (int?)null;
            var preferences = _env.Settings.ToAiPreferences() with { ModelsDirectory = _env.ModelsDirectory };
            var tolerance = _env.Settings.Ai.ChatTolerance;

            ChatReply reply;
            using (var progress = new ThrottledProgress<string>(ShowPartial, TimeSpan.FromMilliseconds(120)))
            {
                reply = await Task.Run(() => _engine.AskAsync(new ChatQuestion(script, history, question, tolerance, focus), preferences, progress, ct: ct), ct);
            }

            var text = reply.Cut ? reply.Text + "\n\n" + Loc.Get("Chat.Cut") : reply.Text;
            Show(text);
            answer.Note = Note(reply);
            _exchanges.Add(new ChatMessageEntity { CreatedAtUtc = DateTime.UtcNow, Question = question, Answer = text, Refused = reply.Refused, Model = reply.Model });
            SetStatus(null);
            await SaveAsync();
        }
        catch (OperationCanceledException)
        {
            if (partial.Length > 0)
            {
                var text = partial + "\n\n" + Loc.Get("Chat.Interrupted");
                Show(text);
                _exchanges.Add(new ChatMessageEntity { CreatedAtUtc = DateTime.UtcNow, Question = question, Answer = text });
                SetStatus(null);
                await SaveAsync();
            }
            else
            {
                GiveBack();
                SetStatus(Loc.Get("Chat.Stopped"));
            }
        }
        catch (Exception ex) when (ex is LlmException or ChatUnavailableException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            GiveBack();
            SetStatus(ex.Message, error: true);
        }
        finally
        {
            _cts.Dispose();
            _cts = null;
            IsAnswering = false;
        }

        void Show(string text)
        {
            answer.Text = text;
            if (!Messages.Contains(answer))
            {
                Messages.Add(answer);
            }
        }

        void ShowPartial(string raw)
        {
            var text = ChatPromptBuilder.CleanAnswer(raw);
            // Le début d'un refus n'est pas affiché : il est remplacé par un texte clair à la fin.
            if (text.Length > ChatPromptBuilder.OffTopicMarker.Length + 4 && !ChatPromptBuilder.IsOffTopic(text))
            {
                partial = text;
                Show(text);
            }
        }

        void GiveBack()
        {
            Messages.Remove(asked);
            Messages.Remove(answer);
            OnPropertyChanged(nameof(IsEmpty));
            if (Input.Length == 0)
            {
                Input = typed;
            }
        }
    }

    private static string Note(ChatReply reply)
    {
        var parts = new List<string> { reply.Model };
        if (reply.TokensPerSecond is { } speed)
        {
            parts.Add(Loc.Format("Chat.Speed", speed.ToString("0.0", Strings.EffectiveCulture)));
        }

        if (reply.Partial)
        {
            parts.Add(Loc.Get("Chat.Partial"));
        }

        if (reply.HistoryTrimmed)
        {
            parts.Add(Loc.Get("Chat.HistoryTrimmed"));
        }

        return string.Join(" · ", parts);
    }

    /// <summary>Relit le script (jamais exécuté, secrets masqués) et met à jour l'avertissement.</summary>
    private async Task<ChatScript> ReadScriptAsync(CancellationToken ct)
    {
        var file = _request.File;
        var preview = await Task.Run(() => ScriptPreview.LoadAsync(file.Path, file.Sha256, _analyzer, ct: ct), ct);
        _currentSha = preview.Sha256;
        UpdateWarning(preview);
        return new ChatScript(
            FileName,
            file.Language,
            file.LanguageVersion,
            preview.Text,
            preview.Changed,
            file.Ai?.Summary,
            [.. _request.Findings.Select(f => f with { Comment = f.Comment is null ? null : SecretRedactor.RedactProse(_analyzer.Masker.Mask(f.Comment)) })]);
    }

    private void UpdateWarning(ScriptPreviewResult? preview = null)
    {
        _lastPreview = preview ?? _lastPreview;
        Warning = _lastPreview switch
        {
            null => null,
            { Text: null } p => Loc.Get("Results.Preview." + p.Reason) + " " + Loc.Get("Chat.NoContent"),
            _ when _conversation?.Sha256 is { } sha && sha != _currentSha => Loc.Get("Chat.OldConversation"),
            { Changed: true } => Loc.Get("Chat.ScriptChanged"),
            _ => null,
        };
    }

    private ScriptPreviewResult? _lastPreview;

    private bool CanStop() => IsAnswering;

    [RelayCommand(CanExecute = nameof(CanStop))]
    private void Stop() => _cts?.Cancel();

    /// <summary>Arrête la réponse en cours à la fermeture de la fenêtre.</summary>
    public void OnClosed() => _cts?.Cancel();

    [RelayCommand]
    private Task CopyAsync(ChatMessageViewModel? message) => message is null ? Task.CompletedTask : _dialogs.CopyToClipboardAsync(message.Text);

    // ---- Discussions enregistrées ------------------------------------------------------------------------------------

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private void New()
    {
        Reset(null, []);
        _loading = true;
        SelectedChat = null;
        _loading = false;
        SetStatus(null);
    }

    private void Reset(ChatConversationEntity? conversation, List<ChatMessageEntity> exchanges)
    {
        _conversation = conversation;
        _exchanges.Clear();
        _exchanges.AddRange(exchanges);
        _savedCount = exchanges.Count;
        Messages.Clear();
        foreach (var e in exchanges)
        {
            Messages.Add(new ChatMessageViewModel(true, e.Question));
            Messages.Add(new ChatMessageViewModel(false, e.Answer) { Note = e.Model.Length == 0 ? null : e.Model });
        }

        OnPropertyChanged(nameof(IsEmpty));
        UpdateWarning();
    }

    partial void OnSelectedChatChanged(SavedChat? value)
    {
        if (!_loading && value is not null)
        {
            _ = OpenAsync(value);
        }
    }

    internal async Task OpenAsync(SavedChat chat)
    {
        try
        {
            var messages = await Task.Run(async () =>
            {
                await using var store = await _env.OpenStoreAsync().ConfigureAwait(false);
                return await store.GetChatMessagesAsync(chat.Entity.Id).ConfigureAwait(false);
            });
            if (SelectedChat == chat && !IsAnswering)
            {
                Reset(chat.Entity, messages);
                SetStatus(null);
            }
        }
        catch (Exception ex) when (IsStorageError(ex))
        {
            SetStatus(Loc.Format("Common.Error", ex.Message), error: true);
        }
    }

    partial void OnKeepChatsChanged(bool value)
    {
        if (!_loading)
        {
            _ = ApplyKeepAsync();
        }
    }

    internal async Task ApplyKeepAsync()
    {
        try
        {
            // Case cochée puis décochée aussitôt : les écritures se suivent, et la dernière enregistre le choix affiché.
            await _saving.WaitAsync();
            try
            {
                var keep = KeepChats;
                await Task.Run(async () =>
                {
                    await using var store = await _env.OpenStoreAsync().ConfigureAwait(false);
                    await store.SetKeepsChatsAsync(Path, keep).ConfigureAwait(false);
                });
            }
            finally
            {
                _saving.Release();
            }

            await SaveAsync();
        }
        catch (Exception ex) when (IsStorageError(ex))
        {
            SetStatus(Loc.Format("Chat.SaveFailed", ex.Message), error: true);
        }
    }

    /// <summary>Enregistre les échanges qui ne le sont pas encore, si l'utilisateur l'a choisi.</summary>
    private async Task SaveAsync()
    {
        await _saving.WaitAsync();
        try
        {
            if (!KeepChats || _savedCount == _exchanges.Count)
            {
                return;
            }

            var pending = _exchanges.Skip(_savedCount).ToList();
            var conversation = _conversation ?? new ChatConversationEntity { Path = Path, Sha256 = _currentSha, Title = Shorten(_exchanges[0].Question) };
            var (id, chats) = await Task.Run(async () =>
            {
                await using var store = await _env.OpenStoreAsync().ConfigureAwait(false);
                var saved = await store.SaveChatAsync(conversation, pending).ConfigureAwait(false);
                return (saved, await store.ListChatsAsync(Path).ConfigureAwait(false));
            });
            _savedCount += pending.Count;
            _conversation = chats.First(c => c.Id == id);
            ShowSaved(chats);
        }
        catch (Exception ex) when (IsStorageError(ex))
        {
            SetStatus(Loc.Format("Chat.SaveFailed", ex.Message), error: true);
        }
        finally
        {
            _saving.Release();
        }
    }

    private void ShowSaved(List<ChatConversationEntity> chats)
    {
        var before = _loading;
        _loading = true;
        SavedChats.Clear();
        foreach (var c in chats)
        {
            SavedChats.Add(new SavedChat(c));
        }

        SelectedChat = SavedChats.FirstOrDefault(c => c.Entity.Id == _conversation?.Id);
        _loading = before;
    }

    private bool CanDelete() => !IsAnswering && SelectedChat is not null;

    [RelayCommand(CanExecute = nameof(CanDelete))]
    private async Task DeleteAsync()
    {
        if (SelectedChat is not { } chat || !await _dialogs.ConfirmAsync(Loc.Get("Chat.DeleteTitle"), Loc.Format("Chat.DeleteConfirm", chat.Label)))
        {
            return;
        }

        try
        {
            var chats = await Task.Run(async () =>
            {
                await using var store = await _env.OpenStoreAsync().ConfigureAwait(false);
                await store.DeleteChatAsync(chat.Entity.Id).ConfigureAwait(false);
                return await store.ListChatsAsync(Path).ConfigureAwait(false);
            });
            Reset(null, []);
            ShowSaved(chats);
            SetStatus(Loc.Get("Chat.Deleted"));
        }
        catch (Exception ex) when (IsStorageError(ex))
        {
            SetStatus(Loc.Format("Common.Error", ex.Message), error: true);
        }
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private async Task ExportAsync()
    {
        if (_exchanges.Count == 0)
        {
            SetStatus(Loc.Get("Chat.NothingToExport"));
            return;
        }

        var name = $"scriptdeepview-discussion-{DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture)}.md";
        if (await _dialogs.SaveFileAsync(Loc.Get("Chat.ExportTitle"), name, "md") is not { } path)
        {
            return;
        }

        var sb = new StringBuilder();
        sb.Append("# ").AppendLine(Title).AppendLine().AppendLine(Path).AppendLine().AppendLine(Loc.Get("Chat.Reminder")).AppendLine();
        foreach (var e in _exchanges)
        {
            sb.Append("## ").Append(Loc.Get("Chat.You")).Append(" · ").AppendLine(e.CreatedAtUtc.ToLocalTime().ToString("g", Strings.EffectiveCulture)).AppendLine();
            sb.AppendLine(e.Question).AppendLine();
            sb.Append("## ").Append(Loc.Get("Chat.Ai")).AppendLine(e.Model.Length == 0 ? string.Empty : $" · {e.Model}").AppendLine();
            sb.AppendLine(e.Answer).AppendLine();
        }

        try
        {
            await File.WriteAllTextAsync(path, sb.ToString());
            SetStatus(Loc.Format("Results.Exported", path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SetStatus(Loc.Format("Common.Error", ex.Message), error: true);
        }
    }

    private static string Shorten(string question)
    {
        var line = question.ReplaceLineEndings(" ").Trim();
        return line.Length <= 80 ? line : line[..79].TrimEnd() + "…";
    }

    private static bool IsStorageError(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or InvalidOperationException or Microsoft.Data.Sqlite.SqliteException or Microsoft.EntityFrameworkCore.DbUpdateException;
}
