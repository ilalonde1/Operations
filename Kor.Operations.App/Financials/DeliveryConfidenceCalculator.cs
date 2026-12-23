#nullable enable
using System;
using System.Globalization;
using Kor.Operations.PMTools;
using static Kor.Operations.Core.MathHelpers;

namespace Kor.Operations.Financials
{
    internal static class DeliveryConfidenceCalculator
    {
        internal const string NoBudgetStatus = "No budget";

        internal sealed class Result
        {
            public string Status { get; init; } = "High Confidence";
            public string ColorName { get; init; } = "Green";
            public string Summary { get; init; } = "";
            public string Tooltip { get; init; } = "";
        }

        /// <summary>The one mapping from a badge to its level (row 10464): the utilization rows, the PM Tools row and the
        /// project detail all call this rather than comparing the status text themselves.</summary>
        internal static DeliveryConfidenceLevel LevelOf(Result dc) => dc.Status switch
        {
            "Critical" => DeliveryConfidenceLevel.Critical,
            "At Risk" => DeliveryConfidenceLevel.AtRisk,
            "Watch" => DeliveryConfidenceLevel.Watch,
            NoBudgetStatus => DeliveryConfidenceLevel.NoBudget,
            _ => DeliveryConfidenceLevel.HighConfidence,
        };

        internal static Result Compute(FinancialsProjectRow? p)
        {
            p ??= new FinancialsProjectRow();

            // In CAD, as the tooltip's figures are read beside the Overview's (finding 7); the share billed is the same either way.
            var fee = p.TotalFeeCad;
            var feeBilled = p.FeeBilledCad;

            var hoursSpent = p.EngHrs + p.DraftHrs;

            var hoursBudgeted = p.DraftBudget + p.EngBudget;
            var remainingEng = p.EngBudget - p.EngHrs;

            // D07 (second review 21 Dec): with no hours budget there is no "hours used %" to compare. It read as 0% used,
            // so the job showed "Watch, -20 hours left" or a green "On track".
            // The gap and its two levels are DeliveryGapRule's, the one copy (H2, second code review); this class adds Watch and the words.
            if (DeliveryGapRule.Gap(hoursSpent, hoursBudgeted, feeBilled, fee) is not double gap)
            {
                var spent = hoursSpent.ToString("N1", CultureInfo.CurrentCulture);
                return new Result
                {
                    Status = NoBudgetStatus,
                    ColorName = "",
                    Summary = $"This job has no hours budget, so its delivery risk is not rated ({spent} engineering and drafting hours spent).",
                    Tooltip = $"No hours budget: delivery risk is not rated.\nFee billed: {feeBilled.ToString("C0", CultureInfo.CurrentCulture)} of {fee.ToString("C0", CultureInfo.CurrentCulture)}\nEngineering and drafting hours spent: {spent}",
                };
            }

            var pctFeeBilled = fee <= 0.0 ? 0.0 : SafeDiv(feeBilled, fee);
            var pctHoursSpent = SafeDiv(hoursSpent, hoursBudgeted);

            var level = DeliveryGapRule.LevelOf(gap);
            var watchThreshold = AnalyticsThresholds.WatchRemainingFraction * hoursBudgeted;

            // Critical / At Risk are both gap-based: hours outpacing billings is the
            // economic signal, not crossing absolute Fee or Budget thresholds. Going
            // over Fee with matching extras billed is healthy (extras get billed for
            // out-of-scope work); going over Budget with billings keeping pace is
            // healthy too. What matters is whether work is being done without being
            // billed for it.
            if (level == DeliveryGapRule.Critical)
            {
                var summary = $"Hours used ({pctHoursSpent:P0}) running far ahead of billings ({pctFeeBilled:P0}) — risk of going over budget without recovering fee.";
                return new Result
                {
                    Status = level,
                    ColorName = "Red",
                    Summary = summary,
                    Tooltip = BuildTooltip(fee, feeBilled, pctFeeBilled, hoursSpent, hoursBudgeted, pctHoursSpent, remainingEng, watchThreshold, gap)
                };
            }

            if (level == DeliveryGapRule.AtRisk)
            {
                var summary = $"Hours used ({pctHoursSpent:P0}) pulling ahead of billings ({pctFeeBilled:P0}) — keep an eye on this one.";
                return new Result
                {
                    Status = level,
                    ColorName = "Orange",
                    Summary = summary,
                    Tooltip = BuildTooltip(fee, feeBilled, pctFeeBilled, hoursSpent, hoursBudgeted, pctHoursSpent, remainingEng, watchThreshold, gap)
                };
            }

            if (remainingEng < watchThreshold)
            {
                // Finding 15: "running low (-693 left)" was a job 37% over its engineering budget.
                var summary = remainingEng < 0
                    ? $"Engineering hours are {-remainingEng:N0} over budget{(p.EngBudget > 0 ? $" ({-remainingEng / p.EngBudget:P0})" : "")}, though billing keeps pace with the hours."
                    : $"Engineering hours running low ({remainingEng:N0} left) — limited room for change orders, RFIs, or late engineering asks.";
                return new Result
                {
                    Status = "Watch",
                    ColorName = "Yellow",
                    Summary = summary,
                    Tooltip = BuildTooltip(fee, feeBilled, pctFeeBilled, hoursSpent, hoursBudgeted, pctHoursSpent, remainingEng, watchThreshold, gap)
                };
            }

            return new Result
            {
                Status = "High Confidence",
                ColorName = "Green",
                Summary = "On track — hours and billings are in step.",
                Tooltip = BuildTooltip(fee, feeBilled, pctFeeBilled, hoursSpent, hoursBudgeted, pctHoursSpent, remainingEng, watchThreshold, gap)
            };
        }

        private static string BuildTooltip(
            double fee,
            double feeBilled,
            double pctFeeBilled,
            double hoursSpent,
            double hoursBudgeted,
            double pctHoursSpent,
            double remainingEng,
            double watchThreshold,
            double gap)
        {
            var feeBilledText = feeBilled.ToString("C0", CultureInfo.CurrentCulture);
            var feeText = fee.ToString("C0", CultureInfo.CurrentCulture);
            var hoursSpentText = hoursSpent.ToString("N1", CultureInfo.CurrentCulture);
            var hoursBudgetedText = hoursBudgeted.ToString("N1", CultureInfo.CurrentCulture);
            var remainingEngText = remainingEng.ToString("N1", CultureInfo.CurrentCulture);
            var watchThresholdText = watchThreshold.ToString("N1", CultureInfo.CurrentCulture);

            return $@"Fee billed: {feeBilledText} of {feeText} ({PercentText.Share(pctFeeBilled, fee)})
Hours spent: {hoursSpentText} of {hoursBudgetedText} ({PercentText.Share(pctHoursSpent, hoursBudgeted)})
Burn vs billed gap: {PercentText.Of(gap)} (the share of hours spent less the share of fee billed)
Remaining engineering hours: {remainingEngText} (watch threshold {watchThresholdText})";
        }

    }
}
