using System.Collections.ObjectModel;
using System.Globalization;
using ScriptDeepView.Application;
using ScriptDeepView.Application.Reporting;
using ScriptDeepView.Core.Localization;
using ScriptDeepView.Core.Model;
using ScriptDeepView.Desktop.Localization;

namespace ScriptDeepView.Desktop.ViewModels;

/// <summary>Type d'une ligne du terminal (sa couleur).</summary>
public enum TerminalKind
{
    Normal,
    Muted,
    Command,
    Success,
    Warning,
    Error,
    Critical,
    High,
    Medium,
    Low,
    Info,
}

/// <summary>Ligne du terminal intégré. Le texte vient des scripts : affiché tel quel, jamais interprété.</summary>
public sealed record TerminalLine(string Text, TerminalKind Kind = TerminalKind.Normal);

/// <summary>Journal du scan façon ligne de commande, borné en nombre de lignes.</summary>
public sealed class TerminalLog
{
    public const int MaxLines = 5000;

    public ObservableCollection<TerminalLine> Lines { get; } = [];

    public void Clear() => Lines.Clear();

    public void Write(string text, TerminalKind kind = TerminalKind.Normal)
    {
        // Caractères de contrôle (séquences ANSI, retour chariot) neutralisés comme dans la CLI.
        var safe = new string([.. text.Select(c => char.IsControl(c) && c != '\t' ? '·' : c)]);
        Lines.Add(new TerminalLine(safe, kind));
        while (Lines.Count > MaxLines)
        {
            Lines.RemoveAt(0);
        }
    }

    public override string ToString() => string.Join(Environment.NewLine, Lines.Select(l => l.Text));

    /// <summary>Commande <c>sdv scan</c> équivalente aux options choisies.</summary>
    public static string CommandLine(Application.Settings.AppSettings s, bool force, bool ai)
    {
        var parts = new List<string> { "sdv", "scan" };
        foreach (var f in s.Folders)
        {
            parts.Add(Quote(f.Path));
        }

        foreach (var f in s.Folders.Where(f => f.MaxDepth is not null))
        {
            parts.Add("--depth-for");
            parts.Add(Quote($"{f.Path}={f.MaxDepth!.Value.ToString(CultureInfo.InvariantCulture)}"));
        }

        if (s.Archives)
        {
            parts.Add("--archives");
        }

        if (force)
        {
            parts.Add("--force");
        }

        if (ai)
        {
            parts.Add("--ai");
            if (s.Ai.ContextLength != AI.Analysis.ContextBudget.Default)
            {
                parts.Add("--ai-context");
                parts.Add(s.Ai.ContextLength.ToString(CultureInfo.InvariantCulture));
            }

            if (!s.Ai.SplitLongScripts)
            {
                parts.Add("--ai-no-split");
            }
        }

        return "$ " + string.Join(' ', parts);

        static string Quote(string v) => v.Contains(' ', StringComparison.Ordinal) ? $"\"{v}\"" : v;
    }

    /// <summary>Rapport du scan, présenté comme par <c>sdv scan</c> : fichiers avec constats, puis bilan.</summary>
    public void WriteReport(ScanReport report)
    {
        var culture = Strings.EffectiveCulture;
        foreach (var file in report.Files.Where(f => f.Findings.Count > 0 || f.Ai is not null))
        {
            Write(string.Empty);
            Write(file.Path, TerminalKind.Command);
            var lang = Strings.TryGet("Enum.ScriptLanguage." + file.Language) ?? file.Language;
            Write($"  {lang}{(file.LanguageVersion is null ? string.Empty : " " + file.LanguageVersion)} · {Loc.Format("Terminal.Lines", file.Lines)}", TerminalKind.Muted);
            if (file.Ai is { } ai)
            {
                Write("  " + Loc.Format("Terminal.Ai", ai.Summary), TerminalKind.Muted);
            }

            foreach (var f in file.Findings)
            {
                var sev = Enum.TryParse<Severity>(f.Severity, out var s) ? s : Severity.Info;
                var label = Strings.ForEnum(sev).PadRight(9);
                var pos = $"{f.Line.ToString(culture)}:{f.Column.ToString(culture)}".PadRight(8);
                Write($"  [{label}] {pos} {f.RuleId,-12} {f.Title}", Kind(sev));
                if (f.Snippet.Length > 0)
                {
                    Write("             " + f.Snippet, TerminalKind.Muted);
                }

                if (f.Fix.Length > 0)
                {
                    Write("             → " + f.Fix, TerminalKind.Muted);
                }
            }
        }
    }

    public void WriteSummary(ScanSummary s)
    {
        Write(string.Empty);
        foreach (var issue in s.Issues.Take(200))
        {
            var kind = Strings.TryGet("Issue." + issue.Kind) ?? issue.Kind;
            Write($"! {kind} {issue.Path} {issue.Detail}".TrimEnd(), TerminalKind.Warning);
        }

        if (s.TokensPerSecond is { } speed)
        {
            Write(Strings.Format("Ai.Speed", BenchmarksViewModel.Format(speed)), TerminalKind.Muted);
        }

        Write(
            Loc.Format("Terminal.Summary", s.Files, s.Findings, s.Reused, s.Errors, s.Duration.TotalSeconds.ToString("0.0", Strings.EffectiveCulture), s.ScanId),
            s.Status == Storage.Entities.ScanStatus.Completed ? TerminalKind.Success : TerminalKind.Error);
    }

    internal static TerminalKind Kind(Severity s) => s switch
    {
        Severity.Critical => TerminalKind.Critical,
        Severity.High => TerminalKind.High,
        Severity.Medium => TerminalKind.Medium,
        Severity.Low => TerminalKind.Low,
        _ => TerminalKind.Info,
    };
}

/// <summary>Couleur d'une ligne du terminal (fond sombre).</summary>
public sealed class TerminalBrush : Avalonia.Data.Converters.IValueConverter
{
    public static TerminalBrush Instance { get; } = new();

    private static Avalonia.Media.IBrush B(string c) => new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse(c));

    private static readonly Dictionary<TerminalKind, Avalonia.Media.IBrush> Brushes = new()
    {
        [TerminalKind.Normal] = B("#E6E6E6"),
        [TerminalKind.Muted] = B("#9DA5B4"),
        [TerminalKind.Command] = B("#61AFEF"),
        [TerminalKind.Success] = B("#98C379"),
        [TerminalKind.Warning] = B("#E5C07B"),
        [TerminalKind.Error] = B("#FF6B6B"),
        [TerminalKind.Critical] = B("#FF5C8A"),
        [TerminalKind.High] = B("#FF6B6B"),
        [TerminalKind.Medium] = B("#E5C07B"),
        [TerminalKind.Low] = B("#56B6C2"),
        [TerminalKind.Info] = B("#ABB2BF"),
    };

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is TerminalKind k && Brushes.TryGetValue(k, out var b) ? b : Brushes[TerminalKind.Normal];

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}
