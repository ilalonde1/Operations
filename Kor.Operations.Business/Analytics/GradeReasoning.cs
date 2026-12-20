#nullable enable
using System.Globalization;
using System.Text;

namespace Kor.Operations.PMTools;

/// <summary>
/// The written reasoning behind one person's grade (row 10365). Ian, 19 Dec: "include the reasoning behind the
/// individual grades ... Like 'This person did xyz well but abc wasn't so strong and brought down the overall'".
/// Every sentence is a measured figure with its effect on the score in points; nothing is a judgement the data
/// does not hold. Where the evidence is thin or the range crosses typical, it says so.
/// </summary>
public static class GradeReasoning
{
    private static readonly CultureInfo Ic = CultureInfo.InvariantCulture;

    /// <summary>Fewest of the person's review-period hours in one fee band for it to be named as a strength or weakness.</summary>
    public const double MinBandHours = 150;
    /// <summary>Fewest hours on one job for it to be named.</summary>
    public const double MinJobHours = 40;

    public static string Write(EmployeeSummaryRow r, double typicalBillable, double typicalValue)
    {
        var name = FirstName(r.EmployeeName);
        if (!r.HasGrade) return $"{name} has no grade here: {r.NoGradeReason}.";

        var role = r.GradeRole.Equals("Engineering", StringComparison.OrdinalIgnoreCase) ? "engineer"
                 : r.GradeRole.Equals("Drafting", StringComparison.OrdinalIgnoreCase) ? "drafter" : r.GradeRole.ToLowerInvariant();
        var aRole = (role.Length > 0 && "aeiou".Contains(role[0]) ? "an " : "a ") + role;
        var billPts = PerformanceScoring.BillableWeight * (r.BillableRateScore - 100);
        var valuePts = PerformanceScoring.EfficiencyWeight * (r.EfficiencyScore - 100);

        var good = new List<(double Pts, string Text)>();
        var weak = new List<(double Pts, string Text)>();
        (billPts >= 0 ? good : weak).Add((billPts,
            $"billable time, {Pct(r.BillablePct)} of available hours against {Pct(typicalBillable)} for the typical {role} ({Points(billPts)})"));
        var valueVs = r.EfficiencyScore - 100;
        var lowVs = typicalValue > 0 ? r.ValueLow / typicalValue * 100 - 100 : 0;
        var highVs = typicalValue > 0 ? r.ValueHigh / typicalValue * 100 - 100 : 0;
        (valuePts >= 0 ? good : weak).Add((valuePts,
            $"value of their work, {Signed(valueVs)} against the typical {role} with teammates accounted for " +
            $"(80% range {Signed(lowVs)} to {Signed(highVs)}; {r.ValueExposure.ToString("N0", Ic)} projects' worth of hours since 2020) ({Points(valuePts)})"));

        // Context, not points: where the review period's work went well or badly (the JOB's result, all of its team's).
        var lines = r.Working.Where(w => w.BandMedianPerHour > 0 && w.ProjectBilledPerHour > 0).ToList();
        var context = new List<string>();
        var byBand = lines.GroupBy(w => w.FeeBand)
            .Select(g => (Band: g.Key, Hours: g.Sum(w => w.Hours), Index: g.Sum(w => w.Hours * w.ProjectIndex) / g.Sum(w => w.Hours)))
            .Where(b => b.Hours >= MinBandHours)
            .OrderByDescending(b => b.Index)
            .ToList();
        if (byBand.Count >= 2 && byBand[0].Index >= 1.05)
            context.Add($"{byBand[0].Band} jobs went well ({byBand[0].Hours.ToString("N0", Ic)} h, billing {Signed(byBand[0].Index * 100 - 100)} against typical for their size)");
        if (byBand.Count >= 2 && byBand[^1].Index <= 0.95)
            context.Add($"{byBand[^1].Band} jobs went less well ({byBand[^1].Hours.ToString("N0", Ic)} h, {Signed(byBand[^1].Index * 100 - 100)})");
        var jobs = lines.Where(w => w.Hours >= MinJobHours).OrderByDescending(w => w.ProjectIndex).ToList();
        if (jobs.Count >= 2 && jobs[0].ProjectIndex >= 1.1)
            context.Add($"best job {jobs[0].Wbs1} {jobs[0].ProjectName} ({jobs[0].Hours.ToString("N0", Ic)} h, {Signed(jobs[0].ProjectIndex * 100 - 100)})");
        if (jobs.Count >= 2 && jobs[^1].ProjectIndex <= 0.9)
            context.Add($"weakest job {jobs[^1].Wbs1} {jobs[^1].ProjectName} ({jobs[^1].Hours.ToString("N0", Ic)} h, {Signed(jobs[^1].ProjectIndex * 100 - 100)})");

        var sb = new StringBuilder();
        sb.Append(Ic, $"{name}: {r.ProductivityScore:N0} ({r.ProductivityGrade}), {r.Band.ToLowerInvariant()} for {aRole} (80% range {r.ScoreLow:N0}–{r.ScoreHigh:N0}; typical = {PerformanceScoring.TypicalScore:0}, the median graded {role} on each measure).");
        if (good.Count > 0) sb.Append(" Did well on ").Append(string.Join("; and ", good.Select(g => g.Text))).Append('.');
        if (weak.Count > 0)
        {
            var dragged = -weak.Sum(w => w.Pts);
            sb.Append(good.Count > 0 ? " Not as strong on " : " Weaker on ").Append(string.Join("; and ", weak.Select(w => w.Text)));
            sb.Append(dragged >= 0.5 ? $", which brought the overall down by {dragged.ToString("N0", Ic)} point{(Math.Round(dragged) == 1 ? "" : "s")}." : ".");
        }
        if (context.Count > 0)
            sb.Append(" On the jobs themselves (the whole team's result, last ").Append(EmployeePerformanceService.ReviewWindowMonths.ToString(Ic))
              .Append(" months): ").Append(string.Join("; ", context)).Append('.');
        if (r.Band == "Typical" && Math.Abs(r.ProductivityScore - 75) >= 5)
            sb.Append(" The range crosses typical, so the data cannot yet say this person is clearly above or below it.");
        if (r.ValueExposure < 10)
            sb.Append(Ic, $" Thin evidence: {r.ValueExposure:N0} projects' worth of hours since 2020, so the value figure leans toward typical.");
        return sb.ToString();
    }

    /// <summary>A part this far from typical (100), in either direction, is named as more or less in the synopsis; closer is
    /// "about". <see cref="Write"/> sorts by sign alone and gives the points, so a part at 101 can read "about" in the bold
    /// line and "did well on ... (+0 pts)" below it: the line rounds, the text is exact.</summary>
    public const double SynopsisMargin = 3;
    /// <summary>A "Typical" score at least this far from 75 is called above or below "on the estimate"; the same 5 points at
    /// which <see cref="Write"/> already says "the range crosses typical".</summary>
    public const double LeanPoints = 5;

    /// <summary>
    /// One plain line for the top of the explanation (Ian, 19 Dec: "add a succinct synopsis - even one line in bold that
    /// states that at the top of the explanation"). Band and score, then where the person stands on each of the two
    /// measures in words. It says nothing the explanation below it does not show with figures.
    /// </summary>
    public static string Synopsis(EmployeeSummaryRow r)
    {
        if (!r.HasGrade) return $"No grade: {r.NoGradeReason}.";
        var role = r.GradeRole.Equals("Engineering", StringComparison.OrdinalIgnoreCase) ? "engineer"
                 : r.GradeRole.Equals("Drafting", StringComparison.OrdinalIgnoreCase) ? "drafter" : r.GradeRole.ToLowerInvariant();
        var b = Side(r.BillableRateScore - 100);
        var v = Side(r.EfficiencyScore - 100);
        var time = b > 0 ? $"more time on projects than the typical {role}"
                 : b < 0 ? $"less time on projects than the typical {role}"
                 : $"about as much project time as the typical {role}";
        var value = v > 0 ? "jobs that earn more per hour than typical"
                  : v < 0 ? "jobs that earn less per hour than typical"
                  : "jobs that earn about the typical rate per hour";
        // The band says Above or Below only when the whole range is on that side; a score well off 75 whose range still
        // reaches 75 says so, rather than a bare "Typical (87)" that reads as a contradiction.
        var score = r.ProductivityScore.ToString("N0", Ic);
        var head = r.Band == "Typical" && r.ProductivityScore >= PerformanceScoring.TypicalScore + LeanPoints
                ? $"Above typical on the estimate ({score}), but the range still reaches typical"
            : r.Band == "Typical" && r.ProductivityScore <= PerformanceScoring.TypicalScore - LeanPoints
                ? $"Below typical on the estimate ({score}), but the range still reaches typical"
            : $"{r.Band} ({score})";
        // "but" only when the two point opposite ways; "about typical" is not a direction (review 5735).
        var line = $"{head}: {time}, {(b * v < 0 ? "but" : "and")} {value}.";
        if (r.ValueExposure < 10) line += " Thin evidence.";
        return line;
    }

    private static int Side(double vsTypical) => vsTypical >= SynopsisMargin ? 1 : vsTypical <= -SynopsisMargin ? -1 : 0;

    private static string FirstName(string n) => string.IsNullOrWhiteSpace(n) ? "This person" : n.Trim().Split(' ')[0];
    private static string Pct(double x) => x.ToString("0%", Ic);
    private static string Signed(double pct) => (pct >= 0 ? "+" : "−") + Math.Abs(pct).ToString("0", Ic) + "%";
    private static string Points(double pts) => (pts >= 0 ? "+" : "−") + Math.Abs(pts).ToString("N0", Ic) + " pts";
}
