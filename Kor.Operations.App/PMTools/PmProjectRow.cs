#nullable enable
using System;
using System.ComponentModel;
using Kor.Operations.Financials;

namespace Kor.Operations.PMTools
{
    public sealed class PmProjectRow : INotifyPropertyChanged
    {
        private int _meetingPriority;
        private string _meetingNotes = "";

        public string Wbs1 { get; private set; } = "";
        public string Name { get; private set; } = "";
        public string Phase { get; private set; } = "";
        public string Pm { get; private set; } = "";
        public string DraftingManager { get; private set; } = "";
        public string ConstructionType { get; private set; } = "";
        public string ProjectCategory { get; private set; } = "";
        public string DraftingType { get; private set; } = "";

        /// <summary>Spec R7 (Jim 13 Mar 17:45, 9 Nov 0:03:16): CAD or Revit, from Deltek
        /// CustDraftingType, which holds "CAD", "RV" or nothing (read 26 Nov: 22 / 23 / 16 of 61
        /// active hot-list projects). Blank when Deltek has no value.</summary>
        public string DraftingSoftware => DraftingSoftwareLabel(DraftingType);

        internal static string DraftingSoftwareLabel(string? draftingType)
        {
            var t = (draftingType ?? "").Trim();
            if (t.Equals("RV", StringComparison.OrdinalIgnoreCase) || t.Equals("Revit", StringComparison.OrdinalIgnoreCase)) return "Revit";
            if (t.Equals("CAD", StringComparison.OrdinalIgnoreCase)) return "CAD";
            return t;
        }

        public double Gfa { get; private set; }
        public double Fee { get; private set; }
        public double FeeBilled { get; private set; }
        public double UnpostedFeeBilled { get; private set; }
        public double FeeBilledWithUnposted => FeeBilled + UnpostedFeeBilled;

        // ── Jim, 13 Mar (spec R21, R22, R25, R30; rule and data in
        // docs/KOR-PMTools-Redesign-Spec-2026-11-26-sources/Deltek-Fee-Split-Findings-2026-11-26.md) ──

        /// <summary>R21: fee under the template's "X" extra phases (incl. hourly extras). CAD.</summary>
        public double ExtraFee { get; private set; }

        /// <summary>R21: the contract fee without extras, and without anything billed past the fee.</summary>
        public double OriginalFee => FeeBeforeOverage - ExtraFee;

        /// <summary>The fixed fee plus the hourly work, without anything billed past them (JobFee). CAD.</summary>
        public double FeeBeforeOverage { get; private set; }

        /// <summary>R22: billed as a share of the ORIGINAL fee, so over 100% shows extras being billed
        /// (Jim 19:53: "Maybe we do percent of original fee").</summary>
        public double PercentBilledOfOriginal => Math.Abs(OriginalFee) > AnalyticsThresholds.RoundingDollarFloor ? FeeBilledWithUnposted / OriginalFee : 0;

        /// <summary>R25: hours at each person's charge-out rate (Jim 24:52). CAD.</summary>
        public double EarnedFee { get; private set; }

        /// <summary>R25: hours at each person's salary rate - what the job cost KOR. CAD.</summary>
        public double LaborCost { get; private set; }

        /// <summary>R25 (Jim 27:23): billed, unposted invoices included, over the hours at charge-out rates. At 1 the two are the same.
        /// It holds no labour cost, supplier cost or overhead, so it does not say that the job makes money (row 10707).</summary>
        public double BilledToEarned => EarnedFee > AnalyticsThresholds.RoundingDollarFloor ? FeeBilledWithUnposted / EarnedFee : 0;

        /// <summary>R25 (Jim 57:04): billed, unposted invoices included, over the hours at salary rates. Below 1, less has been billed
        /// than those hours cost. It holds no supplier cost or overhead.</summary>
        public double BilledToCost => LaborCost > AnalyticsThresholds.RoundingDollarFloor ? FeeBilledWithUnposted / LaborCost : 0;

        // Third review, 3-30c: a dash only when there is nothing to divide by. Nothing billed against real hours is 0.00, not a dash.
        public string BilledToEarnedText => EarnedFee > AnalyticsThresholds.RoundingDollarFloor ? BilledToEarned.ToString("0.00") : "-";
        public string BilledToCostText => LaborCost > AnalyticsThresholds.RoundingDollarFloor ? BilledToCost.ToString("0.00") : "-";
        public string PercentBilledOfOriginalText => OriginalFee > AnalyticsThresholds.RoundingDollarFloor ? PercentBilledOfOriginal.ToString("0%") : "-";
        public double FeeRemaining => Fee - FeeBilledWithUnposted;
        public double PercentBilled => Math.Abs(Fee) > AnalyticsThresholds.RoundingDollarFloor ? FeeBilled / Fee : 0;
        public double PercentBilledWithUnposted => Math.Abs(Fee) > AnalyticsThresholds.RoundingDollarFloor ? FeeBilledWithUnposted / Fee : 0;
        public bool   HasUnpostedBilling => UnpostedBilling.Has(UnpostedFeeBilled);
        public string PercentBilledText => Math.Abs(Fee) <= AnalyticsThresholds.RoundingDollarFloor ? "—" : PercentBilled.ToString("P0");
        public string PercentBilledWithUnpostedText => Math.Abs(Fee) <= AnalyticsThresholds.RoundingDollarFloor ? "—" : PercentBilledWithUnposted.ToString("P0");
        /// <summary>D08 (row 2451): the ONE percent-to-colour rule, for the grid bars and the Excel cells
        /// (PmToolsExportService). Red from 95% billed, or 100% of a budget burned (<paramref name="isBudgetBurn"/>);
        /// orange from 85%; green from 50%; grey below.</summary>
        internal static string PercentColorHex(double pct, bool isBudgetBurn) => pct switch
        {
            _ when pct >= (isBudgetBurn ? 1.0 : 0.95) => "#DC2626",
            >= 0.85 => "#EA580C",
            >= 0.50 => "#16A34A",
            _ => "#6B7280",
        };

        /// <summary>A bar's fill, 0 to 1.</summary>
        internal static double BarValue(double pct) => System.Math.Min(1.0, System.Math.Max(0.0, pct));

        public string PercentBilledBarColor => PercentColorHex(PercentBilled, isBudgetBurn: false);
        public string PercentBilledWithUnpostedBarColor => PercentColorHex(PercentBilledWithUnposted, isBudgetBurn: false);
        public double PercentBilledBarValue => BarValue(PercentBilled);
        public double PercentBilledWithUnpostedBarValue => BarValue(PercentBilledWithUnposted);

        public string EngPercentText => EngBudget > 0 ? EngPercent.ToString("P0") : "—";
        public string EngPercentBarColor => PercentColorHex(EngPercent, isBudgetBurn: true);
        public double EngPercentBarValue => BarValue(EngPercent);

        public string DraftPercentText => DraftBudget > 0 ? DraftPercent.ToString("P0") : "—";
        public string DraftPercentBarColor => PercentColorHex(DraftPercent, isBudgetBurn: true);
        public double DraftPercentBarValue => BarValue(DraftPercent);

        public double EngBudget { get; private set; }
        public double EngHrs { get; private set; }
        public double RemainingEngHours { get; private set; }
        public double EngPercent { get; private set; }
        public bool IsEngBudgetEstimated { get; private set; }

        public double DraftBudget { get; private set; }
        public double DraftHrs { get; private set; }
        public double RemainingDraftHours { get; private set; }
        public double DraftPercent { get; private set; }
        public bool IsDraftBudgetEstimated { get; private set; }

        /// <summary>Round 3 (Q4): what the row and the workbooks show for remaining hours: budget less hours, or "no budget" (it showed the hours as a negative).</summary>
        public string RemainingEngText => HoursLeftOver.RemainingText(EngBudget, EngHrs);
        public string RemainingDraftText => HoursLeftOver.RemainingText(DraftBudget, DraftHrs);
        public bool IsEngOverBudget => EngBudget > 0 && RemainingEngHours < 0;
        public bool IsDraftOverBudget => DraftBudget > 0 && RemainingDraftHours < 0;

        /// <summary>Third review, 3-30a: no budget is a dash, as in the workbook, never 0.0 with a star.</summary>
        public string EngBudgetDisplay => BudgetText(EngBudget, IsEngBudgetEstimated);
        public string DraftBudgetDisplay => BudgetText(DraftBudget, IsDraftBudgetEstimated);
        private static string BudgetText(double budget, bool estimated) => PercentText.BudgetHours(budget) + (estimated && budget > 0 ? " *" : "");
        /// <summary>D08: one tooltip for both estimated budgets (engineering and drafting were two identical copies).</summary>
        public string BudgetTooltip => $"Estimated — KOR does not budget hours in Deltek. {(BudgetPeerCount >= 3 ? $"Peer-based: median of {BudgetPeerCount} similar projects." : Source.BudgetSource == BudgetSources.TargetRate ? "Fee ÷ the target fee per hour, split between engineering and drafting by the two rates." : "Formula, because fewer than 3 similar closed projects were found.")} {BudgetSources.FeeBasis}";

        public double InspHrs { get; private set; }
        public int TotalInspections { get; private set; }
        public int LastMonthInspections { get; private set; }

        public int BudgetPeerCount { get; private set; }
        public double FeePerHours { get; private set; }
        public double BilledPerHours { get; private set; }
        public double BilledPerHoursWithUnposted { get; private set; }
        /// <summary>Item 1: labour before 2019, so no dollars per hour (HistoricalProjectRow.RateRule); the reason is the cell's tooltip.</summary>
        public bool HoursIncomplete { get; private set; }
        public string? RateReason => HoursIncomplete ? HistoricalProjectRow.RateRule : null;

        public string DeliveryRisk { get; private set; } = "High Confidence";
        public string DeliveryRiskTooltip { get; private set; } = "";
        public DeliveryConfidenceLevel ConfidenceLevel { get; private set; } = DeliveryConfidenceLevel.HighConfidence;

        public FinancialsProjectRow Source { get; private set; } = new();

        public int MeetingPriority
        {
            get => _meetingPriority;
            set
            {
                if (_meetingPriority == value) return;
                _meetingPriority = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(MeetingPriority)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(MeetingPriorityColorHex)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(MeetingPrioritySortKey)));
            }
        }

        /// <summary>Row 2436 (Jim 27 Nov): the Priority column sorts P1 first and blanks last
        /// (ascending), like EmployeeSummaryRow.GradeSortKey; 0 would otherwise sort first.</summary>
        public int MeetingPrioritySortKey => PmToolsViewModel.IsPrioritised(_meetingPriority) ? _meetingPriority : int.MaxValue;

        /// <summary>The row's left stripe, from the one P1-P5 palette; transparent with no priority.</summary>
        public string MeetingPriorityColorHex => PmToolsViewModel.PriorityColorHex(_meetingPriority) ?? "Transparent";

        // Round 52: meeting notes surfaced directly in the PM Groups grid via
        // a row-details editor. Synced from the meeting VM's CurrentProjects in
        // SyncMeetingPrioritiesToRows (same channel as MeetingPriority); user
        // edits write back through WorkloadMeetingPanelViewModel's debounce.
        public string MeetingNotes
        {
            get => _meetingNotes;
            set
            {
                var v = value ?? "";
                if (_meetingNotes == v) return;
                _meetingNotes = v;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(MeetingNotes)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasMeetingNotes)));
            }
        }

        public bool HasMeetingNotes => !string.IsNullOrWhiteSpace(_meetingNotes);

        private ProjectDeadline? _nextDeadline;

        /// <summary>Jim 27 Nov (row 2433): the next deliverable on every job row, from the deadline
        /// map the window reads once from Deltek (WorkloadMeetingPanelViewModel.Deadlines). Set in
        /// SyncMeetingPrioritiesToRows; null when Deltek has nothing dated today or later.</summary>
        public ProjectDeadline? NextDeadline
        {
            get => _nextDeadline;
            set
            {
                if (Equals(_nextDeadline, value)) return;
                _nextDeadline = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(NextDeadline)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(NextDeadlineText)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(NextDeadlineSortKey)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(NextDeadlineTooltip)));
            }
        }

        private int _pastNotCompletedCount;

        /// <summary>Row 2442: deliverables dated in the past and never marked completed in Deltek,
        /// from the same read as <see cref="NextDeadline"/>. A marker in the Next Due cell.</summary>
        public int PastNotCompletedCount
        {
            get => _pastNotCompletedCount;
            set
            {
                if (_pastNotCompletedCount == value) return;
                _pastNotCompletedCount = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(PastNotCompletedCount)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasPastNotCompleted)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(NextDeadlineTooltip)));
            }
        }

        public bool HasPastNotCompleted => _pastNotCompletedCount > 0;

        /// <summary>"Fri 27 Nov  Progress - 60%", worded by ProjectDeadline.</summary>
        public string NextDeadlineText => _nextDeadline is null ? "" : _nextDeadline.DateText + "  " + _nextDeadline.What;

        /// <summary>The Next Due cell's tooltip; null (no tooltip) when there is nothing to say.</summary>
        public string? NextDeadlineTooltip
        {
            get
            {
                var past = ProjectDeadlines.PastNotCompletedText(_pastNotCompletedCount);
                var text = NextDeadlineText;
                if (text.Length == 0 && past.Length == 0) return null;
                if (past.Length == 0) return text;
                return (text.Length == 0 ? "No deadline dated today or later" : text) + "\n" + past + " in Deltek";
            }
        }

        /// <summary>The column sorts on the date, not the text; a job with no deadline sorts last.</summary>
        public DateTime NextDeadlineSortKey => _nextDeadline?.Date ?? DateTime.MaxValue;

        public event PropertyChangedEventHandler? PropertyChanged;

        public static PmProjectRow FromProject(FinancialsProjectRow p, double usdToCadRate)
        {
            var engRemaining = p.EngBudget - p.EngHrs;
            var draftRemaining = p.DraftBudget - p.DraftHrs;
            var dc = p.DeliveryResult ?? DeliveryConfidenceCalculator.Compute(p);
            var level = DeliveryConfidenceCalculator.LevelOf(dc);

            // FX-convert dollar fields for USA-org rows so PmTools rollups don't mix CAD+USD.
            var fx = OrgFx.IsUsaOrg(p.Org) ? usdToCadRate : 1.0;

            return new PmProjectRow
            {
                Source = p,
                Wbs1 = (p.Wbs1 ?? "").Trim(),
                Name = (p.Name ?? "").Trim(),
                Phase = (p.Phase ?? "").Trim(),
                Pm = (p.Pm ?? "").Trim(),
                DraftingManager = (p.DraftingManager ?? "").Trim(),
                ConstructionType = (p.ConstructionType ?? "").Trim(),
                ProjectCategory = (p.ProjectCategory ?? "").Trim(),
                DraftingType = (p.DraftingType ?? "").Trim(),
                Gfa = p.Gfa,
                Fee = p.TotalFee * fx,
                FeeBeforeOverage = p.FeeBeforeOverage * fx,
                ExtraFee = p.ExtraFee * fx,
                EarnedFee = p.EarnedFee * fx,
                LaborCost = (p.EngLaborCost + p.DraftLaborCost + p.InspLaborCost + p.DocPrepLaborCost
                             + p.GenLaborCost + p.AdminLaborCost + p.NonBillLaborCost) * fx,
                FeeBilled = p.FeeBilled * fx,
                UnpostedFeeBilled = p.UnpostedFeeBilled * fx,
                EngBudget = p.EngBudget,
                EngHrs = p.EngHrs,
                RemainingEngHours = engRemaining,
                EngPercent = p.EngBudget == 0 ? 0 : p.EngHrs / p.EngBudget,
                IsEngBudgetEstimated = true,
                DraftBudget = p.DraftBudget,
                DraftHrs = p.DraftHrs,
                RemainingDraftHours = draftRemaining,
                DraftPercent = p.DraftBudget == 0 ? 0 : p.DraftHrs / p.DraftBudget,
                IsDraftBudgetEstimated = true,
                BudgetPeerCount = p.BudgetPeerCount,
                InspHrs = p.InspHrs,
                TotalInspections = p.TotalInspections,
                LastMonthInspections = p.LastMonthInspections,
                FeePerHours = p.FeePerHours * fx,
                BilledPerHours = p.BilledPerHours * fx,
                BilledPerHoursWithUnposted = p.BilledPerHoursWithUnposted * fx,
                HoursIncomplete = p.HoursIncomplete,
                DeliveryRisk = dc.Status,
                DeliveryRiskTooltip = dc.Tooltip,
                ConfidenceLevel = level,
            };
        }
    }
}
