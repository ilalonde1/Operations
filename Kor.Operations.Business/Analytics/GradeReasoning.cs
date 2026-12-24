#nullable enable
using System.Globalization;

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

    /// <summary>How a part begins that shows as 0.0 points (row 10571, item 3), or whose own difference from typical shows as 0% (24 Dec 2026: with the
    /// spread doubled, a value "the same as the typical engineer" was −0.1 points and read "Weaker on value of their work").</summary>
    private const string AboutTypicalOn = "About typical on ";

    public static string Write(EmployeeSummaryRow r, double typicalBillable, double typicalValue)
    {
        var name = FirstName(r.EmployeeName);
        if (!r.HasGrade) return $"{name} has no grade here: {r.NoGradeReason}.";

        var role = r.GradeRole.Equals("Engineering", StringComparison.OrdinalIgnoreCase) ? "engineer"
                 : r.GradeRole.Equals("Drafting", StringComparison.OrdinalIgnoreCase) ? "drafter" : r.GradeRole.ToLowerInvariant();
        var aRole = (role.Length > 0 && "aeiou".Contains(role[0]) ? "an " : "a ") + role;
        var billPts = PerformanceScoring.BillableWeight * PerformanceScoring.Spread * (r.BillableRateScore - 100);
        var valuePts = PerformanceScoring.EfficiencyWeight * PerformanceScoring.Spread * (r.EfficiencyScore - 100);

        var good = new List<(double Pts, bool Same, string Text)>();
        var weak = new List<(double Pts, bool Same, string Text)>();
        (billPts >= 0 ? good : weak).Add((billPts, RoundsToZero(r.BillableRateScore - 100),
            $"billable time: {Pct(r.BillablePct)} of available hours, typical {role} {Pct(typicalBillable)} ({Points(billPts)})"));
        var valueVs = r.EfficiencyScore - 100;
        var lowVs = typicalValue > 0 ? r.ValueLow / typicalValue * 100 - 100 : 0;
        var highVs = typicalValue > 0 ? r.ValueHigh / typicalValue * 100 - 100 : 0;
        (valuePts >= 0 ? good : weak).Add((valuePts, RoundsToZero(valueVs),
            $"value of their work, their estimated effect on what jobs bill per hour: {(RoundsToZero(valueVs) ? "the same as" : Signed(valueVs) + " against")} the typical {role}, teammates accounted for " +
            $"(likely {Signed(lowVs)} to {Signed(highVs)}; {r.ValueExposure.ToString("N0", Ic)} projects' worth of hours since 2020) ({Points(valuePts)})"));

        // Context, not points: where the review period's work went well or badly (the JOB's result, all of its team's).
        var (byBand, jobs) = BandsAndJobs(r);
        var context = new List<string>();
        if (byBand.Count >= 2 && byBand[0].Index >= 1.05)
            context.Add($"{byBand[0].Band} jobs went well ({byBand[0].Hours.ToString("N0", Ic)} h, billing {Signed(byBand[0].Index * 100 - 100)} against typical for their size)");
        if (byBand.Count >= 2 && byBand[^1].Index <= 0.95)
            context.Add($"{byBand[^1].Band} jobs went less well ({byBand[^1].Hours.ToString("N0", Ic)} h, {Signed(byBand[^1].Index * 100 - 100)})");
        if (jobs.Count >= 2 && jobs[0].ProjectIndex >= 1.1)
            context.Add($"best job {jobs[0].Wbs1} {jobs[0].ProjectName} ({jobs[0].Hours.ToString("N0", Ic)} h, {Signed(jobs[0].ProjectIndex * 100 - 100)})");
        if (jobs.Count >= 2 && jobs[^1].ProjectIndex <= 0.9)
            context.Add($"weakest job {jobs[^1].Wbs1} {jobs[^1].ProjectName} ({jobs[^1].Hours.ToString("N0", Ic)} h, {Signed(jobs[^1].ProjectIndex * 100 - 100)})");

        // One point per line, as bullets (Ian 19 Dec, on the paragraph: "make this more readable - maybe some bullet points?").
        var bullets = new List<string>
        {
            $"Score {r.ProductivityScore.ToString("N0", Ic)} ({r.ProductivityGrade}), {r.Band.ToLowerInvariant()} for {aRole}; likely range {r.ScoreLow.ToString("N0", Ic)}–{r.ScoreHigh.ToString("N0", Ic)}. " +
            $"Typical = {PerformanceScoring.TypicalScore:0}, the median graded {role} on each measure.",
        };
        // Row 10571, item 3: a part that shows as 0.0 points is neither strong nor weak; it read "Did well on ... (+0.0 pts)".
        foreach (var g in good) bullets.Add((g.Same || Shown(g.Pts) == 0 ? AboutTypicalOn : "Did well on ") + g.Text + ".");
        foreach (var w in weak)
            bullets.Add((w.Same || Shown(w.Pts) == 0 ? AboutTypicalOn : good.Count > 0 ? "Not as strong on " : "Weaker on ") + w.Text + ".");
        // Round 3, Q2 (21 Dec 2026): the sum uses EVERY point shown, the strong and the weak, each as shown (one decimal, as in
        // the equation on the same panel). It summed the weak points only, rounded to whole points: "+3 pts", "−3 pts", then
        // "brought the overall down by 3 points" at a score of 76 against a typical 75.
        var shown = good.Concat(weak).Sum(p => Shown(p.Pts));
        var unheld = PerformanceScoring.UnclampedFromParts(r.BillableRateScore, r.EfficiencyScore);
        bullets.Add($"Together the points shown come to {PointsNumber(shown)} on the typical {PerformanceScoring.TypicalScore:0}: a score of {r.ProductivityScore.ToString("N0", Ic)}"
            + (unheld < 0 || unheld > 100 ? " (held within 0 to 100)." : "."));
        if (context.Count > 0)
            bullets.Add($"The jobs themselves (the whole team's result over each job's life, on jobs with {EmployeePerformanceService.BandMedianMinHours.ToString("0", Ic)} or more production hours, the ones the typical rate is taken from; hours are this person's in the last {EmployeePerformanceService.ReviewWindowMonths.ToString(Ic)} months): " + string.Join("; ", context) + ".");
        if (r.Band == "Typical" && Math.Abs(r.ProductivityScore - 75) >= 5)
            bullets.Add("The likely range crosses typical, so the data cannot yet say this person is clearly above or below it.");
        if (r.ValueExposure < 10)
            bullets.Add($"Thin evidence: {r.ValueExposure.ToString("N0", Ic)} projects' worth of hours since 2020, so the value figure leans toward typical.");

        return string.Join("\n", bullets.Select(b => "• " + b));
    }

    /// <summary>The person's actions to improve as bullet lines, shown in their own box under a bold heading (Ian 19 Dec:
    /// "the things to improve should have a bold heading - they're actionable steps to improve"). Empty with no grade.</summary>
    public static string WriteActions(EmployeeSummaryRow r, double typicalBillable)
    {
        if (!r.HasGrade) return "";
        var (byBand, jobs) = BandsAndJobs(r);
        return string.Join("\n", Improvements(r, typicalBillable, byBand, jobs).Select(b => "• " + b));
    }

    /// <summary>The review period's work by fee band (bands with <see cref="MinBandHours"/>+ hours, best first) and by job
    /// (<see cref="MinJobHours"/>+ hours, best first): each the JOB's result, the whole team's.</summary>
    private static (List<(string Band, double Hours, double Index)> ByBand, List<GradeWorkingLine> Jobs) BandsAndJobs(EmployeeSummaryRow r)
    {
        // P9: like with like. The typical rate is the median of the jobs that pass InTypicalPool, so only those are compared with it.
        var lines = r.WorkedLines.Where(w => w.BandMedianPerHour > 0 && w.ProjectBilledPerHour > 0 && w.InTypicalPool).ToList();
        var byBand = lines.GroupBy(w => w.FeeBand)
            .Select(g => (Band: g.Key, Hours: g.Sum(w => w.Hours), Index: g.Sum(w => w.Hours * w.ProjectIndex) / g.Sum(w => w.Hours)))
            .Where(b => b.Hours >= MinBandHours)
            .OrderByDescending(b => b.Index)
            .ToList();
        var jobs = lines.Where(w => w.Hours >= MinJobHours).OrderByDescending(w => w.ProjectIndex).ToList();
        return (byBand, jobs);
    }

    /// <summary>
    /// Specific points for improvement, each from the person's own figures (Ian 19 Dec: "I'm gonna get a lot of moaning
    /// about this - though I think it's accurate. Can we add some bullet points for improvement - specific?"). How many
    /// project hours a month close the billable gap and where the non-billable time went; which job size and which job
    /// pulled the value down; points are "about" because the typical moves when anyone's figures do.
    /// </summary>
    public static List<string> Improvements(EmployeeSummaryRow r, double typicalBillable,
        IReadOnlyList<(string Band, double Hours, double Index)> byBand,
        IReadOnlyList<GradeWorkingLine> jobs)
    {
        var list = new List<string>();
        if (!r.HasGrade) return list;
        var months = (double)EmployeePerformanceService.ReviewWindowMonths;

        if (typicalBillable > 0 && r.BillablePct < typicalBillable - 0.005 && r.TotalAllHrs > 0)
        {
            var perMonth = (typicalBillable - r.BillablePct) * r.TotalAllHrs / months;
            var pts = PerformanceScoring.BillableWeight * PerformanceScoring.Spread * (100 - r.BillableRateScore);
            var where = r.TopNonBillable.Count == 0 ? ""
                : " Most non-billable time went to " + string.Join(" and ", r.TopNonBillable.Select(o =>
                    $"{o.Code} (about {(o.Hours / months).ToString("N0", Ic)} h a month)")) + ".";
            // Billable % holds BD at part weight, so the gap is closed by PROJECT hours; say so when the person books BD.
            var bdNote = r.BdHrs > 0.5
                ? $" (BD and marketing hours count at {EmployeePerformanceService.BdCreditWeight.ToString("0%", System.Globalization.CultureInfo.InvariantCulture)} of a project hour, so this is project time)"
                : "";
            list.Add($"Billable time: about {perMonth.ToString("N0", Ic)} more project hours a month would bring it from {Pct(r.BillablePct)} " +
                     $"to the typical {Pct(typicalBillable)}, worth about {pts.ToString("N0", Ic)} points{bdNote}.{where}");
        }

        if (r.EfficiencyScore < 100 - SynopsisMargin)
        {
            var pts = PerformanceScoring.EfficiencyWeight * PerformanceScoring.Spread * (100 - r.EfficiencyScore);
            var weakBand = byBand.Count >= 2 && byBand[^1].Index <= 0.95 ? byBand[^1] : default;
            var lead = weakBand.Band is null
                ? "Value of work: this person's estimated effect on what their jobs bill per hour is below typical"
                : $"Value of work: {weakBand.Band} jobs are the biggest lever, billing {Signed(weakBand.Index * 100 - 100)} against typical for their size ({weakBand.Hours.ToString("N0", Ic)} h)";
            var job = jobs.Count >= 2 && jobs[^1].ProjectIndex <= 0.9
                ? $" Start with {jobs[^1].Wbs1} {jobs[^1].ProjectName} ({Signed(jobs[^1].ProjectIndex * 100 - 100)}): compare its fee with the hours spent, and where scope grew without a fee change."
                : " Compare fee with hours spent on those jobs, and where scope grew without a fee change.";
            list.Add($"{lead}; reaching typical is worth about {pts.ToString("N0", Ic)} points.{job}");
        }

        if (list.Count == 0)
        {
            var bestBand = byBand.Count >= 2 && byBand[0].Index >= 1.05 ? byBand[0] : default;
            // Reached when billable is within half a point of typical or above, and value within SynopsisMargin or above:
            // "about typical or above", never "at or above" for someone a point or two under (review 5746).
            list.Add(bestBand.Band is null
                ? "About typical or above on both measures: the aim is to hold it."
                : $"About typical or above on both measures: the aim is to hold it. {bestBand.Band} jobs bill {Signed(bestBand.Index * 100 - 100)} against typical for their size; how those are run is worth sharing.");
        }
        // Thin evidence is already said once in the explanation above (review 5746), so not repeated here.
        return list;
    }

    /// <summary>A part this far from typical (100), in either direction, is named as more or less in the synopsis; closer is
    /// "about". <see cref="Write"/> sorts by sign alone and gives the points, so a part at 101 can read "about" in the bold
    /// line and "did well on" with a fraction of a point below it: the line rounds, the text is exact. A part that shows
    /// as 0.0 points reads "About typical on" there (row 10571, item 3; it read "did well on ... (+0 pts)").</summary>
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
        // Finding 13: this is the person's ESTIMATED effect (ContributionModel), not what the jobs earn: it said "jobs earn about
        // the typical rate" of people whose jobs are more than 10% off it.
        var value = v > 0 ? "an estimated effect on what their jobs bill per hour that is above typical"
                  : v < 0 ? "an estimated effect on what their jobs bill per hour that is below typical"
                  : "an estimated effect on what their jobs bill per hour that is about typical";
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
    /// <summary>Second look, fault 14: a difference that shows as nothing has no sign: it read "−0% against the typical drafter".</summary>
    private static bool RoundsToZero(double pct) => Math.Abs(pct).ToString("0", Ic) == "0";
    private static string Signed(double pct) => RoundsToZero(pct) ? "0%" : (pct >= 0 ? "+" : "−") + Math.Abs(pct).ToString("0", Ic) + "%";
    /// <summary>A point figure as shown: one decimal, like the equation beside it (round 3, Q2; whole points hid +3.4 and −2.7 as "+3" and "−3").</summary>
    private static double Shown(double pts) => Math.Round(pts, 1, MidpointRounding.AwayFromZero);
    private static string PointsNumber(double pts) => (Shown(pts) >= 0 ? "+" : "−") + Math.Abs(Shown(pts)).ToString("0.0", Ic);
    private static string Points(double pts) => PointsNumber(pts) + " pts";
}
