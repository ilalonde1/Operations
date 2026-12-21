#nullable enable
using System;
using System.Globalization;
using static Kor.Operations.Core.MathHelpers;

namespace Kor.Operations.Financials
{
    internal static class DeliveryConfidenceCalculator
    {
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
            _ => DeliveryConfidenceLevel.HighConfidence,
        };

        internal static Result Compute(FinancialsProjectRow? p)
        {
            p ??= new FinancialsProjectRow();

            var fee = p.TotalFee;
            var feeBilled = p.FeeBilled + p.UnpostedFeeBilled;

            var hoursSpent = p.EngHrs + p.DraftHrs;

            var hoursBudgeted = p.DraftBudget + p.EngBudget;
            var remainingEng = p.EngBudget - p.EngHrs;

            var pctFeeBilled = fee <= 0.0 ? 0.0 : SafeDiv(feeBilled, fee);
            var pctHoursSpent = hoursBudgeted <= 0.0 ? 0.0 : SafeDiv(hoursSpent, hoursBudgeted);

            var gap = pctHoursSpent - pctFeeBilled;
            var watchThreshold = AnalyticsThresholds.WatchRemainingFraction * hoursBudgeted;

            // Critical / At Risk are both gap-based: hours outpacing billings is the
            // economic signal, not crossing absolute Fee or Budget thresholds. Going
            // over Fee with matching extras billed is healthy (extras get billed for
            // out-of-scope work); going over Budget with billings keeping pace is
            // healthy too. What matters is whether work is being done without being
            // billed for it.
            if (gap > AnalyticsThresholds.DeliveryCriticalGapThreshold)
            {
                var summary = $"Hours used ({pctHoursSpent:P0}) running far ahead of billings ({pctFeeBilled:P0}) — risk of going over budget without recovering fee.";
                return new Result
                {
                    Status = "Critical",
                    ColorName = "Red",
                    Summary = summary,
                    Tooltip = BuildTooltip(fee, feeBilled, pctFeeBilled, hoursSpent, hoursBudgeted, pctHoursSpent, remainingEng, watchThreshold, gap)
                };
            }

            if (gap > AnalyticsThresholds.DeliveryGapThreshold)
            {
                var summary = $"Hours used ({pctHoursSpent:P0}) pulling ahead of billings ({pctFeeBilled:P0}) — keep an eye on this one.";
                return new Result
                {
                    Status = "At Risk",
                    ColorName = "Orange",
                    Summary = summary,
                    Tooltip = BuildTooltip(fee, feeBilled, pctFeeBilled, hoursSpent, hoursBudgeted, pctHoursSpent, remainingEng, watchThreshold, gap)
                };
            }

            if (remainingEng < watchThreshold)
            {
                var summary = $"Engineering hours running low ({remainingEng:N0} left) — limited room for change orders, RFIs, or late engineering asks.";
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

            return $@"Fee billed: {feeBilledText} of {feeText} ({pctFeeBilled:P0})
Hours spent: {hoursSpentText} of {hoursBudgetedText} ({pctHoursSpent:P0})
Burn vs billed gap: {gap:P0} (burn - billed)
Remaining engineering hours: {remainingEngText} (watch threshold {watchThresholdText})";
        }

    }
}
