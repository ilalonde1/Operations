#nullable enable
using Kor.Operations.Financials;

namespace Kor.Operations.Financials
{
    public sealed class DraftUtilizationRow
    {
        public FinancialsProjectRow Project { get; private set; } = new();
        public string Wbs1 { get; private set; } = "";
        public string ProjectName { get; private set; } = "";
        public string Pm { get; private set; } = "";
        public string Phase { get; private set; } = "";
        public double DraftBudget { get; private set; }
        public string DraftBudgetText => PercentText.BudgetHours(DraftBudget);
        public double DraftHours { get; private set; }
        public double RemainingDraftHours { get; private set; }
        /// <summary>Round 3 (Q4): budget less hours, or "no budget" (HoursLeftOver, the one rule).</summary>
        public string RemainingDraftText => HoursLeftOver.RemainingText(DraftBudget, DraftHours);
        public double PercentDraftUsed { get; private set; }
        /// <summary>P2 (round 2): a job with no drafting budget has no "% used": a dash, not "0.0%" beside its hours.</summary>
        public bool HasBudget => System.Math.Abs(DraftBudget) > AnalyticsThresholds.RoundingDollarFloor;
        public string PercentDraftUsedText => HasBudget ? PercentDraftUsed.ToString("P1", System.Globalization.CultureInfo.CurrentCulture) : UtilizationRow.NoBudgetDash;
        public double Fee { get; private set; }
        /// <summary>What the Overview's hours grids show (finding 7): CAD, as every other amount there.</summary>
        public double FeeCad => Project.TotalFeeCad;
        public double PercentBilled { get; private set; }
        public double PercentBilledWithUnposted { get; private set; }
        public string PercentBilledWithUnpostedText => PercentText.Share(PercentBilledWithUnposted, Fee);
        public bool   HasUnpostedBilling { get; private set; }
        public string RiskStatus { get; private set; } = "Healthy";
        public string RiskColorName { get; private set; } = "Green";
        public string DeliveryConfidence { get; private set; } = "High Confidence";
        public string DeliveryConfidenceColorName { get; private set; } = "Green";
        public string DeliveryConfidenceSummary { get; private set; } = "";
        public string DeliveryConfidenceTooltip { get; private set; } = "";
        public DeliveryConfidenceLevel ConfidenceLevel { get; private set; } = DeliveryConfidenceLevel.HighConfidence;
        public string ConfidenceDisplay { get; private set; } = "High Confidence";
        public string ConstructionType { get; private set; } = "";
        public string ProjectCategory { get; private set; } = "";
        public string DraftingType { get; private set; } = "";

        public static DraftUtilizationRow FromProject(FinancialsProjectRow p)
        {
            var budget = p?.DraftBudget ?? 0.0;
            var hrs = p?.DraftHrs ?? 0.0;
            var remaining = budget - hrs;
            var (status, color) = UtilizationRow.RiskOf(budget, hrs);

            var dc = p?.DeliveryResult ?? DeliveryConfidenceCalculator.Compute(p);
            var level = DeliveryConfidenceCalculator.LevelOf(dc);

            return new DraftUtilizationRow
            {
                Project = p ?? new FinancialsProjectRow(),
                Wbs1 = (p?.Wbs1 ?? "").Trim(),
                ProjectName = (p?.Name ?? "").Trim(),
                Pm = (p?.Pm ?? "").Trim(),
                Phase = (p?.Phase ?? "").Trim(),
                DraftBudget = budget,
                DraftHours = hrs,
                RemainingDraftHours = remaining,
                PercentDraftUsed = System.Math.Abs(budget) > AnalyticsThresholds.RoundingDollarFloor ? (hrs / budget) : 0.0,
                Fee = p?.TotalFee ?? 0.0,
                PercentBilled = p?.PercentBilled ?? 0.0,
                PercentBilledWithUnposted = p?.PercentBilledWithUnposted ?? 0.0,
                HasUnpostedBilling = p?.HasUnpostedBilling ?? false,
                RiskStatus = status,
                RiskColorName = color,
                DeliveryConfidence = dc.Status,
                DeliveryConfidenceColorName = dc.ColorName,
                DeliveryConfidenceSummary = dc.Summary,
                DeliveryConfidenceTooltip = dc.Tooltip,
                ConfidenceLevel = level,
                ConfidenceDisplay = dc.Status,
                ConstructionType = (p?.ConstructionType ?? "").Trim(),
                ProjectCategory = (p?.ProjectCategory ?? "").Trim(),
                DraftingType = (p?.DraftingType ?? "").Trim(),
            };
        }
    }
}
