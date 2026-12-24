#nullable enable
namespace Kor.Operations.PMTools;

/// <summary>One person's estimated effect on how well their jobs bill, teammates held constant.</summary>
/// <param name="Effect">Multiplier on billed $/hr vs the typical for the job's fee size when this person does the
/// whole job (1.00 = no effect; 1.05 = jobs bill 5% better per hour of theirs).</param>
/// <param name="Low">Lower end of the 80% range.</param>
/// <param name="High">Upper end of the 80% range.</param>
/// <param name="Exposure">Projects' worth of evidence: the sum of their shares of each project's hours.</param>
/// <param name="Projects">Projects they have production hours on in the model.</param>
public sealed record ContributionEstimate(double Effect, double Low, double High, double Exposure, int Projects);

/// <summary>
/// Row 10365 (Ian 19 Dec: "There must be a way for you to derive that"; "MIT guidance"). Fixed-fee work is billed by
/// project, never by person (record #157020), so a person's own contribution is estimated across the projects and
/// changing teams: a ridge regression ("adjusted plus-minus") of each project's ln(billed $/hr ÷ typical $/hr for its
/// fee band) on each team member's share of the project's production hours. Ridge (lambda 8) pulls every estimate toward
/// "no effect" until the evidence says otherwise.
///
/// Periods (Ian 23 Dec, "switch", #160720): every job worked on since 2020, a job's WEIGHT halving for every
/// <see cref="HalfLifeMonths"/> months of its age. Only the weight: hours, shares, the 50-hour minimum, the 1,000-hour cap and
/// the evidence count in full. A job's age is the hours-weighted age of its team's time, in whole quarters of 3 months back from
/// the latest quarter in the data. Each project's billed $/hr is over its whole life (Ian 21 Dec, #157883). From 20 to 23 Dec it
/// was the last 24 months, every job equal (#157824).
///
/// Evidence: LiveGradingMethodStudy, 23 Dec, six ways on four cuts, 20 people
/// (docs/fin-review-evidence/grading-method-study-2026-12-23.txt). This way agreed with people's results on new jobs at 0.67 on
/// average, the rule before it at 0.60, the plain average at 0.59. A lean, not a proof: the 95% range of every difference
/// includes none. On all years, lambda 4, 8 and 16 could not be told apart.
/// The 80% range uses the ridge posterior variance: residual variance × the diagonal of (XᵀWX + λI)⁻¹.
/// </summary>
public static class ContributionModel
{
    public const double Lambda = 8.0;
    public const double MinTeamHours = 50;
    /// <summary>A job's weight in the fit halves for every so many months of its age (#160720).</summary>
    public const double HalfLifeMonths = 24;
    /// <summary>z for an 80% two-sided range.</summary>
    public const double Z80 = 1.2816;

    /// <summary>D39 (Codex 20 Dec): a job's index enters the fit no lower than this (and no higher than
    /// EmployeePerformanceService.ProjectIndexCap); named so the working shown to people can say so.</summary>
    public const double IndexFloor = 1.0 / 3;

    /// <param name="dated">Everyone's hours by quarter since 2020 (EmployeeAnalyticsService.LoadQuarterlyEmployeeHoursSync), current staff or not.</param>
    /// <param name="personOf">Deltek ID to person, where an earlier ID is counted with a current one; an ID not in it is its own person.</param>
    /// <param name="halfLifeMonths">For the study of other ways only (infinity = no decay); the grade never gives it.</param>
    /// <param name="lambda">For the study only.</param>
    /// <param name="lnResult">For the study only: a made-up result per job in place of the job's own.</param>
    public static Dictionary<string, ContributionEstimate> Fit(
        IReadOnlyDictionary<string, HistoricalProjectRow> projects,
        IReadOnlyList<QuarterlyEmployeeHours> dated,
        IReadOnlyDictionary<string, string> personOf,
        IReadOnlyDictionary<string, double> bandMedians,
        double halfLifeMonths = HalfLifeMonths, double lambda = Lambda, Func<string, double>? lnResult = null)
    {
        var latest = dated.Count > 0 ? dated.Max(QuarterIndex) : 0;
        // D30: everyone who worked the job is in its team, current staff or not, so each share is the real share.
        // D31 (third review, 23 Dec): every row, so a correction booked under a person's other ID is netted in the sum per person,
        // and only then is a person kept (the > 0 below). The rows were filtered first, which dropped the correction.
        var teams = dated
            .Where(h => h.EngHrs + h.DraftHrs != 0 && projects.ContainsKey(h.Wbs1))
            .GroupBy(h => h.Wbs1, StringComparer.OrdinalIgnoreCase)
            .Select(g => (P: projects[g.Key], Age: AgeMonths(g, latest),
                Team: g.GroupBy(h => personOf.TryGetValue(h.EmployeeId, out var person) ? person : h.EmployeeId, StringComparer.OrdinalIgnoreCase)
                    .Select(x => (Id: x.Key, Hours: x.Sum(h => h.EngHrs + h.DraftHrs))).Where(x => x.Hours > 0)
                    .ToDictionary(x => x.Id, x => x.Hours, StringComparer.OrdinalIgnoreCase)))
            .Where(t => t.Team.Values.Sum() >= MinTeamHours && t.P.FeeBilledWithUnposted > 0
                && EmployeePerformanceService.ProjectIndex(t.P, bandMedians).HasValue)
            .ToList();
        var people = teams.SelectMany(t => t.Team.Keys).Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
        var n = people.Count;
        var result = new Dictionary<string, ContributionEstimate>(StringComparer.OrdinalIgnoreCase);
        if (n == 0) return result;
        var idx = people.Select((p, i) => (p, i)).ToDictionary(x => x.p, x => x.i, StringComparer.OrdinalIgnoreCase);

        // Normal equations (XᵀWX + λI) β = XᵀWy, built as an augmented matrix [A | I | b] for one Gauss-Jordan pass
        // that gives both β and A⁻¹ (for the range).
        var m = new double[n, 2 * n + 1];
        var exposure = new double[n];
        var projectCount = new int[n];
        var rowsForResidual = new List<(double W, double Y, (int I, double S)[] X)>();
        foreach (var t in teams)
        {
            var total = t.Team.Values.Sum();
            var w = Math.Min(total, 1000) / 1000.0 * Math.Pow(0.5, t.Age / halfLifeMonths);
            var y = lnResult?.Invoke(t.P.Wbs1) ?? Math.Log(Math.Clamp(EmployeePerformanceService.ProjectIndex(t.P, bandMedians)!.Value, IndexFloor, EmployeePerformanceService.ProjectIndexCap));
            var x = t.Team.Select(kv => (I: idx[kv.Key], S: kv.Value / total)).ToArray();
            rowsForResidual.Add((w, y, x));
            foreach (var (i, si) in x)
            {
                exposure[i] += si;
                projectCount[i]++;
                m[i, 2 * n] += w * si * y;
                foreach (var (j, sj) in x) m[i, j] += w * si * sj;
            }
        }
        for (var i = 0; i < n; i++) { m[i, i] += lambda; m[i, n + i] = 1; }
        for (var c = 0; c < n; c++)
        {
            var piv = m[c, c];
            for (var k = 0; k <= 2 * n; k++) m[c, k] /= piv;
            for (var r = 0; r < n; r++)
            {
                if (r == c || m[r, c] == 0) continue;
                var f = m[r, c];
                for (var k = 0; k <= 2 * n; k++) m[r, k] -= f * m[c, k];
            }
        }
        var beta = new double[n];
        for (var i = 0; i < n; i++) beta[i] = m[i, 2 * n];

        // Residual variance (weighted).
        double sw = 0, swr2 = 0;
        foreach (var (w, y, x) in rowsForResidual)
        {
            var fit = x.Sum(e => beta[e.I] * e.S);
            sw += w;
            swr2 += w * (y - fit) * (y - fit);
        }
        var sigma2 = sw > 0 ? swr2 / sw : 0;

        for (var i = 0; i < n; i++)
        {
            var se = Math.Sqrt(Math.Max(0, sigma2 * m[i, n + i]));
            result[people[i]] = new ContributionEstimate(
                Math.Exp(beta[i]), Math.Exp(beta[i] - Z80 * se), Math.Exp(beta[i] + Z80 * se), exposure[i], projectCount[i]);
        }
        return result;
    }

    private static int QuarterIndex(QuarterlyEmployeeHours h) => h.Year * 4 + h.Quarter;

    /// <summary>The hours-weighted age of a job's time in months: whole quarters of 3 months back from the latest quarter in the
    /// data, over the hours above zero (a correction has no age of its own).</summary>
    private static double AgeMonths(IEnumerable<QuarterlyEmployeeHours> job, int latest)
    {
        double hours = 0, months = 0;
        foreach (var h in job)
        {
            var worked = h.EngHrs + h.DraftHrs;
            if (worked <= 0) continue;
            hours += worked;
            months += worked * 3 * (latest - QuarterIndex(h));
        }
        return hours > 0 ? months / hours : 0;
    }
}
