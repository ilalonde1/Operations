#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Kor.Operations.Financials;

namespace Kor.Operations.Financials
{
    public sealed class UtilizationRow
    {
        public FinancialsProjectRow Project { get; private set; } = new();
        public string Wbs1 { get; private set; } = "";
        public string ProjectName { get; private set; } = "";
        public string Pm { get; private set; } = "";
        public string Phase { get; private set; } = "";
        public double EngBudget { get; private set; }
        public double EngHours { get; private set; }
        public double RemainingEngHours { get; private set; }
        public double PercentEngUsed { get; private set; }
        public double Fee { get; private set; }
        public double PercentBilled { get; private set; }
        public double PercentBilledWithUnposted { get; private set; }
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

        /// <summary>The remaining-hours risk of one discipline, held once (row 10464; DraftUtilizationRow calls it):
        /// Over budget when hours pass the budget, At risk when what remains is under
        /// <see cref="AnalyticsThresholds.WatchRemainingFraction"/> of the budget, else Healthy. With no budget there is nothing to
        /// be over or under: "No budget", no colour.</summary>
        internal static (string Status, string ColorName) RiskOf(double budget, double hours)
        {
            if (budget <= 0) return (DeliveryConfidenceCalculator.NoBudgetStatus, "");
            var remaining = budget - hours;
            if (remaining < 0) return ("Over budget", "Red");
            // Same fraction as the Watch badge (AnalyticsThresholds.WatchRemainingFraction); the base here is this discipline's budget.
            return remaining < budget * AnalyticsThresholds.WatchRemainingFraction ? ("At risk", "Amber") : ("Healthy", "Green");
        }

        /// <summary>The utilization tabs' filter, held once (row 10464): the Overview and PM Tools both call it. A PM or
        /// risk filter of "All" (any case) or blank passes every row; the search text matches the project name or number.</summary>
        internal static bool MatchesFilters(string? pmFilter, string? riskFilter, string? search,
                                            string? pm, string? risk, string? projectName, string? wbs1)
        {
            static bool Passes(string? filter, string? value) =>
                string.IsNullOrWhiteSpace(filter) || filter.Equals("All", StringComparison.OrdinalIgnoreCase)
                || string.Equals(value ?? "", filter, StringComparison.OrdinalIgnoreCase);

            if (!Passes(pmFilter, pm) || !Passes(riskFilter, risk)) return false;
            var q = (search ?? "").Trim();
            return q.Length == 0
                || (projectName ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0
                || (wbs1 ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>The utilization tabs' PM list, held once (row 10464): "All" then every PM of the rows, A to Z, without
        /// repeats. Returns the selection to keep: the current one if it is still listed, else "All".</summary>
        internal static string RebuildPmOptions(ObservableCollection<string> options, IEnumerable<FinancialsProjectRow> rows, string? keep)
        {
            var pms = rows
                .Select(r => (r.Pm ?? "").Trim())
                .Where(s => s.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(s => s, StringComparer.OrdinalIgnoreCase)
                .ToList();

            options.Clear();
            options.Add("All");
            foreach (var pm in pms) options.Add(pm);
            return !string.IsNullOrWhiteSpace(keep) && options.Contains(keep) ? keep : "All";
        }

        public static UtilizationRow FromProject(FinancialsProjectRow p)
        {
            var budget = p?.EngBudget ?? 0.0;
            var hrs = p?.EngHrs ?? 0.0;
            var remaining = budget - hrs;
            var (status, color) = RiskOf(budget, hrs);

            var dc = p?.DeliveryResult ?? DeliveryConfidenceCalculator.Compute(p);
            var level = DeliveryConfidenceCalculator.LevelOf(dc);

            return new UtilizationRow
            {
                Project = p ?? new FinancialsProjectRow(),
                Wbs1 = (p?.Wbs1 ?? "").Trim(),
                ProjectName = (p?.Name ?? "").Trim(),
                Pm = (p?.Pm ?? "").Trim(),
                Phase = (p?.Phase ?? "").Trim(),
                EngBudget = budget,
                EngHours = hrs,
                RemainingEngHours = remaining,
                PercentEngUsed = System.Math.Abs(budget) > AnalyticsThresholds.RoundingDollarFloor ? (hrs / budget) : 0.0,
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
