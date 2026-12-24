#nullable enable
using System;
using System.Linq;
using System.Text.RegularExpressions;
using Kor.Operations.PMTools;
using Xunit;

namespace Kor.Operations.App.Tests.PMTools;

/// <summary>
/// Codex Financials audit, 20 Dec 2026 (board row 10467): D40, D41 and D45 on the Staff Utilization grid.
/// Covers: the date windows the query is given (counted date by date), the query's shape (upper bound, one
/// company row per person, roster first, real jobs counted, leave read), and the row arithmetic.
/// Does NOT cover: what Deltek returns for the query (no fake for tkDetail; read in code), the grid's look.
/// A same-class fault it would miss: a parameter added to the SQL in a different order than the window binds it.
/// </summary>
public sealed class StaffUtilizationAuditFixesTests
{
    private static readonly DateTime AsOf = new(2026, 12, 18, 15, 30, 0);

    private static int CountDates(DateTime start, DateTime? endBefore)
    {
        // One hour on every date from well before the year to tomorrow (a future-dated entry).
        var n = 0;
        for (var d = AsOf.Date.AddDays(-400); d <= AsOf.Date.AddDays(1); d = d.AddDays(1))
            if (d >= start && (endBefore == null || d < endBefore.Value))
                n++;
        return n;
    }

    [Fact]
    public void D40_TheWindowsHoldExactly7_28_84AndTheYearToDateDays_AndNeverTomorrow()
    {
        var end = StaffUtilizationPeriod.EndBefore(AsOf);
        Assert.Equal(7, CountDates(StaffUtilizationPeriod.ThisWeekStart(AsOf), end));
        Assert.Equal(28, CountDates(StaffUtilizationPeriod.FourWeekStart(AsOf), end));
        Assert.Equal(84, CountDates(StaffUtilizationPeriod.Weeks12.StartFrom(AsOf), end));

        var ytd = Assert.Single(StaffUtilizationPeriod.Options(AsOf), o => o.ShortLabel == "YTD");
        var ytdDates = (AsOf.Date - new DateTime(2026, 1, 1)).Days + 1; // 1 Jan to 18 Dec, both counted: 352
        Assert.Equal(ytdDates, CountDates(ytd.StartFrom(AsOf), end));
        Assert.Equal(ytdDates, ytd.Days); // the average divides by the days it read
    }

    [Fact]
    public void D40_TheQueryBoundsEveryWindowAboveAndReadsOneCompanyRowPerPerson()
    {
        var sql = StaffUtilizationWindow.UtilizationSql("CAT", "1.36");
        Assert.Contains("t.TransDate < ?", sql);
        Assert.DoesNotContain("LEFT JOIN [CAT].dbo.EMCompany ec ON ec.Employee = t.Employee", sql);
        Assert.Matches(new Regex(@"FROM \[CAT\]\.dbo\.EMCompany\s+GROUP BY Employee"), sql);
    }

    [Fact]
    public void D41_TheRosterComesFirst_SoAPersonWithNoTimeIsStillListed()
    {
        var sql = StaffUtilizationWindow.UtilizationSql("CAT", "1.36");
        var firstFrom = sql.IndexOf("\nFROM ", StringComparison.Ordinal);
        Assert.True(firstFrom >= 0);
        Assert.DoesNotContain("tkDetail", sql.Substring(firstFrom, 40));
    }

    [Fact]
    public void D41_ProjectsCountsRealJobsOnly_AndLeaveIsRead()
    {
        var sql = StaffUtilizationWindow.UtilizationSql("CAT", "1.36");
        Assert.DoesNotContain("COUNT(DISTINCT t.WBS1) AS ProjectCount", sql);
        Assert.Contains("COUNT(DISTINCT CASE WHEN", sql);
        Assert.Contains("'99999-05'", sql); // vacation, one of EmployeePerformanceService.LeaveWbs1
    }

    private static StaffUtilizationRow Row(StaffUtilizationPeriod p, double fourWk, double reg, double leave, bool hasEntries = true)
        => StaffUtilizationRow.Build(p, AsOf, "E1", "Ann Example", weekHrs: 37.5 /* A13: a week with no time has no arrow */, fourWkHrs: fourWk,
            periodRegHrs: reg, periodOvtHrs: 0, billableHrs: reg - leave, leaveHrs: leave, projectCount: 1,
            periodLaborCost: 0, periodOvtCost: 0, hasEntries: hasEntries);

    [Fact]
    public void D41_NoTimeAtAllIsAnUnknownState_NotLow()
    {
        var row = Row(StaffUtilizationPeriod.Weeks12, 0, 0, 0, hasEntries: false);
        Assert.Equal("No time", row.Status);
        Assert.Equal("—", row.Trend);
    }

    [Fact]
    public void D41_APeriodAllOnLeaveDoesNotReadHigh()
    {
        var p = StaffUtilizationPeriod.Weeks12;
        var row = Row(p, 150, 37.5 * 12, 37.5 * 12);
        Assert.NotEqual("High", row.Status);
        Assert.Equal("On leave", row.Status);
    }

    [Fact]
    public void D41_LeaveIsTakenOutOfTheTargetNotCountedAsWork()
    {
        // 12 weeks: 6 weeks of leave (225 h) and 6 weeks fully worked (225 h): fully used while available.
        var row = Row(StaffUtilizationPeriod.Weeks12, 150, 450, 225);
        Assert.Equal(1.0, row.UtilizationPct!.Value, 6);
        Assert.Equal(225, row.LeaveHrs, 6);
    }

    [Fact]
    public void D45_TheAiContextCountsTheRowsInView_NotEveryLoadedRow()
    {
        var one = new[] { Row(StaffUtilizationPeriod.Weeks12, 150, 450, 0) };
        var text = StaffUtilizationWindow.BuildContextText(one, loadedCount: 10);
        Assert.Contains("Headcount in view: 1 (of 10 loaded)", text);
    }

    /// <summary>D45 through the window itself (third review): ten people loaded, one name typed in the search box, and only that person's row
    /// and figures reach the text Ask AI is sent. COVERS the search box, the filter and the text. NOT what the AI answers.</summary>
    [Fact]
    public Task Search_TenToOne_OnlyOneInTheAiContext() => OnTheApp(async () =>
    {
        var window = new StaffUtilizationWindow(new Kor.Operations.App.Options.DeltekOdbcOptions(), new Kor.Operations.App.Options.FinancialsOptions())
        {
            ReadFromDeltek = (p, d) => Enumerable.Range(1, 10).Select(i => StaffUtilizationRow.Build(p, d, $"E{i}", $"Person {(char)('A' + i)}x", 37.5, 150, 400 + i, 0, 300, 0, 1, 0, 0, true)).ToList(),
        };
        await window.LoadAsync();
        var context = (Kor.Operations.Services.IAiContextProvider)window;
        ((System.Windows.Controls.TextBox)window.FindName("SearchBox")).Text = "Person Dx";
        var text = context.BuildContext();
        Assert.Contains("Person Dx", text, StringComparison.Ordinal);
        Assert.Contains("1 (of 10 loaded)", text, StringComparison.Ordinal);
        foreach (var other in "BCEFGHIJK") Assert.DoesNotContain($"Person {other}x", text, StringComparison.Ordinal);
    });

    /// <summary>Runs a body that builds a real window, with the app's resources, on its own pumped UI thread.</summary>
    internal static Task OnTheApp(Func<Task> body)
    {
        Kor.Operations.App.Tests.Financials.FinancialsWindowRenderTests.WithTheApp(() =>
        {
            Exception? failure = null;
            var dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
            System.Threading.SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext(dispatcher));
            var frame = new System.Windows.Threading.DispatcherFrame();
            dispatcher.BeginInvoke(new Action(async () =>
            {
                try { await body(); }
                catch (Exception ex) { failure = ex; }
                finally { frame.Continue = false; }
            }));
            System.Windows.Threading.Dispatcher.PushFrame(frame);
            if (failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        });
        return Task.CompletedTask;
    }

    [Fact]
    public void D41_AtFourWeeksThereIsNoTrendToShow()
    {
        var four = StaffUtilizationPeriod.Options(AsOf).Single(o => o.Days == 28);
        Assert.Equal("—", Row(four, 100, 100, 0).Trend);
        Assert.Equal("↑", Row(StaffUtilizationPeriod.Weeks12, 150, 300, 0).Trend);
    }
}
