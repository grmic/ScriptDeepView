using System.Globalization;
using System.Text;
using ScriptDeepView.Application;
using ScriptDeepView.Application.Reporting;
using ScriptDeepView.Core.Analysis;
using ScriptDeepView.Core.Localization;
using ScriptDeepView.Core.Model;
using ScriptDeepView.Storage.Entities;

namespace ScriptDeepView.Cli;

/// <summary>Affichage console. Tout texte issu des scripts analysés est neutralisé (pas de séquences d'échappement).</summary>
internal static class ConsoleOutput
{
    public static void PrintReport(ScanReport report)
    {
        var withFindings = report.Files.Where(f => f.Findings.Count > 0).ToList();
        // Les plus risqués en tête.
        foreach (var file in report.Files.Where(f => f.Findings.Count > 0 || f.Ai is not null).OrderByDescending(f => f.RiskScore).ThenBy(f => f.Path, StringComparer.Ordinal))
        {
            Console.WriteLine();
            if (file.RiskLevel is { } level)
            {
                WriteColored(ColorOf(Enum.Parse<Severity>(level)), Strings.Format("Report.Risk", file.RiskScore) + "  ", newLine: false);
            }

            WriteColored(ConsoleColor.Cyan, Safe(file.Path));
            Console.WriteLine(Strings.Format("Cli.Report.FileInfo", Strings.ForEnum(Enum.Parse<ScriptLanguage>(file.Language)), file.LanguageVersion ?? "?", file.Lines, file.Reused ? Strings.Get("Cli.Report.Reused") : string.Empty));
            if (file.Signature is { } signature)
            {
                var broken = signature.Status is nameof(Core.Signatures.SignatureStatus.Altered) or nameof(Core.Signatures.SignatureStatus.Invalid);
                WriteColored(broken ? ConsoleColor.DarkYellow : ConsoleColor.DarkGray, $"  {Strings.Get("Report.Signature")} {Safe(signature.Description)}");
            }

            foreach (var f in file.Findings)
            {
                var severity = Enum.Parse<Severity>(f.Severity);
                Console.Write("  ");
                WriteColored(ColorOf(severity), $"[{Strings.ForEnum(severity),-9}]", newLine: false);
                var location = f.Line > 0 ? $"{f.Line}:{f.Column}" : "—";
                Console.WriteLine($" {location,-8} {f.RuleId,-12} {f.Title}");
                if (f.Snippet.Length > 0)
                {
                    WriteColored(ConsoleColor.DarkGray, "             " + Safe(f.Snippet));
                }

                WriteColored(ConsoleColor.DarkGreen, "             → " + f.Fix);
                if (file.Ai?.Reviews.FirstOrDefault(r => r.RuleId == f.RuleId && (r.Line == f.Line || r.Line == 0)) is { } review)
                {
                    var verdict = Strings.ForEnum(Enum.Parse<AI.Analysis.AiVerdict>(review.Verdict));
                    WriteColored(review.Verdict == nameof(AI.Analysis.AiVerdict.FalsePositive) ? ConsoleColor.DarkYellow : ConsoleColor.DarkCyan, "             " + Strings.Format("Cli.Ai.Report.Review", verdict, Safe(review.Explanation.Replace('\n', ' '))));
                }

                PrintUserReview(f.UserStatus, f.UserComment);
                if (f.ExclusionReason is { } reason)
                {
                    WriteColored(ConsoleColor.Magenta, $"             ✎ {Strings.Get("Report.Excluded")} : {Safe(reason.Replace('\n', ' '))}");
                }
            }

            if (file.Ai is { } ai)
            {
                PrintAi(ai);
            }
        }

        Console.WriteLine();
        Console.WriteLine(Strings.Format("Cli.Report.Totals", report.Totals.Files, withFindings.Count, report.Totals.Findings));
        if (report.HiddenFalsePositives is { } hidden)
        {
            Console.WriteLine(Strings.Format("Report.HiddenFalsePositives", hidden));
        }

        if (report.HiddenExclusions is { } excluded)
        {
            Console.WriteLine(Strings.Format("Report.HiddenExclusions", excluded));
        }

        foreach (var (severity, count) in report.Totals.BySeverity.Where(kv => kv.Value > 0))
        {
            var s = Enum.Parse<Severity>(severity);
            Console.Write("  ");
            WriteColored(ColorOf(s), $"{Strings.ForEnum(s),-10}", newLine: false);
            Console.WriteLine(count.ToString(CultureInfo.CurrentCulture));
        }

        if (report.Totals.ByLanguage.Count > 0)
        {
            Console.WriteLine(Strings.Format("Cli.Report.Languages", string.Join(", ", report.Totals.ByLanguage.Select(kv => $"{Strings.ForEnum(Enum.Parse<ScriptLanguage>(kv.Key))} ({kv.Value})"))));
        }
    }

    private static void PrintUserReview(string? status, string? comment)
    {
        if (status is not null || comment is not null)
        {
            var label = Strings.TryGet($"Enum.FindingStatus.{status ?? "ToReview"}") ?? status;
            WriteColored(ConsoleColor.Magenta, $"             ✎ {label}{(comment is null ? string.Empty : " : " + Safe(comment.Replace('\n', ' ')))}");
        }
    }

    private static void PrintAi(AiReport ai)
    {
        var risk = ai.Risk is null ? Strings.Get("Cli.Ai.Report.NoRisk") : Strings.ForEnum(Enum.Parse<Severity>(ai.Risk));
        WriteColored(ConsoleColor.White, "  " + Strings.Format("Cli.Ai.Report.Header", risk) + (ai.Truncated ? " " + Strings.Get("Cli.Ai.Report.Truncated") : string.Empty));
        foreach (var line in Safe(ai.Summary.Replace('\n', ' ')).Split(' ').Chunk(14).Select(words => string.Join(' ', words)))
        {
            Console.WriteLine("    " + line);
        }

        foreach (var f in ai.Findings)
        {
            var severity = Enum.Parse<Severity>(f.Severity);
            Console.Write("  ");
            WriteColored(ColorOf(severity), $"[{Strings.ForEnum(severity),-9}]", newLine: false);
            var location = f.Line > 0 ? f.Line.ToString(CultureInfo.InvariantCulture) : "—";
            Console.WriteLine($" {location,-8} {Strings.Get("Cli.Ai.Report.Tag"),-12} {Safe(f.Title)}");
            if (f.Explanation.Length > 0)
            {
                WriteColored(ConsoleColor.DarkGray, "             " + Safe(f.Explanation.Replace('\n', ' ')));
            }

            if (f.Fix.Length > 0)
            {
                WriteColored(ConsoleColor.DarkGreen, "             → " + Safe(f.Fix.Replace('\n', ' ')));
            }

            PrintUserReview(f.UserStatus, f.UserComment);
        }
    }

    public static void PrintHardware(AI.Hardware.HardwareProfile hardware, AI.Models.ModelRecommendation recommendation)
    {
        Console.WriteLine(Strings.Format(
            "Cli.Ai.Status.Hardware",
            AiCommands.Gb(hardware.TotalMemoryBytes),
            hardware.LogicalCores,
            Strings.ForEnum(hardware.Accelerator),
            hardware.GpuName is null ? string.Empty : $"{Safe(hardware.GpuName)}{(hardware.GpuMemoryBytes is { } g ? " " + AiCommands.Gb(g) : string.Empty)}"));
        if (recommendation.Model is { } m)
        {
            WriteColored(ConsoleColor.Green, Strings.Format("Cli.Ai.Status.Recommended", m.DisplayName, m.OllamaTag));
        }

        Console.WriteLine("  " + Strings.Format(recommendation.ReasonKey, AiCommands.Gb(recommendation.BudgetBytes)));
    }

    public static void PrintProvider(AI.ILlmProvider provider, bool available, IReadOnlyList<AI.LlmModelInfo> models, bool needsModel = false)
    {
        Console.Write($"  {provider.DisplayName,-30} ");
        WriteColored(
            available ? ConsoleColor.Green : needsModel ? ConsoleColor.Yellow : ConsoleColor.DarkGray,
            Strings.Get(available ? "Cli.Ai.Status.Available" : needsModel ? "Cli.Ai.Status.NeedsModel" : "Cli.Ai.Status.NotAvailable"));
        foreach (var m in models.Take(30))
        {
            Console.WriteLine($"      {Safe(m.Id)}{(m.SizeBytes is { } s ? "  " + AiCommands.Gb(s) : string.Empty)}");
        }
    }

    /// <summary>Demande une confirmation (o/N). Sans terminal interactif, la réponse est « non ».</summary>
    public static bool Confirm(string question)
    {
        if (Console.IsInputRedirected)
        {
            return false;
        }

        Console.Write(question + " ");
        var answer = Console.ReadLine()?.Trim();
        return answer is not null && (answer.Equals(Strings.Get("Cli.Yes"), StringComparison.OrdinalIgnoreCase) || answer.Equals("y", StringComparison.OrdinalIgnoreCase) || answer.Equals("yes", StringComparison.OrdinalIgnoreCase) || answer.Equals("o", StringComparison.OrdinalIgnoreCase) || answer.Equals("oui", StringComparison.OrdinalIgnoreCase));
    }

    public static void PrintSummary(ScanSummary summary)
    {
        Console.WriteLine(Strings.Format(
            "Cli.Summary",
            summary.ScanId,
            Strings.ForEnum(summary.Status),
            summary.Files,
            summary.Reused,
            summary.Errors,
            summary.Duration.TotalSeconds.ToString("0.0", CultureInfo.CurrentCulture)));
        if (summary.TokensPerSecond is { } speed)
        {
            Console.WriteLine(Strings.Format("Ai.Speed", speed.ToString("0.0", CultureInfo.CurrentCulture)));
        }

        if (summary.Unknown > 0)
        {
            WriteColored(ConsoleColor.Yellow, Strings.Format("Cli.Lang.UnknownSummary", summary.Unknown));
        }

        if (summary.AiAnalyzed > 0)
        {
            Console.WriteLine(Strings.Format("Cli.Ai.Summary", summary.AiAnalyzed));
        }
    }

    public static void PrintIssues(IReadOnlyList<ScanIssue> issues)
    {
        if (issues.Count == 0)
        {
            return;
        }

        Console.WriteLine();
        WriteColored(ConsoleColor.Yellow, Strings.Format("Cli.Issues.Header", issues.Count));
        foreach (var issue in issues.Take(20))
        {
            var label = Strings.TryGet($"Issue.{issue.Kind}") ?? issue.Kind;
            Console.WriteLine($"  {label} : {Safe(issue.Path)}{(issue.Detail is null ? string.Empty : " (" + Safe(issue.Detail) + ")")}");
        }

        if (issues.Count > 20)
        {
            Console.WriteLine(Strings.Format("Cli.Issues.More", issues.Count - 20));
        }
    }

    public static void PrintHistory(IReadOnlyList<ScanEntity> scans)
    {
        if (scans.Count == 0)
        {
            Console.WriteLine(Strings.Get("Cli.History.Empty"));
            return;
        }

        Console.WriteLine(Strings.Get("Cli.History.Header"));
        foreach (var s in scans)
        {
            var started = s.StartedAtUtc.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);
            Console.WriteLine($"{s.Id,6}  {started,-18} {Strings.ForEnum(s.Status),-10} {s.FileCount,7} {s.ReusedCount,7} {s.FindingCount,8}  {Safe(s.Roots.Replace('\n', ';'))}");
        }
    }

    public static void PrintRules(IEnumerable<IRule> rules, string rulesetVersion)
    {
        Console.WriteLine(Strings.Format("Cli.Rules.Header", rulesetVersion));
        foreach (var group in rules.GroupBy(r => r.Descriptor.Id.Split('-')[1]))
        {
            Console.WriteLine();
            foreach (var rule in group)
            {
                var d = rule.Descriptor;
                Console.Write($"{d.Id,-12} ");
                WriteColored(ColorOf(d.Severity), $"{Strings.ForEnum(d.Severity),-9}", newLine: false);
                Console.WriteLine($" {Strings.ForEnum(d.Category),-12} {d.Title}");
                var langs = d.Languages.Count == 0 ? Strings.Get("Cli.Rules.AllLanguages") : string.Join(", ", d.Languages.Select(Strings.ForEnum));
                var origin = d.Source.StartsWith("builtin:", StringComparison.Ordinal) ? string.Empty : "  · " + Safe(d.Source);
                WriteColored(ConsoleColor.DarkGray, "             " + langs + origin);
            }
        }
    }

    public static void Error(string message) => WriteColored(ConsoleColor.Red, message, error: true);

    public static void Warning(string message) => WriteColored(ConsoleColor.Yellow, message, error: true);

    /// <summary>Remplace les caractères de contrôle (séquences ANSI, retours chariot…) pour qu'un script ne puisse pas piloter le terminal.</summary>
    internal static string Safe(string text)
    {
        StringBuilder? sb = null;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            var bad = char.IsControl(c) && c != '\t' || c is '\u2028' or '\u2029' or '\u202E' or '\u202D' or '\u2066' or '\u2067' or '\u2068' or '\u2069';
            if (bad)
            {
                sb ??= new StringBuilder(text, 0, i, text.Length);
                sb.Append('\uFFFD');
            }
            else
            {
                sb?.Append(c);
            }
        }

        return sb?.ToString() ?? text;
    }

    private static ConsoleColor ColorOf(Severity s) => s switch
    {
        Severity.Critical => ConsoleColor.Magenta,
        Severity.High => ConsoleColor.Red,
        Severity.Medium => ConsoleColor.Yellow,
        Severity.Low => ConsoleColor.Blue,
        _ => ConsoleColor.Gray,
    };

    private static void WriteColored(ConsoleColor color, string text, bool newLine = true, bool error = false)
    {
        var writer = error ? Console.Error : Console.Out;
        var redirected = error ? Console.IsErrorRedirected : Console.IsOutputRedirected;
        if (!redirected)
        {
            Console.ForegroundColor = color;
        }

        if (newLine)
        {
            writer.WriteLine(text);
        }
        else
        {
            writer.Write(text);
        }

        if (!redirected)
        {
            Console.ResetColor();
        }
    }

    public static void PrintDiff(ScanDiff diff)
    {
        Console.WriteLine(Strings.Format("Cli.Diff.Header", diff.Baseline, diff.Current));
        Console.WriteLine(Strings.Format("Cli.Diff.Totals", diff.NewFindings.Count, diff.FixedFindings.Count, diff.Persisting));
        Console.WriteLine(Strings.Format("Cli.Diff.Files", diff.AddedFiles.Count, diff.RemovedFiles.Count, diff.ChangedFiles.Count));
        Print(Strings.Get("Cli.Diff.New"), diff.NewFindings);
        Print(Strings.Get("Cli.Diff.Fixed"), diff.FixedFindings);

        static void Print(string title, IReadOnlyList<LocatedFinding> items)
        {
            if (items.Count == 0)
            {
                return;
            }

            Console.WriteLine();
            Console.WriteLine(title);
            foreach (var i in items)
            {
                var sev = Enum.TryParse<Severity>(i.Finding.Severity, out var s) ? Strings.ForEnum(s) : i.Finding.Severity;
                Console.WriteLine($"  [{sev,-9}] {Safe(i.Path)}:{i.Finding.Line}  {i.Finding.RuleId}  {Safe(i.Finding.Title)}");
            }
        }
    }
}

/// <summary>Affiche l'avancement sur une ligne (stderr), au plus 10 fois par seconde.</summary>
internal sealed class ConsoleProgress : IProgress<ScanProgress>, IDisposable
{
    private readonly Lock _lock = new();
    private long _lastTicks;
    private bool _written;

    public void Report(ScanProgress value)
    {
        if (Console.IsErrorRedirected)
        {
            return;
        }

        var now = Environment.TickCount64;
        lock (_lock)
        {
            if (now - _lastTicks < 100 && value.AiCurrent is null)
            {
                return;
            }

            _lastTicks = now;
            var line = value.AiCurrent is { } current
                ? Strings.Format("Cli.Ai.Progress", value.AiAnalyzed, ConsoleOutput.Safe(Path.GetFileName(current)))
                : Strings.Format("Cli.Progress", value.Files, value.Reused, value.Findings);
            var width = Math.Max(20, SafeWidth() - 1);
            Console.Error.Write("\r" + (line.Length > width ? line[..width] : line.PadRight(width)));
            _written = true;
        }
    }

    public void Complete()
    {
        lock (_lock)
        {
            if (_written)
            {
                Console.Error.Write("\r" + new string(' ', Math.Max(20, SafeWidth() - 1)) + "\r");
                _written = false;
            }
        }
    }

    public void Dispose() => Complete();

    private static int SafeWidth()
    {
        try
        {
            return Console.WindowWidth > 0 ? Console.WindowWidth : 80;
        }
        catch (IOException)
        {
            return 80;
        }
    }
}
