#nullable enable

namespace Kor.Operations.PMTools;

/// <summary>
/// "Why you can trust this grade" (Ian 20 Dec, #157092: "We're going to get pushback on the grading ... at least PERCEIVED
/// to be more empirically robust"; then "yes" to stating the tests it passed). One place for the words, shown on
/// Performance Summary, in the Help window and on each person's review sheet. Every number is a measurement on KOR's
/// own Deltek data, from the records named, never an estimate:
///  - stable: #157021 (HistoricalEmployeeSummaryLiveTests.LiveSplitHalfReliability, 19 Dec, 21 people):
///    billable % by alternate quarters 0.91; fee per hour on two halves of a person's jobs 0.82 (0.76 against jobs of
///    the same type);
///  - predicts: #157026 (LivePredictiveValidity, 19 Dec): 2020-24 estimate vs 2025-26 on 76 new projects, 13 staff,
///    billable % 0.80, value 0.65;
///  - region: #157047 (LiveRegionEffect, 19 Dec): Okanagan-named jobs bill 0.82 of the fee-band median, the rest 0.82;
///  - left out: #157026 dead ends (planned hours 0 of 4,394 rows; timesheet notes 746 of 36,625; the eng budget is a
///    formula) and #157087 (value trend, per-job consistency failed the same tests).
/// Rank agreement is Spearman's rho: 1 = the same order, 0 = no relation.
/// </summary>
public static class GradeTrust
{
    public const string Heading = "Why you can trust this grade";
    /// <summary>
    /// D28 (Codex 20 Dec): the figures below were measured on 19 Dec on the earlier fit (value of work over all jobs
    /// since 2020). On 20 Dec the fit moved to the jobs, hours and shares of the last 24 months (Ian #157824; each job's
    /// rate stays its whole-life one, Ian 21 Dec #157883), so they are restated as measured on
    /// the earlier fit until HistoricalEmployeeSummaryLiveTests is run again on this one and the numbers replaced.
    /// </summary>
    public const string MeasuredOn = "Tested on KOR's own Deltek data on 19 Dec 2026, on the earlier version of the value measure (all jobs since 2020); being re-tested on the current version, which counts the jobs worked on in the last 24 months.";

    public static readonly IReadOnlyList<string> Points = new[]
    {
        "It is steady, not luck. Split a person's time into alternate quarters and the billable-time measure puts people in almost the same order both times (agreement 0.91 out of 1). Split their jobs into two separate halves and the per-job earnings the value score is built from agree at 0.76 to 0.82.",
        "It predicts. Grades worked out from 2020-24 picked out who did better on 76 new jobs in 2025-26 (agreement 0.80 for billable time, 0.65 for the value of work).",
        "It is the same rule for everyone. Each person, partners included, is compared with the typical person in their own role. Location does not drag a grade down: jobs named for Okanagan towns earn the same per hour for their size as the rest (0.82 vs 0.82).",
        "It says how sure it is. Every grade shows a likely range. Anything that failed these tests is left out: on-budget (the budget is a formula), planned hours (none recorded), timesheet notes (too few), and trends in value of work.",
    };

    /// <summary>The same four points, one line each, then when and on what they were measured, for the Performance Summary
    /// screen.</summary>
    public static readonly IReadOnlyList<string> ShortPoints = new[]
    {
        "Steady, not luck: a person measured on alternate quarters, or on two separate halves of their jobs, lands in nearly the same place (agreement 0.76 to 0.91 out of 1).",
        "It predicts: grades from 2020-24 picked out who did better on 76 new jobs in 2025-26 (agreement 0.80 and 0.65).",
        "One rule for everyone, partners included; location makes no difference (Okanagan jobs 0.82 of typical, the rest 0.82).",
        "It says how sure it is: every grade has a likely range, and data that failed these tests is not used. Details in Help.",
        MeasuredOn,
    };

    /// <summary>The points as one block of text, for a tooltip or a plain-text answer.</summary>
    public static string AsText() => Heading + " (" + MeasuredOn + ")\n" + string.Join("\n", Points.Select(p => "• " + p));
}
