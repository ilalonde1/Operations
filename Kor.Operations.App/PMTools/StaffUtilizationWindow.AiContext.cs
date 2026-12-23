#nullable enable
using System;
using System.Globalization;
using System.Linq;
using System.Text;
using Kor.Operations.Services;

namespace Kor.Operations.PMTools
{
    /// <summary>
    /// <see cref="IAiContextProvider"/> implementation for the Staff
    /// Utilization window. Pushes the currently-loaded per-employee rows +
    /// the active search filter so AI sees what the user is looking at when
    /// they ask "who is underutilized" / "who is at risk of burnout".
    ///
    /// Pre-Batch 102 this window hosted an AiQueryPanel without ever
    /// registering a provider — Claude received only the global firmwide
    /// context (FirmContextProvider) and silently answered staff-utilization
    /// questions blind. The AiPanelContextProviderTests static gate now
    /// catches this category of gap so it cannot recur.
    ///
    /// Methodology stays on the MCP server (system prompt + get_utilization
    /// / get_employee_utilization tool descriptions) per the Batch 92c
    /// trim — this provider only pushes ON-SCREEN DATA.
    /// </summary>
    public partial class StaffUtilizationWindow : IAiContextProvider
    {
        string IAiContextProvider.ProviderName => $"Staff Utilization ({(_shownPeriod ?? _period).Span})"; // D42: the period on screen

        bool IAiContextProvider.HasData => _rows.Count > 0;

        string IAiContextProvider.BuildContext()
        {
            // Snapshot once. BuildContext runs on AppAiContextBuilder's worker thread; LoadAsync and the search box run
            // on the UI thread, which replaces these arrays (never edits them) (Codex audit Batch 102, finding #2).
            // D45 (Codex 20 Dec): the rows the search box leaves visible, not every loaded row; the count of all
            // loaded rows is said beside it.
            return BuildContextText(_visible, _rows.Count);
        }

        /// <summary>The context text for the rows on screen (<paramref name="visible"/>) out of
        /// <paramref name="loadedCount"/> loaded.</summary>
        internal static string BuildContextText(System.Collections.Generic.IReadOnlyList<StaffUtilizationRow> visible, int loadedCount)
        {
            var rows = visible.ToArray();
            if (rows.Length == 0)
                return loadedCount == 0 ? "No staff utilization rows loaded." : $"No rows match the search ({loadedCount} loaded).";

            var ic = CultureInfo.InvariantCulture;
            var sb = new StringBuilder(capacity: 4096);

            // ── Summary of the rows in view ─────────────────────────────
            var headcount = rows.Length;
            var measured = rows.Where(r => r.UtilizationPct.HasValue).ToArray();
            string Pct(double? v) => v?.ToString("P0", ic) ?? "n/a";   // nobody measured is unknown, not 0%
            var avgUtil = Pct(measured.Average(r => r.UtilizationPct));
            var avgBillable = Pct(rows.Average(r => r.BillablePct));   // Average skips the people with nothing logged
            var totalOt = rows.Sum(r => r.PeriodOvtHrs);
            var lowCount = rows.Count(r => r.Status == "Low");
            var highCount = rows.Count(r => r.Status == "High");
            var normalCount = rows.Count(r => r.Status == "Normal");
            var noTime = rows.Count(r => r.Status == "No time");
            var onLeave = rows.Count(r => r.Status == "On leave");
            var newHire = rows.Count(r => r.Status == "New hire");   // row 10572 (review 6657): it was left out, so the mix did not add up to the headcount

            sb.AppendFormat(ic,
                "Window: " + rows[0].PeriodSpan + " (tkDetail). Headcount in view: {0} (of {1} loaded). " +
                "Avg hours vs target {2} (hours worked / the 37.5 h week, leave out; NOT utilization, which is the billable share), avg billable {3}. Status mix: {4} High / {5} Normal / {6} Low / {7} On leave / {10} New hire / {8} No time. " +
                "Total OT hours across the team: {9:N1}.",
                headcount, loadedCount, avgUtil, avgBillable,
                highCount, normalCount, lowCount, onLeave, noTime, totalOt, newHire).AppendLine();
            sb.AppendLine();

            // ── Per-employee detail ─────────────────────────────────────
            // Cap to keep prompt budget bounded; sort by utilization desc so
            // the highest-loaded staff appear first.
            sb.AppendLine("--- PER-EMPLOYEE (sorted by Hours vs Target % desc) ---");
            var ordered = rows
                .OrderByDescending(r => r.UtilizationPct ?? -1)
                .Take(150)
                .ToList();

            foreach (var r in ordered)
            {
                sb.AppendFormat(ic,
                    "  {0} | " + r.PeriodShortLabel + " avg {1} hrs/wk | Hours vs target {2} ({3}) | Leave {9:N1} h | Billable {4} | " +   // row 10572: the average as the grid shows it
                    "OT " + r.PeriodShortLabel + " {5:N1} | Projects {6} | Cost/billable-hr {7} | Trend {8}",
                    r.EmployeeName,
                    r.PeriodAvgText, Pct(r.UtilizationPct), r.Status,
                    r.BillablePct.HasValue ? $"{Pct(r.BillablePct)} ({r.BillableStatus})" : "n/a",
                    r.PeriodOvtHrs, r.ProjectCount,
                    r.CostPerBillableHr is double cost ? "$" + cost.ToString("N0", ic) : "n/a", r.Trend, r.LeaveHrs).AppendLine();
            }

            if (rows.Length > ordered.Count)
            {
                sb.AppendFormat(ic, "  …and {0} more not listed (cap = 150).", rows.Length - ordered.Count)
                  .AppendLine();
            }

            return sb.ToString();
        }

        string IAiContextProvider.BuildLocalContext()
        {
            // The window has a single user-controllable scope knob — the search
            // box, which filters the visible rows. Surface it so AI's "look at
            // who's underutilized" answer reflects the slice, not the full list.
            var q = (SearchBox.Text ?? "").Trim();
            if (q.Length == 0) return "";
            return $"User is filtering the Staff Utilization grid by: \"{q}\". " +
                   "Only rows matching that text on EmployeeName / Status / Trend are visible.";
        }
    }
}
