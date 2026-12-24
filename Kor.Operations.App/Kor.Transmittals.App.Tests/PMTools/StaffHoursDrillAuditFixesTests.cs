#nullable enable
using System;
using System.Linq;
using Kor.Operations.PMTools;
using Xunit;

namespace Kor.Operations.App.Tests.PMTools;

/// <summary>
/// Codex Financials audit, 20 Dec 2026 (board row 10467): D43 on the Staff Utilization drill-downs.
/// Covers: the weekly bucketing both drills share (gaps, partial weeks, the window's bounds), the summary lines.
/// Does NOT cover: the drill SQL against Deltek (read in code), the windows themselves (WPF, read in code).
/// A same-class fault it would miss: a drill window that passes the wrong start or end to the bucketing.
/// </summary>
public sealed class StaffHoursDrillAuditFixesTests
{
    // Fri 18 Dec 2026; a 4-week window is [Sat 21 Nov, Sat 19 Dec): Mondays 16 Nov (partial), 23 Nov, 30 Nov, 7 Dec, 14 Dec (partial).
    private static readonly DateTime Start = new(2026, 11, 21);
    private static readonly DateTime End = new(2026, 12, 19);

    [Fact]
    public void D43_TheWeeksCoverTheWholeWindow_AnEmptyWeekIsShown_AndTheHoursReconcile()
    {
        // 10 hours on the job: 4 in the week of 23 Nov, 6 in the week of 7 Dec; nothing in the week of 30 Nov.
        // A line dated after the window must not be counted.
        var days = new[]
        {
            (new DateTime(2026, 11, 25), 4.0, 0.0),
            (new DateTime(2026, 12, 9), 5.0, 1.0),
            (new DateTime(2026, 12, 20), 8.0, 0.0),
        };
        var weeks = WeekDetailRow.ByWeek(days, Start, End, compareWithTarget: true);

        Assert.Equal(10.0, weeks.Sum(w => w.TotalHrs), 6);
        Assert.Contains(weeks, w => w.WeekStart == new DateTime(2026, 11, 30) && w.TotalHrs == 0);
        // Five weeks, most recent first.
        Assert.Equal(new[] { 14, 7, 30, 23, 16 }, weeks.Select(w => w.WeekStart.Day));
    }

    [Fact]
    public void D43_APartialWeekIsMarked_AndNotComparedWithAFullWeek()
    {
        var days = new[] { (new DateTime(2026, 12, 18), 7.5, 0.0) };
        var weeks = WeekDetailRow.ByWeek(days, Start, End, compareWithTarget: true);
        var last = weeks.First();
        Assert.True(last.IsPartial);
        Assert.Contains("partial", last.VsTargetDisplay);
        Assert.Equal("OnTarget", last.VsTargetStatus); // not "Under" for 30 hours short of a week it never had
        var full = weeks.Single(w => w.WeekStart == new DateTime(2026, 12, 7));
        Assert.False(full.IsPartial);
        Assert.Equal("Under", full.VsTargetStatus);
    }

    [Fact]
    public void D43_TheAverageReadsAsADecimal_NotALiteral1()
    {
        var row = new StaffUtilizationRow { PeriodShortLabel = "4-Wk", PeriodHrs = 150, PeriodAvg = 37.5, Status = "High" };
        var text = StaffHoursDetailWindow.BuildSummary(row);
        Assert.Contains("Avg: 37.5 hrs/wk", text);
    }

    [Fact]
    public void D43_TheProjectDrillSaysThePeriodItCovers_NotTwelveWeeks()
    {
        var staff = new StaffUtilizationRow { PeriodShortLabel = "4-Wk", PeriodSpan = "the last 4 weeks" };
        var project = new ProjectDetailRow { Wbs1 = "30001", Phase = "CD", TotalHrs = 10, PctOfTotal = 0.1 };
        var text = ProjectWeekDrillDownWindow.BuildSummary(project, staff);
        Assert.DoesNotContain("12 wk", text);
        Assert.Contains("the last 4 weeks", text);
        Assert.EndsWith(" of total", text, StringComparison.Ordinal);
        project.PctOfTotal = null;   // the person's hours net to nothing: no share, and no bare "of total"
        Assert.EndsWith("hrs over the last 4 weeks", ProjectWeekDrillDownWindow.BuildSummary(project, staff), StringComparison.Ordinal);
    }
}
