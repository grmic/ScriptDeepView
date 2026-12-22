using ScriptDeepView.Core.Model;
using ScriptDeepView.Storage.Entities;

namespace ScriptDeepView.Application.Reporting;

/// <summary>Constat pris en compte dans le score. Les faux positifs et les règles ignorées n'en font pas partie.</summary>
/// <param name="Confirmed">L'utilisateur a marqué le constat « positif ».</param>
/// <param name="FromAi">Constat proposé par l'IA.</param>
public readonly record struct RiskInput(Severity Severity, bool Confirmed, bool FromAi);

/// <summary>
/// Score de risque d'un script, de 0 à 100, pour savoir par où commencer. La gravité la plus haute fixe la tranche
/// (critique 75 à 100, élevée 50 à 74, moyenne 25 à 49, faible 10 à 24, info 1 à 9) ; les autres constats font monter le score dans
/// cette tranche, sans jamais en sortir : beaucoup de constats mineurs ne passent pas devant un constat grave.
/// <para>
/// Un constat confirmé par l'utilisateur compte double. Un constat de l'IA compte un cran de gravité en dessous tant que
/// l'utilisateur ne l'a pas confirmé. L'avis de l'IA sur une règle ne change rien : un script piégé ne peut pas faire baisser son score.
/// </para>
/// </summary>
public readonly record struct RiskScore(int Value, Severity? Level)
{
    /// <summary>Nombre de constats de même gravité qui font monter le score à la moitié de sa tranche.</summary>
    private const double HalfWay = 4;

    public static RiskScore Compute(IEnumerable<RiskInput> findings)
    {
        ArgumentNullException.ThrowIfNull(findings);
        var items = findings.Select(f => (Severity: Effective(f), f.Confirmed)).ToList();
        if (items.Count == 0)
        {
            return new RiskScore(0, null);
        }

        var top = items.Max(f => f.Severity);
        // Chaque cran de gravité en dessous compte quatre fois moins ; le premier constat est déjà dans le bas de la tranche.
        var extra = items.Sum(f => (f.Confirmed ? 2 : 1) * Math.Pow(0.25, top - f.Severity)) - 1;
        var (low, high) = Band(top);
        return new RiskScore(low + (int)Math.Round((high - low) * extra / (extra + HalfWay)), top);
    }

    /// <summary>Score d'un fichier de rapport, avec les avis de l'utilisateur.</summary>
    public static RiskScore Compute(FileReport file)
    {
        ArgumentNullException.ThrowIfNull(file);
        return Compute(
        [
            .. file.Findings
                .Where(f => f.ExclusionReason is null && !ReportFilter.IsFalsePositive(f.UserStatus))
                .Select(f => new RiskInput(Enum.Parse<Severity>(f.Severity), f.UserStatus == nameof(FindingStatus.Positive), FromAi: false)),
            .. (file.Ai?.Findings ?? [])
                .Where(f => !ReportFilter.IsFalsePositive(f.UserStatus))
                .Select(f => new RiskInput(Enum.Parse<Severity>(f.Severity), f.UserStatus == nameof(FindingStatus.Positive), FromAi: true)),
        ]);
    }

    private static Severity Effective(RiskInput f) => f is { FromAi: true, Confirmed: false, Severity: > Severity.Info } ? f.Severity - 1 : f.Severity;

    private static (int Low, int High) Band(Severity severity) => severity switch
    {
        Severity.Critical => (75, 100),
        Severity.High => (50, 74),
        Severity.Medium => (25, 49),
        Severity.Low => (10, 24),
        _ => (1, 9),
    };
}
