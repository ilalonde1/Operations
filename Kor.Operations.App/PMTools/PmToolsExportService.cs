#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using ClosedXML.Excel;
using Kor.Operations.App.PMTools;
using Kor.Operations.Financials;

namespace Kor.Operations.PMTools
{
    internal static class PmToolsExportService
    {
        // D11 (row 2451): the row writers are shared. The engineering and drafting utilization sheets
        // write one row shape (WriteUtilizationRow); the PM-group and meeting sheets write a job's
        // columns through ONE writer per column (ProjectColumns), each sheet choosing which columns and
        // where by its header list. Pinned against the workbooks the copies wrote: PmToolsExportTests.

        internal static void ExportUtilization(string path, string label, bool isEngineering,
            IReadOnlyList<UtilizationRow>? engRows, IReadOnlyList<DraftUtilizationRow>? draftRows, double usdToCadRate, string basis)
        {
            using var wb = new XLWorkbook();
            var ws = wb.Worksheets.Add($"{label} Utilization");

            WriteTitle(ws, $"{label} Capacity — {DateTime.Now:MMM d, yyyy}", 5, WithRateNote(basis, (isEngineering ? engRows?.Select(r => r.Project.HoursIncomplete) : draftRows?.Select(r => r.Project.HoursIncomplete)) ?? Enumerable.Empty<bool>()));

            string[] headers = isEngineering
                ? new[] { "Project", "Project #", "PM", "Phase", "Const Type", "Fee (CAD)", "% Billed", "Eng Budget", "Eng Hours", "Remaining", "% Used", "Fee/Hrs (CAD)", "Billed/Hrs (CAD)", "Risk" }
                : new[] { "Project", "Project #", "PM", "Phase", "Const Type", "Fee (CAD)", "% Billed", "Draft Budget", "Draft Hours", "Remaining", "% Used", "Fee/Hrs (CAD)", "Billed/Hrs (CAD)", "Risk" };

            WriteHeaderRow(ws, 3, headers);
            ws.SheetView.FreezeRows(3);

            var ri = 4;
            if (isEngineering && engRows is not null)
            {
                foreach (var r in engRows)
                    WriteUtilizationRow(ws, ri++, r.ProjectName, r.Wbs1, r.Pm, r.Phase, r.ConstructionType, r.Fee, r.PercentBilledWithUnposted,
                        r.EngBudget, r.EngHours, r.RemainingEngHours, r.PercentEngUsed, r.Project, r.DeliveryConfidence, usdToCadRate);
            }
            else if (draftRows is not null)
            {
                foreach (var r in draftRows)
                    WriteUtilizationRow(ws, ri++, r.ProjectName, r.Wbs1, r.Pm, r.Phase, r.ConstructionType, r.Fee, r.PercentBilledWithUnposted,
                        r.DraftBudget, r.DraftHours, r.RemainingDraftHours, r.PercentDraftUsed, r.Project, r.DeliveryConfidence, usdToCadRate);
            }

            Finalize(ws, 3, headers.Length);
            wb.SaveAs(path);
        }

        /// <summary>One utilization row; engineering and drafting differ only in which budget, hours,
        /// remaining and burn they pass. The three dollar figures are in CAD, a USA job's converted at the snapshot's rate,
        /// as <see cref="PmProjectRow.FromProject"/> does for the PM-group and meeting sheets.</summary>
        private static void WriteUtilizationRow(IXLWorksheet ws, int ri, string name, string wbs1, string pm, string phase, string constructionType,
            double fee, double pctBilled, double budget, double hours, double remaining, double pctUsed, FinancialsProjectRow project, string risk, double usdToCadRate)
        {
            var fx = OrgFx.IsUsaOrg(project.Org) ? usdToCadRate : 1.0;
            ws.Cell(ri, 1).Value = name;
            ws.Cell(ri, 2).Value = wbs1;
            ws.Cell(ri, 3).Value = pm;
            ws.Cell(ri, 4).Value = phase;
            ws.Cell(ri, 5).Value = constructionType;
            WriteNumber(ws.Cell(ri, 6), fee * fx, Money);
            // Second look, F14: no fee, no billed share: a dash in no colour, as the row below does for a job with no budget.
            WritePctCell(ws.Cell(ri, 7), pctBilled, HasFee(fee));
            WriteBudgetCell(ws.Cell(ri, 8), budget, true);
            WriteNumber(ws.Cell(ri, 9), hours, Hours);
            WriteRemaining(ws.Cell(ri, 10), budget, hours);
            // P2 (round 2): with no budget there is no "% used": a dash, not 0%. Third review, 3-13b: a negative budget is none, as in its own cell.
            WritePctCell(ws.Cell(ri, 11), pctUsed, budget > 0, isBudgetBurn: true);
            WriteRate(ws.Cell(ri, 12), project.FeePerHours * fx, project.HoursIncomplete);
            WriteRate(ws.Cell(ri, 13), project.BilledPerHoursWithUnposted * fx, project.HoursIncomplete);
            WriteRiskCell(ws.Cell(ri, 14), risk);
        }

        internal static void ExportPmGroups(string path, IReadOnlyList<PmGroupViewModel> groups, string basis, bool byDraftingManager = false, bool byDrafter = false)
        {
            using var wb = new XLWorkbook();
            // Spec R14: when the screen is grouped by drafting manager, say so - the group name
            // in column 1 is then a drafting manager, not a PM.
            var groupLabel = byDrafter ? "Drafter Groups" : byDraftingManager ? "Drafting Mgr Groups" : "PM Groups";
            var ws = wb.Worksheets.Add(groupLabel);

            basis += RepeatedJobsNote(groups);   // row 10571, item 10: before the rate note, which ends the line
            WriteTitle(ws, $"{groupLabel} — {DateTime.Now:MMM d, yyyy}", 5, WithRateNote(basis, JobsOnce(groups)));

            string[] headers = { byDrafter ? "Group (Drafter, last 4 weeks)" : byDraftingManager ? "Group (Drafting Mgr)" : "PM", "Project #", "Project Name", "Phase", "Const Type", "Category", "Draft Type",
                                  "Fee (CAD)", "% Billed", "Unbilled (CAD)",
                                  "Drafting Mgr", "Eng Budget", "Eng Hrs", "Eng %", "Eng Remaining",
                                  "Draft Budget", "Draft Hrs", "Draft %", "Draft Remaining",
                                  "Insp", "Fee/Hrs (CAD)", "Billed/Hrs (CAD)", "Delivery Risk" };

            WriteHeaderRow(ws, 3, headers);
            ws.SheetView.FreezeRows(3);

            var ri = 4;
            foreach (var group in groups)
            {
                GroupRow(ws, ri, headers.Length);
                ws.Cell(ri, 1).Value = group.PmName;
                ws.Cell(ri, 2).Value = $"{group.ProjectCount} projects";
                ws.Cell(ri, 3).Value = group.PrioritisedSummary;
                WriteNumber(ws.Cell(ri, 8), group.TotalFee, Money);
                WriteNumber(ws.Cell(ri, 10), group.TotalUnbilled, Money);
                WriteNumber(ws.Cell(ri, 12), group.TotalEngBudget, Hours);
                WriteNumber(ws.Cell(ri, 13), group.TotalEngHrs, Hours);
                WriteNumber(ws.Cell(ri, 16), group.TotalDraftBudget, Hours);
                WriteNumber(ws.Cell(ri, 17), group.TotalDraftHrs, Hours);
                WriteGroupRisk(ws.Cell(ri, 23), group);
                ri++;

                foreach (var p in group.Projects)
                {
                    ws.Cell(ri, 1).Value = "";   // column 1 is the group's, blank on its jobs
                    WriteProjectColumns(ws, ri, headers, p, fromColumn: 2);
                    ri++;
                }
            }

            Finalize(ws, 3, headers.Length);
            wb.SaveAs(path);
        }

        internal static void ExportMeeting(string path, string dateLabel,
            IReadOnlyList<PmGroupViewModel> groups,
            IReadOnlyDictionary<string, WorkloadMeetingProjectRow> priorityByWbs1,
            string? overallNotes,
            string basis,
            bool byDraftingManager = false,
            bool byDrafter = false)
        {
            using var wb = new XLWorkbook();
            var ws = wb.Worksheets.Add("Workload Meeting");

            basis += RepeatedJobsNote(groups);   // row 10571, item 10
            WriteTitle(ws, $"Workload Meeting — {dateLabel}", 6, WithRateNote(basis, JobsOnce(groups)));

            string[] headers = { "Priority", "Project #", "Project Name", "PM", "Phase", "Const Type",
                                  "Fee (CAD)", "% Billed", "Unbilled (CAD)",
                                  "Drafting Mgr", "Eng %", "Eng Remaining", "Draft %", "Draft Remaining",
                                  "Fee/Hrs (CAD)", "Billed/Hrs (CAD)", "Delivery Risk", "Notes" };
            // Third review, 3-31a: the group's name stands in the PM column, over its jobs' PMs; when the groups are not PMs the heading says so.
            WriteHeaderRow(ws, 3, headers.Select(h => h != "PM" ? h : byDrafter ? "Drafter, last 4 weeks (group) / PM (job)"
                : byDraftingManager ? "Drafting Mgr (group) / PM (job)" : h).ToArray());
            ws.SheetView.FreezeRows(3);

            var ri = 4;
            foreach (var group in groups)
            {
                GroupRow(ws, ri, headers.Length);
                ws.Cell(ri, 4).Value = group.PmName;
                ws.Cell(ri, 2).Value = $"{group.ProjectCount} projects";
                WriteNumber(ws.Cell(ri, 7), group.TotalFee, Money);
                WriteNumber(ws.Cell(ri, 9), group.TotalUnbilled, Money);
                WriteGroupRisk(ws.Cell(ri, 17), group);
                ri++;

                foreach (var p in group.Projects)
                {
                    priorityByWbs1.TryGetValue(p.Wbs1, out var mp);
                    if (mp is not null && PmToolsViewModel.IsPrioritised(mp.Priority))
                    {
                        var pCell = ws.Cell(ri, 1);
                        pCell.Value = mp.PriorityLabel;
                        pCell.Style.Font.Bold = true;
                        pCell.Style.Font.FontColor = XLColor.White;
                        pCell.Style.Fill.BackgroundColor = PriorityBg(mp.Priority);
                        pCell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                    }

                    WriteProjectColumns(ws, ri, headers, p, fromColumn: 2);

                    // A P0 job (row 2440) keeps its note here, with no priority cell.
                    if (mp is not null && !string.IsNullOrWhiteSpace(mp.Notes))
                    {
                        var notesCell = ws.Cell(ri, 18);
                        notesCell.Value = mp.Notes;
                        notesCell.Style.Alignment.WrapText = true;
                    }

                    ri++;
                }
            }

            if (!string.IsNullOrWhiteSpace(overallNotes))
            {
                ri += 1;
                var lbl = ws.Cell(ri, 1);
                lbl.Value = "Overall Notes:";
                lbl.Style.Font.Bold = true;
                ws.Range(ri, 1, ri, 2).Merge();

                ri++;
                var nCell = ws.Cell(ri, 1);
                nCell.Value = overallNotes;
                nCell.Style.Alignment.WrapText = true;
                ws.Range(ri, 1, ri, headers.Length).Merge();
            }

            Finalize(ws, 3, headers.Length);
            ws.Column(18).Width = 50;
            wb.SaveAs(path);
        }

        /// <summary>D11: each job column written by ONE writer, found by its header. A sheet lists the
        /// headers it has; headers with no writer here (Priority, Notes, the group column) are the sheet's own.</summary>
        private static readonly Dictionary<string, Action<IXLCell, PmProjectRow>> ProjectColumns = new(StringComparer.Ordinal)
        {
            ["Project #"] = (c, p) => c.Value = p.Wbs1,
            ["Project Name"] = (c, p) => c.Value = p.Name,
            ["PM"] = (c, p) => c.Value = p.Pm,
            ["Phase"] = (c, p) => c.Value = p.Phase,
            ["Const Type"] = (c, p) => c.Value = p.ConstructionType,
            ["Category"] = (c, p) => c.Value = p.ProjectCategory,
            ["Draft Type"] = (c, p) => c.Value = p.DraftingType,
            ["Fee (CAD)"] = (c, p) => WriteNumber(c, p.Fee, Money),
            ["% Billed"] = (c, p) => WritePctCell(c, p.PercentBilledWithUnposted, HasFee(p.Fee)),
            ["Unbilled (CAD)"] = (c, p) => WriteNumber(c, p.FeeRemaining, Money, redWhenNegative: true),
            ["Drafting Mgr"] = (c, p) => c.Value = p.DraftingManager,
            ["Eng Budget"] = (c, p) => WriteBudgetCell(c, p.EngBudget, p.IsEngBudgetEstimated),
            ["Eng Hrs"] = (c, p) => WriteNumber(c, p.EngHrs, Hours),
            ["Eng %"] = (c, p) => WritePctCell(c, p.EngPercent, p.EngBudget > 0, isBudgetBurn: true),
            ["Eng Remaining"] = (c, p) => WriteRemaining(c, p.EngBudget, p.EngHrs),
            ["Draft Budget"] = (c, p) => WriteBudgetCell(c, p.DraftBudget, p.IsDraftBudgetEstimated),
            ["Draft Hrs"] = (c, p) => WriteNumber(c, p.DraftHrs, Hours),
            ["Draft %"] = (c, p) => WritePctCell(c, p.DraftPercent, p.DraftBudget > 0, isBudgetBurn: true),
            ["Draft Remaining"] = (c, p) => WriteRemaining(c, p.DraftBudget, p.DraftHrs),
            ["Insp"] = (c, p) => WriteNumber(c, p.InspHrs, Hours),
            ["Fee/Hrs (CAD)"] = (c, p) => WriteRate(c, p.FeePerHours, p.HoursIncomplete),
            ["Billed/Hrs (CAD)"] = (c, p) => WriteRate(c, p.BilledPerHoursWithUnposted, p.HoursIncomplete),
            ["Delivery Risk"] = (c, p) => WriteRiskCell(c, p.DeliveryRisk),
        };

        private static void WriteProjectColumns(IXLWorksheet ws, int row, string[] headers, PmProjectRow p, int fromColumn)
        {
            for (var col = fromColumn; col <= headers.Length; col++)
                if (ProjectColumns.TryGetValue(headers[col - 1], out var write))
                    write(ws.Cell(row, col), p);
        }

        private const string Money = "$#,##0";
        private const string Hours = "0.0";
        private const string Percent = "0%";
        private static bool HasFee(double fee) => Math.Abs(fee) > AnalyticsThresholds.RoundingDollarFloor;

        /// <summary>The text of a dollars-per-hour cell on a job left out by HistoricalProjectRow.RateRule: a dash and the reason.</summary>
        internal const string NoRateText = "— (labour before 1 January 2019: those hours are not in Deltek)";
        private static void WriteRate(IXLCell cell, double value, bool hoursIncomplete)
        {
            if (hoursIncomplete) cell.Value = NoRateText; else WriteNumber(cell, value, Money);
        }

        /// <summary>Round 3 (Q4): one job's remaining hours as the screen shows them: budget less hours (red when over), or "no budget"
        /// (HoursLeftOver, the one rule; it wrote the hours of a job with no budget as a negative).</summary>
        internal static void WriteRemaining(IXLCell cell, double budget, double hours)
        {
            if (budget > 0) WriteNumber(cell, budget - hours, Hours, redWhenNegative: true);
            else cell.Value = HoursLeftOver.NoBudgetText;
        }

        private static void WriteNumber(IXLCell cell, double value, string format, bool redWhenNegative = false)
        {
            cell.Value = value;
            cell.Style.NumberFormat.Format = format;
            if (redWhenNegative && value < 0)
            {
                cell.Style.Font.FontColor = XLColor.FromHtml("#DC2626");
                cell.Style.Font.Bold = true;
            }
        }

        private static IXLRange GroupRow(IXLWorksheet ws, int row, int columns)
        {
            var sumRow = ws.Range(row, 1, row, columns);
            sumRow.Style.Fill.BackgroundColor = XLColor.FromHtml("#EFF6FF");
            sumRow.Style.Font.Bold = true;
            return sumRow;
        }

        /// <summary>The line under the title of a jobs workbook: which jobs and which currency. One wording for the PM Tools and the
        /// Financials exports.</summary>
        internal static string Basis(bool? hotList, int jobs, double usdToCadRate, int? listed = null, string filter = "", string fxNote = "")
        {
            var scope = ScopeLine(hotList, jobs);
            if (scope.Length > 0) scope += " ";
            // B3 (row 10464, 21 Dec): a filtered list said "All active jobs: 4" over one row. It now says the filter and both counts.
            if (scope.Length > 0 && listed is int n && (filter.Length > 0 || n != jobs))
                scope += $"Filtered{(filter.Length > 0 ? $" ({filter})" : "")}: {n:N0} of the {jobs:N0} job{(jobs == 1 ? "" : "s")} in scope listed here. ";
            // Row 10572: with the snapshot's rate note, the line names the year, the rate and, for a provisional one, the days it rests on
            // and the last date (FxRates.PositionNote); without one (no snapshot yet) it says what the rate is in general words.
            if (fxNote.Length > 0) return scope + "Amounts in CAD; " + fxNote;
            return $"{scope}Amounts in CAD; US jobs converted at {usdToCadRate.ToString("0.######", System.Globalization.CultureInfo.InvariantCulture)} CAD per USD, the current year's rate (the Financials window names it and what it rests on).";
        }

        /// <summary>Round 1, 18: which jobs the figures cover. The one wording for both PM Tools windows, the Financials window's
        /// exports and every PM Tools workbook.</summary>
        internal static string ScopeLine(bool? hotList, int jobs) => hotList switch
        {
            null => "",
            true => $"Deltek hot list only: {jobs:N0} job{(jobs == 1 ? "" : "s")}, not every active job.",
            false => $"All active jobs: {jobs:N0}.",
        };

        /// <summary>B3: the filters in force, in words ("PM Sam, risk Critical"); empty when none. "All" and blank are no filter.</summary>
        internal static string FilterWords(params (string Name, string? Value)[] filters)
            => string.Join(", ", filters.Where(f => !string.IsNullOrWhiteSpace(f.Value) && !string.Equals(f.Value!.Trim(), "All", StringComparison.OrdinalIgnoreCase))
                .Select(f => $"{f.Name} {f.Value!.Trim()}"));

        /// <summary>Each job of the groups once: grouped by drafter, a job stands under every drafter who worked on it.</summary>
        private static IEnumerable<bool> JobsOnce(IReadOnlyList<PmGroupViewModel> groups)
            => groups.SelectMany(g => g.Projects).DistinctBy(p => p.Wbs1, System.StringComparer.OrdinalIgnoreCase).Select(p => p.HoursIncomplete);

        /// <summary>The sheet's basis line with the pre-2019 labour rule and how many of its jobs the two dollars-per-hour columns leave out
        /// (HistoricalProjectRow.RateRule; waits for Ian's yes).</summary>
        internal static string WithRateNote(string basis, IEnumerable<bool> hoursIncomplete)
        {
            var all = hoursIncomplete.ToList();
            return (basis + " " + HistoricalProjectRow.RateNote(all.Count(x => x), all.Count)).Trim();
        }

        internal static void WriteTitle(IXLWorksheet ws, string title, int mergeColumns, string basis)
        {
            var cell = ws.Cell(1, 1);
            cell.Value = title;
            cell.Style.Font.Bold = true;
            cell.Style.Font.FontSize = 14;
            ws.Range(1, 1, 1, mergeColumns).Merge();
            // Round 1, 27: which jobs and which currency, in the blank line above the headings (merged, so it does not
            // widen the first column).
            ws.Cell(2, 1).Value = basis;
            ws.Cell(2, 1).Style.Font.Italic = true;
            ws.Range(2, 1, 2, BasisColumns).Merge();
        }

        /// <summary>The columns the basis line under a title is merged over.</summary>
        internal const int BasisColumns = 14;

        /// <summary>Row 10571, item 9: the basis line wraps and its row is high enough to show it whole (it ran on one line and was cut
        /// at the fourteenth column). Called once the columns have their widths; Excel does not fit a merged row by itself.</summary>
        internal static void FitBasis(IXLWorksheet ws)
        {
            var note = ws.Cell(2, 1);
            note.Style.Alignment.WrapText = true;
            note.Style.Alignment.Vertical = XLAlignmentVerticalValues.Top;
            var width = Enumerable.Range(1, BasisColumns).Sum(c => ws.Column(c).Width);
            ws.Row(2).Height = 15 * (Math.Ceiling(note.GetString().Length / Math.Max(width, 1)) + 1);
        }

        /// <summary>Row 10571, item 10: grouped by drafter, a job stands under every drafter with time on it, so it is listed more
        /// than once and the groups' totals add up to more than the jobs do. The sheet says how many; empty when no job repeats.</summary>
        internal static string RepeatedJobsNote(IReadOnlyList<PmGroupViewModel> groups)
        {
            var perJob = groups.SelectMany(g => g.Projects.Select(p => p.Wbs1).Distinct(StringComparer.OrdinalIgnoreCase))
                .GroupBy(w => w, StringComparer.OrdinalIgnoreCase).ToList();
            var repeated = perJob.Count(g => g.Count() > 1);
            return repeated == 0 ? ""
                : $" {repeated:N0} of the {perJob.Count:N0} job{(perJob.Count == 1 ? "" : "s")} here {(repeated == 1 ? "is" : "are")} listed under more than one group, once for each person with time on {(repeated == 1 ? "it" : "them")}: add the jobs, not the group totals, or {(repeated == 1 ? "it is" : "they are")} counted more than once.";
        }

        private static void WriteHeaderRow(IXLWorksheet ws, int row, string[] headers)
        {
            for (var c = 0; c < headers.Length; c++)
            {
                var cell = ws.Cell(row, c + 1);
                cell.Value = headers[c];
                cell.Style.Font.Bold = true;
                cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#F3F4F6");
                cell.Style.Border.BottomBorder = XLBorderStyleValues.Thin;
                cell.Style.Border.BottomBorderColor = XLColor.FromHtml("#E5E7EB");
            }
        }

        private static void Finalize(IXLWorksheet ws, int headerRow, int columnCount)
        {
            var lastRow = ws.LastRowUsed()?.RowNumber() ?? headerRow;
            ws.Range(headerRow, 1, lastRow, columnCount).SetAutoFilter();
            ws.Columns(1, columnCount).AdjustToContents();
            FitBasis(ws);
        }

        /// <summary>Second look, F14: a figure there is nothing to measure is a dash, as on the screens. The cell holds text: a sum leaves it
        /// out and a sort puts it after the numbers; the numbers in the column stay numbers.</summary>
        internal static void WriteDash(IXLCell cell)
        {
            cell.Value = UtilizationRow.NoBudgetDash;
            cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
        }

        private static void WriteBudgetCell(IXLCell cell, double budget, bool isEstimated)
        {
            if (budget <= 0) { WriteDash(cell); return; }   // second look, F14: a dash beside "no budget" (PercentText.BudgetHours), never 0.0
            cell.Value = budget;
            cell.Style.NumberFormat.Format = Hours;
            if (isEstimated)
            {
                cell.Style.Font.FontColor = XLColor.FromHtml("#7C3AED");
                cell.Style.Font.Italic = true;
            }
        }

        /// <summary>Third review, 3-13a: the share itself, shown as a whole percent, so Excel can average and sort it (it was text).
        /// With nothing to be a share of (<paramref name="hasBase"/>) it is a dash.</summary>
        private static void WritePctCell(IXLCell cell, double pct, bool hasBase, bool isBudgetBurn = false)
        {
            if (!hasBase) { WriteDash(cell); return; }
            WriteNumber(cell, pct, Percent);
            cell.Style.Font.Bold = true;
            cell.Style.Font.FontColor = XLColor.White;
            // D08: the grid bars' rule (PmProjectRow.PercentColorHex), not a copy of its thresholds.
            cell.Style.Fill.BackgroundColor = XLColor.FromHtml(PmProjectRow.PercentColorHex(pct, isBudgetBurn));
            cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        }

        private static void WriteRiskCell(IXLCell cell, string risk) => WriteRiskCell(cell, risk, risk);

        /// <summary><paramref name="text"/> in the colour of <paramref name="risk"/>, a delivery risk level.</summary>
        private static void WriteRiskCell(IXLCell cell, string text, string risk)
        {
            cell.Value = text;
            if (risk == DeliveryConfidenceCalculator.NoBudgetStatus) return;   // not rated: no colour
            cell.Style.Font.Bold = true;
            cell.Style.Font.FontColor = XLColor.White;
            cell.Style.Fill.BackgroundColor = RiskColor(risk);
            cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        }

        private static void WriteGroupRisk(IXLCell cell, PmGroupViewModel group)
        {
            var atRiskOrCriticalCount = group.AtRiskOrCriticalCount;
            if (atRiskOrCriticalCount > 0)
                WriteRiskCell(cell, $"{atRiskOrCriticalCount} at risk", "At Risk");   // the colour is the level's: "2 at risk" is no level, and was filled green
            else if (group.NothingRated)
                cell.Value = DeliveryConfidenceCalculator.NoBudgetStatus;
            else if (group.WatchCount > 0)   // third review, 3-31d: jobs on Watch are not "Healthy"
                WriteRiskCell(cell, $"{group.WatchCount} on watch", "Watch");
            else
            {
                cell.Value = "Healthy";
                cell.Style.Font.FontColor = XLColor.FromHtml("#166534");
            }
        }

        private static XLColor RiskColor(string risk) => risk switch
        {
            "Critical" => XLColor.FromHtml("#DC2626"),
            "At Risk" => XLColor.FromHtml("#EA580C"),
            "Watch" => XLColor.FromHtml("#D97706"),
            _ => XLColor.FromHtml("#16A34A"),
        };

        private static XLColor PriorityBg(int p)
            => PmToolsViewModel.PriorityColorHex(p) is { } hex ? XLColor.FromHtml(hex) : XLColor.NoColor;
    }
}
