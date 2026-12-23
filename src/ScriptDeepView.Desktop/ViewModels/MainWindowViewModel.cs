using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ScriptDeepView.AI.Hardware;
using ScriptDeepView.Application;
using ScriptDeepView.Desktop.Localization;
using ScriptDeepView.Desktop.Services;

namespace ScriptDeepView.Desktop.ViewModels;

/// <summary>Entrée du menu latéral.</summary>
public sealed record NavItem(string Title, string Glyph, ViewModelBase Page);

/// <summary>Fenêtre principale : menu latéral et écran affiché.</summary>
public sealed partial class MainWindowViewModel : ObservableObject
{
    public MainWindowViewModel(AppEnvironment env, IDialogService dialogs, IHardwareProbe? probe = null, ScriptChatEngine? chatEngine = null)
    {
        Environment = env;
        _dialogs = dialogs;
        ChatEngine = chatEngine ?? new ScriptChatEngine(() => env.CreateAnalyzer(out _));
        Scan = new ScanViewModel(env, dialogs);
        Results = new ResultsViewModel(env, dialogs);
        History = new HistoryViewModel(env, dialogs);
        Rules = new RulesViewModel(env, dialogs);
        Ai = new AiViewModel(env, dialogs, probe)
        {
            IsScanRunning = () => Scan.IsRunning,
            HasOpenChats = () => _chats.Count > 0,
        };
        Benchmarks = new BenchmarksViewModel(env);
        Languages = new LanguagesViewModel(env, dialogs);
        File = new FileViewModel(env, dialogs)
        {
            IsScanRunning = () => Scan.IsRunning,
            HasOpenChats = () => _chats.Count > 0,
            FlushPending = Results.WritePendingAsync,
        };
        Settings = new SettingsViewModel(env, probe, dialogs);
        env.DatabaseChanged += (_, _) =>
        {
            // Les résultats affichés viennent de l'ancienne base.
            Results.OnScanDeleted(null);
            Scan.LastScanId = null;
        };

        Pages =
        [
            new(Loc.Get("Nav.Scan"), "⌕", Scan),
            new(Loc.Get("Nav.Results"), "☰", Results),
            new(Loc.Get("Nav.History"), "↺", History),
            new(Loc.Get("Nav.Rules"), "✓", Rules),
            new(Loc.Get("Nav.Ai"), "✦", Ai),
            new(Loc.Get("Nav.Benchmarks"), "≈", Benchmarks),
            new(Loc.Get("Nav.Languages"), "?", Languages),
            new(Loc.Get("Nav.File"), "▤", File),
            new(Loc.Get("Nav.Settings"), "⚙", Settings),
        ];
        SelectedPage = Pages[0];

        Results.IsScanRunning = History.IsScanRunning = () => Scan.IsRunning;
        Scan.ScanCompleted += async (_, id) =>
        {
            var source = Scan.LastScanSourceId;
            await OpenResultsAsync(id);
            if (Results.Report?.ScanId == id)
            {
                Results.SourceScanId = source;
            }
        };
        Results.AnalyzeRequested += async (_, request) =>
        {
            Navigate(Scan, reload: false);
            await Scan.RunSelectionAsync(request);
        };
        // Le scan charge son propre modèle : celui des discussions libère d'abord la mémoire.
        Scan.BeforeAi = ChatEngine.ReleaseAsync;
        Results.ChatRequested += (_, request) => OpenChat(request);
        Results.FixRequested += async (_, request) => await OpenFixAsync(request);
        Rules.ExclusionsChanged += async (_, _) => await Results.RefreshExclusionsAsync();
        History.ScanDeleted += (_, deleted) => Results.OnScanDeleted(deleted.Id);
        History.OpenRequested += async (_, id) => await OpenResultsAsync(id);
        Results.TeachLanguageRequested += (_, path) =>
        {
            Languages.AddFile(path);
            Navigate(Languages, reload: false);
        };
    }

    private readonly IDialogService _dialogs;
    private readonly Dictionary<string, ChatViewModel> _chats = new(StringComparer.Ordinal);

    public ScriptChatEngine ChatEngine { get; }

    /// <summary>Ouvre la discussion d'un script ; une seule fenêtre par script.</summary>
    internal ChatViewModel OpenChat(ChatRequest request)
    {
        if (_chats.TryGetValue(request.File.Path, out var chat))
        {
            chat.Focus(request);
        }
        else
        {
            chat = new ChatViewModel(Environment, _dialogs, ChatEngine, request, () => Scan.IsRunning);
            _chats[request.File.Path] = chat;
            _ = chat.LoadAsync();
        }

        var opened = chat;
        _dialogs.ShowChat(opened, () =>
        {
            opened.OnClosed();
            _chats.Remove(opened.Path);
            if (_chats.Count == 0)
            {
                _ = ChatEngine.ReleaseAsync();
            }
        });
        return opened;
    }

    /// <summary>Ouvre la fenêtre de correction et lance la demande ; le modèle est déchargé ensuite, sauf si une discussion est ouverte.</summary>
    internal async Task OpenFixAsync(FixRequest request)
    {
        using var fix = new FixViewModel(Environment, _dialogs, ChatEngine, request);
        _ = fix.ProposeAsync();
        await _dialogs.ShowFixAsync(fix);
        fix.StopCommand.Execute(null);
        if (_chats.Count == 0)
        {
            await ChatEngine.ReleaseAsync();
        }
    }

    public AppEnvironment Environment { get; }

    [RelayCommand]
    private Task ShowAboutAsync() => _dialogs.ShowAboutAsync();

    [RelayCommand]
    private async Task ShowUpdateAsync()
    {
        using var update = new UpdateViewModel(_dialogs);
        _ = update.CheckAsync();
        await _dialogs.ShowUpdateAsync(update);
    }

    public ScanViewModel Scan { get; }

    public ResultsViewModel Results { get; }

    public HistoryViewModel History { get; }

    public RulesViewModel Rules { get; }

    public AiViewModel Ai { get; }

    public BenchmarksViewModel Benchmarks { get; }

    public LanguagesViewModel Languages { get; }

    public FileViewModel File { get; }

    public SettingsViewModel Settings { get; }

    public IReadOnlyList<NavItem> Pages { get; }

    [ObservableProperty]
    public partial NavItem SelectedPage { get; set; }

    public string Title => Loc.Get("App.Title");

    public async Task OpenResultsAsync(long scanId)
    {
        Navigate(Results, reload: false);
        await Results.LoadAsync(scanId);
    }

    public void Navigate(ViewModelBase page, bool reload = true)
    {
        _reload = reload;
        SelectedPage = Pages.First(p => p.Page == page);
        _reload = true;
    }

    private bool _reload = true;

    /// <summary>Chargement des données de l'écran à son ouverture.</summary>
    partial void OnSelectedPageChanged(NavItem value)
    {
        if (!_reload || value is null)
        {
            return;
        }

        if (value.Page is AiViewModel ai)
        {
            // Le disque des modèles a pu être branché ou débranché entre-temps.
            ai.RefreshModelsDirectory();
        }

        switch (value.Page)
        {
            case HistoryViewModel h:
                _ = h.RefreshAsync();
                break;
            case BenchmarksViewModel b:
                _ = b.RefreshAsync();
                break;
            case RulesViewModel r:
                r.Reload();
                _ = r.LoadExclusionsAsync();
                break;
            case LanguagesViewModel l:
                _ = l.LoadAsync();
                break;
            case FileViewModel f:
                f.Refresh();
                break;
            case AiViewModel a when a.Providers.Count == 0:
                _ = a.RefreshAsync();
                break;
            case AiViewModel a:
                _ = a.UpdateAdviceAsync();
                break;
            case ResultsViewModel res when res.Report is null:
                _ = LoadLatestAsync(res);
                break;
            case ScanViewModel:
            case SettingsViewModel:
            default:
                break;
        }
    }

    private async Task LoadLatestAsync(ResultsViewModel results)
    {
        long? latest;
        await using (var store = await Environment.OpenStoreAsync())
        {
            latest = await store.LatestScanIdAsync();
        }

        if (latest is { } id)
        {
            await results.LoadAsync(id);
        }
    }
}
