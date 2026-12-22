#nullable enable
using Kor.Operations.Financials;

namespace Kor.Operations.PMTools;

/// <summary>
/// The Overview's delivery-risk rule, for readers outside the app (round 2, accountant, A7): get_at_risk_projects listed
/// 262 jobs by a different rule (engineering hours over 1.35 x budget), 201 of them not active, while the Overview showed
/// 39 At Risk and 68 Critical. The rule: on an ACTIVE job with an hours budget, gap = hours used % - fee billed %;
/// Critical above <see cref="AnalyticsThresholds.DeliveryCriticalGapThreshold"/>, At Risk above
/// <see cref="AnalyticsThresholds.DeliveryGapThreshold"/>. A job with no hours budget is not rated.
/// The app's DeliveryConfidenceCalculator (the Overview's badge) calls Gap and LevelOf; Round2AccountantTests holds the
/// levels written out. The 1.35 over-budget rule stays where it is used: DeliveryHealthScore of the PM and DM grades.
/// </summary>
public static class DeliveryGapRule
{
    public const string Critical = "Critical";
    public const string AtRisk = "At Risk";

    /// <summary>Hours used % less fee billed %; null with no hours budget (not rated).</summary>
    public static double? Gap(double hoursSpent, double hoursBudgeted, double feeBilled, double fee)
        => hoursBudgeted <= 0.0 ? null : hoursSpent / hoursBudgeted - (fee <= 0.0 ? 0.0 : feeBilled / fee);

    public static string? LevelOf(double? gap)
        => gap is not double g ? null
         : g > AnalyticsThresholds.DeliveryCriticalGapThreshold ? Critical
         : g > AnalyticsThresholds.DeliveryGapThreshold ? AtRisk
         : null;

    public sealed record RatedJob(HistoricalProjectRow Row, double Gap, string Level, double HoursUsedPct, double FeeBilledPct);

    /// <summary>The active jobs rated Critical or At Risk, widest gap first.</summary>
    public static List<RatedJob> AtRiskOrCritical(IEnumerable<HistoricalProjectRow> rows)
        => rows.Where(r => ProjectStatus.IsActive(r.Status))
            .Select(r =>
            {
                var budget = r.EstEngBudget + r.EstDraftBudget;
                var gap = Gap(r.TotalEngDraft, budget, r.FeeBilledWithUnposted, r.TotalFee);
                var level = LevelOf(gap);
                return level is null ? null : new RatedJob(r, gap!.Value, level, r.TotalEngDraft / budget, r.TotalFee <= 0.0 ? 0.0 : r.FeeBilledWithUnposted / r.TotalFee);
            })
            .Where(x => x is not null).Select(x => x!)
            .OrderByDescending(x => x.Gap)
            .ToList();
}
