#nullable enable
using Kor.Operations.Financials;

namespace Kor.Operations.PMTools;

public static class PmPerformanceService
{
    public static List<PmPerformanceSummaryRow> Build(IReadOnlyList<HistoricalProjectRow> visible)
        => BuildBy(visible, r => r.Pm, scoreOnDrafting: false);

    /// <summary>
    /// The one PM / DM summary builder; <paramref name="manager"/> picks the grouping (PM, or drafting manager for
    /// DmPerformanceService). D22 (Codex 20 Dec): DmPerformanceService used to carry a line-for-line copy of this body.
    /// </summary>
    internal static List<PmPerformanceSummaryRow> BuildBy(IReadOnlyList<HistoricalProjectRow> visible, Func<HistoricalProjectRow, string?> manager, bool scoreOnDrafting)
    {
        // 3-6a (third review, 23 Dec): the person, by their Deltek ID where the job gives one. By name alone two managers with one name were
        // one line and one grade. A name two IDs share is shown with the ID.
        string Id(HistoricalProjectRow r) => ((scoreOnDrafting ? r.DraftingManagerId : r.PmId) ?? "").Trim();
        string Key(HistoricalProjectRow r) => string.IsNullOrWhiteSpace(manager(r)) ? "" : Id(r).Length > 0 ? "id " + Id(r) : "name " + manager(r)!.Trim();
        var shared = visible.Where(r => Key(r).Length > 0).GroupBy(r => manager(r)!.Trim(), StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Select(Key).Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1).Select(g => g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var groups = visible
            // Round 1, 24: a job with no manager was dropped without a word (the drafting managers' view held 432 of 2,239 jobs).
            .GroupBy(Key, StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var rows = g.ToList();
                var name = g.Key.Length > 0 ? manager(rows[0])!.Trim() : PmPerformanceSummaryRow.NoManager;
                var id = g.Key.Length > 0 ? Id(rows[0]) : "";
                // Ian 21 Dec (row 10464, finding 10): closed jobs only. A running job's unspent hours are not an estimating error.
                // Round 3, C3 (waits for Ian's yes): a job with labour before 1 January 2019 has incomplete hours, so it is also out of
                // delivery and estimation (208 of 900 closed jobs ranked for PM estimation were such jobs).
                var closed = rows.Where(r => !ProjectStatus.IsActive(r.Status) && !r.HoursIncomplete).ToList();
                var comparable = closed.Where(r => r.EstEngBudget > 0 && r.EngHrs > 0).ToList();
                // D22 (Codex 20 Dec): a draft-only job was dropped from the drafting delta (its cohort needed eng hours).
                var draftComparable = closed.Where(r => r.EstDraftBudget > 0 && r.DraftHrs > 0).ToList();
                var totalAr = rows.Sum(r => r.ArTotal);
                var ar90 = rows.Sum(r => r.Ar90Plus);
                // D23 (Codex 20 Dec): a credit never offsets an aged debt. Both sums are over invoices, each netted first
                // and counted only when owed (ProjectAnalyticsService), so neither a credit on another job nor one on
                // another invoice of the same job hides a debt.
                var agedDebit = rows.Sum(r => r.ArAgedDebit);
                var openDebit = rows.Sum(r => r.ArOpenDebit);
                // D22 (Codex 20 Dec): a job with no budget estimate is not "healthy"; it is left out of delivery health.
                // D22 (Ian 21 Dec, #157839): drafting managers are scored on drafting hours against the drafting budget.
                double Budget(HistoricalProjectRow r) => scoreOnDrafting ? r.EstDraftBudget : r.EstEngBudget;
                double Hours(HistoricalProjectRow r) => scoreOnDrafting ? r.DraftHrs : r.EngHrs;
                var budgeted = rows.Where(r => Budget(r) > 0 && !r.HoursIncomplete).ToList();   // C3
                var healthyCount = budgeted.Count(r => Hours(r) <= Budget(r) * AnalyticsThresholds.OverBudgetFactor);
                var clientGroups = rows.Where(r => !string.IsNullOrWhiteSpace(r.ClientId)).GroupBy(r => r.ClientId, StringComparer.OrdinalIgnoreCase).ToList();
                var uniqueClients = clientGroups.Count;
                var repeatClients = clientGroups.Count(cg => cg.Count() >= 2);
                var (avgMonthsToFirst, pctIn6, datedFee) = ComputeBillingVelocity(rows);
                // A3, C3: a job with labour before 2019 is in every total and in AR; no rate reads it, nor delivery, nor estimation.
                var unrated = rows.Where(r => r.HoursIncomplete).ToList();

                return new PmPerformanceSummaryRow
                {
                    Pm = shared.Contains(name) && id.Length > 0 ? $"{name} ({id})" : name,
                    PmId = id,
                    IsNamed = g.Key.Length > 0,
                    ProjectCount = rows.Count,
                    TotalFee = rows.Sum(r => r.TotalFee),
                    TotalFeeBilled = rows.Sum(r => r.FeeBilled),
                    TotalUnpostedFeeBilled = rows.Sum(r => r.UnpostedFeeBilled),
                    TotalEngHrs = rows.Sum(r => r.EngHrs),
                    TotalDraftHrs = rows.Sum(r => r.DraftHrs),
                    TotalAllHrs = rows.Sum(r => r.TotalAllHrs),
                    TotalSubCost = rows.Sum(r => r.SubCost),
                    UnratedJobs = unrated.Count,
                    UnratedFee = unrated.Sum(r => r.TotalFee),
                    UnratedBilled = unrated.Sum(r => r.FeeBilledWithUnposted),
                    UnratedSubCost = unrated.Sum(r => r.SubCost),
                    UnratedHrs = unrated.Sum(r => r.TotalEngDraft),
                    TotalArOutstanding = totalAr,
                    TotalAr90Plus = ar90,
                    AvgEngDelta = comparable.Count > 0 ? comparable.Average(r => r.EngBudgetDelta) : 0,
                    AvgDraftDelta = draftComparable.Count > 0 ? draftComparable.Average(r => r.DraftBudgetDelta) : 0,
                    // D22 (Codex 20 Dec, round 2): what estimation accuracy ranks; over the same jobs as the signed means.
                    MeanAbsEngError = comparable.Count > 0 ? comparable.Average(r => Math.Abs(r.EngBudgetDelta)) : 0,
                    EstimatedEngJobs = comparable.Count,
                    MeanAbsDraftError = draftComparable.Count > 0 ? draftComparable.Average(r => Math.Abs(r.DraftBudgetDelta)) : 0,
                    EstimatedDraftJobs = draftComparable.Count,
                    // P7 (round 2): the same errors as a share of the hours estimated, which is what the score ranks.
                    EngErrorPct = ErrorPct(comparable, r => r.EngBudgetDelta, r => r.EstEngBudget),
                    DraftErrorPct = ErrorPct(draftComparable, r => r.DraftBudgetDelta, r => r.EstDraftBudget),
                    MeanJobEngErrorPct = comparable.Count > 0 ? comparable.Average(r => Math.Abs(r.EngBudgetDelta) / r.EstEngBudget) : 0,
                    MeanJobDraftErrorPct = draftComparable.Count > 0 ? draftComparable.Average(r => Math.Abs(r.DraftBudgetDelta) / r.EstDraftBudget) : 0,
                    ScoredOnDrafting = scoreOnDrafting,
                    // No budgeted job: unmeasured, so the neutral 50 the other unmeasured parts start at (EstimationAccuracyScore).
                    DeliveryHealthScore = budgeted.Count > 0 ? (double)healthyCount / budgeted.Count * 100 : 50,
                    DeliveryJobs = budgeted.Count,
                    DeliveryJobsWithin = healthyCount,
                    TotalArUndated = rows.Sum(r => r.ArUndated),
                    OpenArUndated = rows.Sum(r => r.ArUndatedDebit),
                    ArManagementScore = openDebit > 0 ? Math.Clamp((1.0 - agedDebit / openDebit) * 100, 0, 100) : 100,
                    HasArExposure = openDebit > 0,
                    UniqueClients = uniqueClients,
                    RepeatClients = repeatClients,
                    AvgMonthsToFirstBill = avgMonthsToFirst,
                    UndatedJobs = rows.Count(r => !r.OpenDate.HasValue),
                    PctBilledWithin6Months = pctIn6,
                    DatedFee = datedFee,
                };
            })
            .OrderBy(r => !r.IsNamed)   // after the people, whatever its fee
            .ThenByDescending(r => r.TotalFee)
            .ToList();

        // The row holds the eng-or-drafting choice (RankedEstimationError); the score and the detail both read it.
        PerformanceScoring.ScorePmDmGroups(groups.Where(r => r.IsNamed).ToList(), r => r.RankedEstimationError);
        return groups;
    }

    /// <summary>P7: total |estimated − actual| hours ÷ total estimated hours over the jobs given; 0 with no estimate.</summary>
    internal static double ErrorPct(IReadOnlyCollection<HistoricalProjectRow> jobs, Func<HistoricalProjectRow, double> delta, Func<HistoricalProjectRow, double> estimate)
    {
        var estimated = jobs.Sum(estimate);
        return estimated > 0 ? jobs.Sum(r => Math.Abs(delta(r))) / estimated : 0;
    }

    internal static (double? AvgMonthsToFirst, double PctIn6, double DatedFee) ComputeBillingVelocity(List<HistoricalProjectRow> rows)
    {
        var monthsToFirst = new List<double>();
        var totalFee = 0.0;
        var billedIn6 = 0.0;

        foreach (var r in rows)
        {
            // D21 (Codex 20 Dec): a job with a fee and an open date counts in the fee base even when nothing is billed
            // yet (it used to be skipped, which raised the group's share); the timeline only adds what was billed.
            if (!r.OpenDate.HasValue || r.TotalFee <= 0)
                continue;
            totalFee += r.TotalFee;
            if (r.RevenueTimeline == null || r.RevenueTimeline.Count == 0)
                continue;

            var openYear = r.OpenDate.Value.Year;
            var openMonth = r.OpenDate.Value.Month;
            // D21: the first six posting months are the opening month and the five after it, so the cutoff month is
            // EXCLUDED (open in January: January to June; it used to take July too).
            var sixMonthCutoff = r.OpenDate.Value.AddMonths(6);

            var openPeriod = $"{openYear}{openMonth:D2}";
            // From the opening month on: a bill dated before the job opened does not hide its first bill after.
            var firstRevPeriod = r.RevenueTimeline
                .Where(p => p.Billed > 0 && p.Period.Length >= 6 && string.CompareOrdinal(p.Period, openPeriod) >= 0)
                .OrderBy(p => p.Period)
                .FirstOrDefault();

            if (firstRevPeriod != null && int.TryParse(firstRevPeriod.Period[..4], out var pYr) && int.TryParse(firstRevPeriod.Period[4..6], out var pMo))
            {
                monthsToFirst.Add((pYr - openYear) * 12 + (pMo - openMonth));
            }

            var cutoffPeriod = $"{sixMonthCutoff.Year}{sixMonthCutoff.Month:D2}";
            // D21: signed, so a credit in those months nets off what was billed (it used to be skipped).
            // 3-7 (third review, 23 Dec): at the rate the fee stands at. The months were at each year's rate over a fee at this year's, so a
            // US dollar job invoiced in full read under or over 100%.
            billedIn6 += r.RevenueTimeline
                .Where(p => string.CompareOrdinal(p.Period, openPeriod) >= 0
                            && string.CompareOrdinal(p.Period, cutoffPeriod) < 0)
                .Sum(p => p.BilledAtFeeRate ?? p.Billed);
        }

        // D21: null = no job has billed yet (shown as a dash); 0 = billed in the opening month (it used to show a dash).
        double? avgMonths = monthsToFirst.Count > 0 ? monthsToFirst.Average() : null;
        var pctIn6 = Math.Abs(totalFee) > AnalyticsThresholds.RoundingDollarFloor ? billedIn6 / totalFee : 0;
        return (avgMonths, pctIn6, totalFee);
    }
}
