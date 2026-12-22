#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Kor.Operations.PMTools;
using Xunit;

namespace Kor.Operations.App.Tests.PMTools;

/// <summary>
/// Codex Financials audit, 20 Dec 2026 (board row 10467): D44 on the staff calendar.
/// Covers: one day's totals and billable share from its entries, with the billable hours the query reads using
/// the parent grid's test (labour code not admin / non-billable, WBS1 a real job), signed corrections, bar widths.
/// Does NOT cover: the calendar SQL against Deltek (read in code), the drawing.
/// A same-class fault it would miss: the SQL's billable CASE drifting from the parent grid's (shape-tested only there).
/// </summary>
public sealed class CalendarHeatmapAuditFixesTests
{
    [Fact]
    public void D44_AdminOnARealJobAndA99CodeAreNotBillable_AndCorrectionsNet()
    {
        var entries = new List<DayProjectEntry>
        {
            new() { Wbs1 = "30001", ProjectName = "Job A", Hours = 8, BillableHours = 8 },
            new() { Wbs1 = "30002", ProjectName = "Job B", Hours = -2, BillableHours = -2 },   // a correction
            new() { Wbs1 = "30003", ProjectName = "Job C admin", Hours = 1, BillableHours = 0 }, // admin labour code on a job
            new() { Wbs1 = "99000-01", ProjectName = "Overhead", Hours = 1, BillableHours = 0 },
        };
        var cell = new CalendarDayCell();
        cell.Fill(entries, maxProjectHours: 8);

        Assert.Equal(8.0, cell.TotalHours, 6);                 // 8 - 2 + 1 + 1
        Assert.Equal(6.0 / 8.0, cell.BillablePct, 6);          // billable 8 - 2 = 6 of 8
        Assert.True(entries.Single(e => e.Wbs1 == "30003").IsOverhead);
        Assert.True(entries.Single(e => e.Wbs1 == "99000-01").IsOverhead);
        Assert.All(cell.Segments, s => Assert.True(s.WidthPx >= 0 && s.Proportion >= 0, s.Wbs1));
        Assert.True(cell.BillableBarWidth >= 0 && cell.UnbillableBarWidth >= 0);
        Assert.StartsWith(0.75.ToString("P0"), cell.BillablePctLabel, StringComparison.Ordinal);
    }

    /// <summary>Row 10464: +4 and -4 on one day net to 0 hours, so there is no share to give: a dash, not "0% billable".</summary>
    [Fact]
    public void ADayWhoseHoursNetToZero_ShowsADash()
    {
        var cell = new CalendarDayCell();
        cell.Fill(new List<DayProjectEntry>
        {
            new() { Wbs1 = "30001", ProjectName = "A", Hours = 4, BillableHours = 4 },
            new() { Wbs1 = "30002", ProjectName = "B", Hours = -4, BillableHours = -4 },
        }, maxProjectHours: 8);
        Assert.StartsWith("—", cell.BillablePctLabel, StringComparison.Ordinal);
        Assert.DoesNotContain("%", cell.BillablePctLabel, StringComparison.Ordinal);
    }
}
