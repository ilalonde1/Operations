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
        public string EngBudgetText => PercentText.BudgetHours(EngBudget);
        public double EngHours { get; private set; }
        public double RemainingEngHours { get; private set; }
        /// <summary>Round 3 (Q4): budget less hours, or "no budget" (HoursLeftOver, the one rule).</summary>
        public string RemainingEngText => HoursLeftOver.RemainingText(EngBudget, EngHours);
        public double PercentEngUsed { get; private set; }
        /// <summary>P2 (round 2): a job with no engineering budget has no "% used": a dash, not "0.0%" beside its hours.</summary>
        public bool HasBudget => HasHoursBudget(EngBudget);
        public string PercentEngUsedText => HasBudget ? PercentText.Of(PercentEngUsed, "P1") : NoBudgetDash;
        /// <summary>Row 2-9 (third review, 23 Dec): the one test of "has an hours budget": above zero, as HoursLeftOver counts it. A
        /// negative budget passed one test and failed the next, and a very small one was rated beside a dash.</summary>
        internal static bool HasHoursBudget(double budget) => budget > 0;
        internal const string NoBudgetDash = "\u2014";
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

        /// <summary>The remaining-hours risk of one discipline, held once (row 10464; DraftUtilizationRow calls it):
        /// Over budget when hours pass the budget, At risk when what remains is under
        /// <see cref="AnalyticsThresholds.WatchRemainingFraction"/> of the budget, else Healthy. With no budget there is nothing to
        /// be over or under: "No budget", no colour.</summary>
        internal static (string Status, string ColorName) RiskOf(double budget, double hours)
        {
            if (!HasHoursBudget(budget)) return (DeliveryConfidenceCalculator.NoBudgetStatus, "");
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
        /// repeats. <paramref name="select"/> gets the selection to keep: the current one if it is still listed, else "All".
        /// The list is changed in place and a PM is taken off only after that: clearing it emptied the box, and a box told
        /// its selection is still "All" does not select it again, so it showed blank after every load (row 10464).</summary>
        internal static void RebuildPmOptions(ObservableCollection<string> options, IEnumerable<FinancialsProjectRow> rows, string? keep, Action<string> select)
        {
            var wanted = rows
                .Select(r => (r.Pm ?? "").Trim())
                .Where(s => s.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(s => s, StringComparer.OrdinalIgnoreCase)
                .ToList();
            SyncOptions(options, wanted, keep, select);
        }

        /// <summary>The in-place change itself, for any filter list headed "All" (see <see cref="RebuildPmOptions"/>).</summary>
        internal static void SyncOptions(ObservableCollection<string> options, IEnumerable<string> values, string? keep, Action<string> select)
        {
            var wanted = values.Prepend("All").ToList();
            foreach (var name in wanted.Except(options).ToList()) options.Add(name);
            select(!string.IsNullOrWhiteSpace(keep) && wanted.Contains(keep) ? keep : "All");
            foreach (var gone in options.Except(wanted).ToList()) options.Remove(gone);
            for (var i = 0; i < wanted.Count; i++)
            {
                var at = options.IndexOf(wanted[i]);
                if (at != i) options.Move(at, i);
            }
        }

        /// <summary>What a capacity grid's two signals each measure, said on screen: they are different rules, so a green row
        /// can be marked Critical (row 10464; <see cref="RiskOf"/> and <see cref="DeliveryConfidenceCalculator"/>).</summary>
        internal static string TwoSignalsNote(string discipline)
            => $"Row colour = {discipline} hours against the {discipline} budget: red is over budget, amber has under {AnalyticsThresholds.WatchRemainingFraction:P0} left, green is within budget, none has no budget. "
               + "Delivery Risk = the whole job's hours used against the share of its fee billed, so a green row can still be Critical.";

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
                PercentEngUsed = HasHoursBudget(budget) ? (hrs / budget) : 0.0,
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
