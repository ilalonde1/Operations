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
/// fee band) on each team member's share of the project's production hours. Periods (Ian 21 Dec, #157883, "keep the
/// whole-job rate"): the projects, the teams and the shares are the last 24 months; each project's billed $/hr is over
/// its whole life. (It was every project since 2020 until 20 Dec, #157824.)
/// Ridge (lambda 8) pulls every estimate toward "no effect" until the evidence says otherwise.
///
/// Evidence (HistoricalEmployeeSummaryLiveTests, live 19 Dec): estimated on 2020-24, it predicts each person's
/// 2025-26 results on 76 NEW projects at rank correlation 0.65, against 0.46 for the plain hours-weighted average;
/// split-half 0.74 on 558 projects. Lambda 8 predicted best of 4, 8 and 16.
/// Run again on 23 Dec (LiveTrustOnTheCurrentGrade) on the rule in use, the last 24 months and jobs with labour before 2019 not rated: it
/// predicts 0.34 on 78 new projects, the plain average 0.43 (20 people); fitted on all years since 2020, 0.55. The period is Ian's ruling.
/// The 80% range uses the ridge posterior variance: residual variance × the diagonal of (XᵀWX + λI)⁻¹.
/// </summary>
public static class ContributionModel
{
    public const double Lambda = 8.0;
    public const double MinTeamHours = 50;
    /// <summary>z for an 80% two-sided range.</summary>
    public const double Z80 = 1.2816;

    /// <summary>D39 (Codex 20 Dec): a job's index enters the fit no lower than this (and no higher than
    /// EmployeePerformanceService.ProjectIndexCap); named so the working shown to people can say so.</summary>
    public const double IndexFloor = 1.0 / 3;

    public static Dictionary<string, ContributionEstimate> Fit(
        IReadOnlyDictionary<string, HistoricalProjectRow> projects,
        IReadOnlyList<EmployeeProjectHours> hours,
        IReadOnlyDictionary<string, double> bandMedians)
    {
        // D28 (Codex 20 Dec; Ian 20 Dec #157824, settled 21 Dec #157883): which jobs count and each person's hours and
        // share are the review period's (the last ReviewWindowMonths); it used to use all hours back to 2020. The job's
        // own result (ProjectIndex, below) stays its billed $/hr over its whole life.
        // D30: everyone who worked the job is in its team, current staff or not, so each share is the real share.
        // D31 (third review, 23 Dec): every row, so a correction booked under a person's other ID is netted in the sum per person,
        // and only then is a person kept (the > 0 below). The rows were filtered first, which dropped the correction.
        var teams = hours
            .Where(h => h.RecentEngHrs + h.RecentDraftHrs != 0 && projects.ContainsKey(h.Wbs1))
            .GroupBy(h => h.Wbs1, StringComparer.OrdinalIgnoreCase)
            .Select(g => (P: projects[g.Key], Team: g.GroupBy(h => h.EmployeeId, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(x => x.Key, x => x.Sum(h => h.RecentEngHrs + h.RecentDraftHrs), StringComparer.OrdinalIgnoreCase)))
            .Select(t => (t.P, Team: t.Team.Where(kv => kv.Value > 0).ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.OrdinalIgnoreCase)))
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
            var w = Math.Min(total, 1000) / 1000.0;
            var y = Math.Log(Math.Clamp(EmployeePerformanceService.ProjectIndex(t.P, bandMedians)!.Value, IndexFloor, EmployeePerformanceService.ProjectIndexCap));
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
        for (var i = 0; i < n; i++) { m[i, i] += Lambda; m[i, n + i] = 1; }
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
}
