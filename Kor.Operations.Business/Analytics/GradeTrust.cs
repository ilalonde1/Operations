#nullable enable

namespace Kor.Operations.PMTools;

/// <summary>
/// "Why you can trust this grade" (Ian 20 Dec, #157092: "We're going to get pushback on the grading ... at least PERCEIVED
/// to be more empirically robust"; then "yes" to stating the tests it passed). One place for the words, shown on
/// Performance Summary, in the Help window and on each person's review sheet. Every number is a measurement on KOR's
/// own Deltek data, from the records named, never an estimate:
///  - stable: HistoricalEmployeeSummaryLiveTests.LiveTrustOnTheCurrentGrade, run 23 Dec 21:06 on the rule of 22 Dec (3-5, third
///    review; it was #157897 of 21 Dec), 20 people, last 24 months: billable % by alternate quarters 0.90 (21 Dec 0.90); value on two
///    halves of a person's jobs 0.61 (median of 200 random halvings; middle half 0.53 to 0.70; 21 Dec 0.58);
///  - predicts: same run: graded on 2023-24 vs 2025-26, 20 staff: billable % 0.81 (0.81); value on 78 new projects 0.34 (0.39 on 77).
///    In the same run the plain job average predicted 0.43, and a value fitted on all years since 2020 0.55; the period is Ian's
///    ruling, #157824, #157883;
///  - region: LiveRegionEffect, run 23 Dec 21:07 on the same rule: 12 Okanagan-named jobs bill 0.84 of the fee-band median by hours,
///    433 others 0.83 (19 and 21 Dec, #157047: 0.82 and 0.82);
///  - left out: #157026 dead ends (planned hours 0 of 4,394 rows; timesheet notes 746 of 36,625; the eng budget is a
///    formula) and #157087 (value trend, per-job consistency failed the same tests).
/// Rank agreement is Spearman's rho: 1 = the same order, 0 = no relation.
/// </summary>
public static class GradeTrust
{
    public const string Heading = "Why you can trust this grade";
    /// <summary>
    /// D28: every figure is from the current grade (both halves the last 24 months, Ian #157824; each job at its whole-life rate,
    /// Ian #157883). Re-run LiveTrustOnTheCurrentGrade and LiveRegionEffect, and replace the numbers and this date, if the method changes.
    /// 3-5 (third review, 23 Dec): the words said "current" of figures of 21 Dec, and the rule changed on 22 Dec (jobs with labour before
    /// 2019 are not rated, #159174). A test holds this date against EmployeePerformanceService.GradeRuleDate.
    /// </summary>
    public const string MeasuredOn = "Tested on KOR's own Deltek data on 23 Dec 2026, on the current own work grade (the last 24 months), 20 people.";

    public static readonly IReadOnlyList<string> Points = new[]
    {
        "Billable time is steady, not luck. Split a person's last 24 months into alternate quarters and it puts people in almost the same order both times (agreement 0.90 out of 1). The value of work is less steady: split their jobs into two separate halves and the two agree at 0.61.",
        "Billable time predicts well, the value of work less well. Measured on 2023-24, they were compared with 2025-26: agreement 0.81 for billable time, and 0.34 for the value of work on 78 new jobs.",
        // P8 (round 2): these four points are measurements of the OWN WORK grade. A partner also has a jobs managed grade,
        // which is another rule and does rest on budgets, so "one rule" and "what failed is left out" are said of this grade only.
        "On this grade it is the same rule for everyone. Each person, partners included, is compared with the typical person in their own role. Location does not drag a grade down: jobs named for Okanagan towns earn about the same per hour for their size as the rest (0.84 vs 0.83).",
        "It says how sure it is. Every own work grade shows a likely range. Anything that failed these tests is left out of it: on-budget (the budget is a formula), planned hours (none recorded), timesheet notes (too few), and trends in value of work.",
        "These tests are of the own work grade only. " + Kor.Operations.Financials.FinancialCaveats.TwoGrades + " " + Kor.Operations.Financials.FinancialCaveats.JobsManagedBasis,
    };

    /// <summary>The same points, one line each, then when and on what they were measured, for the Performance Summary
    /// screen.</summary>
    public static readonly IReadOnlyList<string> ShortPoints = new[]
    {
        "Billable time is steady: alternate quarters agree at 0.90 out of 1. The value of work is less so: two separate halves of a person's jobs agree at 0.61.",
        "2023-24 results predicted 2025-26 well for billable time (0.81) and less well for the value of work (0.34, on 78 new jobs).",
        "One rule for everyone on this grade (own work), partners included; location makes little difference (Okanagan jobs 0.84 of typical, the rest 0.83).",
        "It says how sure it is: every own work grade has a likely range, and data that failed these tests is not used in it. A manager's jobs managed grade (PM and DM views) is a separate rule that does rest on hours against the estimate, and has not had these tests. Details in Help.",
        MeasuredOn,
    };

    /// <summary>The points as one block of text, for a tooltip or a plain-text answer.</summary>
    public static string AsText() => Heading + " (" + MeasuredOn + ")\n" + string.Join("\n", Points.Select(p => "• " + p));
}
