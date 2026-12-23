using ScriptDeepView.AI.Analysis;
using ScriptDeepView.Analyzers;
using ScriptDeepView.Core.Analysis;
using ScriptDeepView.Core.Model;

namespace ScriptDeepView.Application;

/// <summary>Correction proposée par le modèle. Le fichier n'est jamais modifié : l'utilisateur copie ce qu'il veut garder.</summary>
/// <param name="Block">Passage d'origine, secrets masqués.</param>
/// <param name="Code">Passage corrigé.</param>
public sealed record FixProposal(FixBlock Block, string Code, string Explanation, string Model)
{
    /// <summary>Le modèle a rendu le passage tel quel.</summary>
    public bool IsUnchanged => string.Equals(Normalize(Block.Text), Normalize(Code), StringComparison.Ordinal);

    /// <summary>Le passage contient un secret masqué : il faut remettre la vraie valeur, ou mieux, la lire ailleurs.</summary>
    public bool HasMaskedSecret => HasMask(Code) || HasMask(Block.Text);

    private static bool HasMask(string text) => text.Contains("****", StringComparison.Ordinal) || text.Contains(SecretRedactor.Mask, StringComparison.Ordinal);

    private static string Normalize(string text) => string.Join('\n', FixPromptBuilder.SplitLines(text).Select(l => l.TrimEnd())).Trim('\n');
}

/// <summary>Résultat des règles statiques sur le passage corrigé.</summary>
/// <param name="Resolved">La règle ne signale plus le passage ; <c>null</c> si cela ne peut pas être contrôlé (constat de l'IA, secret masqué).</param>
/// <param name="NewRules">Règles qui signalent le passage corrigé et pas l'original.</param>
/// <param name="MissingImports">Modules utilisés par le passage corrigé et absents du script.</param>
/// <param name="UnverifiedDownload">Le passage corrigé exécute un fichier téléchargé sans le vérifier.</param>
public sealed record FixCheck(bool? Resolved, IReadOnlyList<string> NewRules, IReadOnlyList<string> MissingImports, bool UnverifiedDownload);

/// <summary>Raison de redemander une correction, de la moins gênante à la plus gênante.</summary>
public enum FixProblem
{
    None,
    UnverifiedDownload,
    NewFindings,
    NotResolved,
    Unchanged,
}

/// <summary>
/// Contrôle une correction avec les règles statiques, sans rien exécuter : le script est analysé avant et après le remplacement du
/// passage. Cela ne prouve pas que le code corrigé fonctionne.
/// </summary>
public static class FixVerifier
{
    /// <summary>Exemple de code à donner au modèle pour cette règle, s'il y en a un.</summary>
    public static string? Example(string ruleId) => FixSafety.Example(ruleId);

    /// <summary>Principal défaut de la proposition. Un import manquant n'en est pas un : il suffit de le signaler.</summary>
    public static FixProblem Problem(FixProposal proposal, FixCheck check)
    {
        ArgumentNullException.ThrowIfNull(proposal);
        ArgumentNullException.ThrowIfNull(check);
        return proposal.IsUnchanged ? FixProblem.Unchanged
            : check.Resolved == false ? FixProblem.NotResolved
            : check.NewRules.Count > 0 ? FixProblem.NewFindings
            : check.UnverifiedDownload ? FixProblem.UnverifiedDownload
            : FixProblem.None;
    }

    public static FixCheck Check(StaticAnalyzer analyzer, string content, FixProposal proposal, ScriptLanguage language, string ruleId)
    {
        ArgumentNullException.ThrowIfNull(analyzer);
        ArgumentNullException.ThrowIfNull(proposal);
        var lines = FixPromptBuilder.SplitLines(content);
        var code = FixPromptBuilder.SplitLines(proposal.Code);
        var (start, end) = (proposal.Block.StartLine, proposal.Block.EndLine);
        var skipped = new List<SkippedCheck>();
        var original = string.Join('\n', lines);
        var corrected = string.Join('\n', [.. lines[..(start - 1)], .. code, .. lines[end..]]);
        var before = RulesIn(original, start, end);
        var after = RulesIn(corrected, start, start + code.Length - 1);
        return new FixCheck(
            before.Contains(ruleId) && skipped.Count == 0 ? !after.Contains(ruleId) : null,
            [.. after.Except(before, StringComparer.Ordinal).Order(StringComparer.Ordinal)],
            FixSafety.MissingImports(original, corrected, language),
            FixSafety.RunsUnverifiedDownload(original, proposal.Code, language, ruleId));

        HashSet<string> RulesIn(string text, int from, int to) =>
        [
            .. analyzer.Analyze(new ScriptSource("correction", text, language), skipped)
                .Where(f => f.Line >= from && f.Line <= to)
                .Select(f => f.RuleId),
        ];
    }
}

/// <summary>Nature d'une ligne dans la comparaison avant / après.</summary>
public enum DiffKind
{
    Same,
    Changed,
    Removed,
    Added,
}

/// <summary>Ligne de la comparaison côte à côte ; un côté est <c>null</c> quand la ligne n'existe que de l'autre.</summary>
public sealed record DiffLine(DiffKind Kind, int? BeforeNumber, string? Before, int? AfterNumber, string? After);

/// <summary>Comparaison ligne à ligne de deux textes courts (plus longue sous-suite commune).</summary>
public static class SideBySideDiff
{
    public static IReadOnlyList<DiffLine> Compare(string before, string after, int firstLine = 1)
    {
        var a = FixPromptBuilder.SplitLines(before);
        var b = FixPromptBuilder.SplitLines(after);
        var common = new int[a.Length + 1, b.Length + 1];
        for (var i = a.Length - 1; i >= 0; i--)
        {
            for (var j = b.Length - 1; j >= 0; j--)
            {
                common[i, j] = Same(a[i], b[j]) ? common[i + 1, j + 1] + 1 : Math.Max(common[i + 1, j], common[i, j + 1]);
            }
        }

        var result = new List<DiffLine>();
        var removed = new Queue<int>();
        var added = new Queue<int>();
        int x = 0, y = 0;
        while (x < a.Length || y < b.Length)
        {
            if (x < a.Length && y < b.Length && Same(a[x], b[y]))
            {
                Flush();
                result.Add(new DiffLine(DiffKind.Same, firstLine + x, a[x], firstLine + y, b[y]));
                x++;
                y++;
            }
            else if (y >= b.Length || (x < a.Length && common[x + 1, y] >= common[x, y + 1]))
            {
                removed.Enqueue(x++);
            }
            else
            {
                added.Enqueue(y++);
            }
        }

        Flush();
        return result;

        // Les lignes retirées et ajoutées au même endroit sont mises face à face.
        void Flush()
        {
            while (removed.Count > 0 || added.Count > 0)
            {
                int? r = removed.TryDequeue(out var i) ? i : null;
                int? n = added.TryDequeue(out var j) ? j : null;
                result.Add(new DiffLine(
                    r is null ? DiffKind.Added : n is null ? DiffKind.Removed : DiffKind.Changed,
                    firstLine + r,
                    r is null ? null : a[r.Value],
                    firstLine + n,
                    n is null ? null : b[n.Value]));
            }
        }
    }

    private static bool Same(string a, string b) => string.Equals(a.TrimEnd(), b.TrimEnd(), StringComparison.Ordinal);
}
