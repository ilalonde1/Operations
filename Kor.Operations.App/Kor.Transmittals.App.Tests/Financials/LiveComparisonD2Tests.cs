#nullable enable
using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Linq;
using System.Reflection;
using Kor.Operations.App.Options;
using Kor.Operations.Financials;
using Kor.Operations.PMTools;
using Xunit;

namespace Kor.Operations.App.Tests.Financials;

/// <summary>
/// The nine faults of the live comparison with Deltek, half 2: Financials, Executive, Workload Meeting (row 10574, 22 Dec 2026).
/// COMPARES: (1) the dates the drafters' pass reads, and that its SQL has an end; (2) what the project page shows for hours
/// remaining and % spent on a job with no hours budget, and that the page binds those texts; (3) the words of the Delivery Risk
/// drill's third count; (4) that the critical trend's caption says the day and time its figure was saved and the count now;
/// (5) that the caption and the two dictionary entries mark the week the rule changed, while the chart still holds an older
/// point; (6) Current, Prior, MoM, YTD and TTM of both P&amp;Ls on a range with no complete month, and the Current column's dash;
/// (7) the staff detail footer against its week rows; (8) the clients left out of the Clients screen, counted, and the tile's
/// line; (9) that the Delivery Health tooltip says running jobs count.
/// DOES NOT COMPARE: a live Deltek read (the live proof does: DeltekProofLiveTests, case S8 for item 1); how any of it looks on
/// screen; the stored weekly history itself; the workbook's Current cell; the GL P&amp;L's built table (its window is the shared one).
/// A same-class fault it would NOT catch: another read with a start date and no end date, or another count beside a label
/// that names a wider set than it counts.
/// </summary>
public sealed class LiveComparisonD2Tests
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    private static string AppFile(params string[] parts)
        => Path.Combine(new[] { XamlStaticResourceOrderTests.GetRepoRoot(), "Kor.Operations.App" }.Concat(parts).ToArray());

    private static MethodInfo Method(Type type, string name)
    {
        var m = type.GetMethod(name, Any);
        Assert.True(m is not null, $"{type.Name}.{name} is not on this code");
        return m!;
    }

    private static object? Prop(object target, string name)
    {
        var p = target.GetType().GetProperty(name, Any);
        Assert.True(p is not null, $"{target.GetType().Name}.{name} is not on this code");
        return p!.GetValue(target);
    }

    private static string Const(Type type, string name)
    {
        var f = type.GetField(name, Any);
        Assert.True(f is not null, $"{type.Name}.{name} is not on this code");
        return (string)f!.GetValue(null)!;
    }

    // ── 1: the drafters' pass reads 28 dates ending today, and nothing dated after today ──────────────────
    [Fact]
    public void Item1_DraftersOfTheLastFourWeeks_Are28DatesEndingToday_WithAnEnd()
    {
        var today = new DateTime(2026, 12, 22);
        var window = Method(typeof(FinancialsService), "RecentDraftersWindow").Invoke(null, new object[] { today, PmToolsViewModel.RecentDraftersDays })!;
        var from = (DateTime)window.GetType().GetField("Item1")!.GetValue(window)!;
        var endBefore = (DateTime)window.GetType().GetField("Item2")!.GetValue(window)!;
        Assert.Equal(new DateTime(2026, 11, 25), from);          // today less 27 days; it was 24 Nov, a 29th date
        Assert.Equal(new DateTime(2026, 12, 23), endBefore);     // before tomorrow; there was no end
        Assert.Equal(28, (endBefore - from).Days);

        var source = File.ReadAllText(AppFile("Financials", "FinancialsService.cs"));
        var read = source[source.IndexOf("GetRecentDraftersAsync(int days", StringComparison.Ordinal)..];
        read = read[..read.IndexOf("return GroupDrafters(rows);", StringComparison.Ordinal)];
        Assert.Contains("AND t.TransDate >= ?", read);
        Assert.Contains("AND t.TransDate < ?", read);
        Assert.Contains("RecentDraftersWindow(DateTime.Today, days)", read);   // the PC's date, the one clock
    }

    // ── 2: a job with no hours budget says so on its page ────────────────────────────────────────────────
    [Fact]
    public void Item2_ProjectPage_AJobWithNoHoursBudget_SaysNoBudget_NotNegativeHoursAndZeroPercent()
    {
        var none = new ProjectFinancialDetailWindow.ProjectFinancialDetailVm(new FinancialsProjectRow { Wbs1 = "60058-24", EngHrs = 700, DraftHrs = 52 });
        Assert.Equal(HoursLeftOver.NoBudgetText, Prop(none, "HoursRemainingText"));
        Assert.Equal(HoursLeftOver.NoBudgetText, Prop(none, "PercentHoursSpentText"));

        var some = new ProjectFinancialDetailWindow.ProjectFinancialDetailVm(new FinancialsProjectRow { Wbs1 = "J", EngHrs = 30, DraftHrs = 20, EngBudget = 60, DraftBudget = 40 });
        Assert.Equal(50.0.ToString("N1"), Prop(some, "HoursRemainingText"));
        Assert.Equal(0.5.ToString("P0"), Prop(some, "PercentHoursSpentText"));

        var xaml = File.ReadAllText(AppFile("Financials", "ProjectFinancialDetailWindow.xaml"));
        Assert.Contains("{Binding HoursRemainingText}", xaml);
        Assert.Contains("{Binding PercentHoursSpentText}", xaml);
        Assert.DoesNotContain("{Binding HoursRemaining,", xaml);
        Assert.DoesNotContain("{Binding PercentHoursSpent,", xaml);
    }

    // ── 3: the drill's third count is named for what it counts ───────────────────────────────────────────
    [Fact]
    public void Item3_DeliveryRiskDrill_TheThirdCount_IsNamedAsTheListedJobsOverTheEngineeringHoursBudget()
    {
        var rows = new[]
        {
            new KpiDeliveryRiskRow("A", "A", "PM", "Critical", "Over budget", 1.2, -20),
            new KpiDeliveryRiskRow("B", "B", "PM", "At Risk", "At risk", 0.9, 10),
        };
        var vm = new MetricDetailVm(MetricKind.Kpi, "Portfolio Delivery Risk", "2 projects", "", "", deliveryRiskRows: rows);
        Assert.Equal("Critical 1 | At Risk 1 | Of these, " + OverBudgetNames.Engineering + " 1", vm.DeliveryRiskSummaryText);
    }

    // ── 4 and 5: the critical trend says when its figure was saved, and where the rule changed ────────────
    private static string Caption(DateTime storedDate, DateTime? storedAt, int stored, int now, DateTime firstPoint)
        => (string)Method(typeof(ExecutiveSummaryService), "CriticalTrendCaption").Invoke(null, new object?[] { storedDate, storedAt, stored, now, firstPoint })!;

    [Fact]
    public void Item4_CriticalTrendTile_SaysTheDayAndTimeItsFigureWasSaved_AndTheCountNow()
    {
        var at = new DateTime(2026, 12, 22, 8, 5, 0);
        var caption = Caption(at.Date, at, stored: 70, now: 68, firstPoint: new DateTime(2026, 12, 28));
        Assert.Contains($"the count saved on {at:d} at {at:t} (70);", caption);
        Assert.Contains("Now: 68 project(s) critical as of this refresh, listed in the rows", caption);
        // A row whose time could not be read keeps its day.
        Assert.Contains($"the count saved on {at:d} (70);", Caption(at.Date, null, 70, 68, new DateTime(2026, 12, 28)));
    }

    [Fact]
    public void Item5_TheWeekTheRuleChanged_IsMarkedWhileTheChartHoldsAnOlderPoint_AndInTheDictionary()
    {
        var note = Const(typeof(PortfolioTrendPoint), "RuleChangeNote");
        Assert.Contains("week of 21 Dec 2026", note);
        Assert.Contains("no hours budget", note);

        var day = new DateTime(2026, 12, 22);
        Assert.Contains(note, Caption(day, null, 70, 68, firstPoint: new DateTime(2026, 10, 5)));       // the chart reaches back past the change
        Assert.DoesNotContain(note, Caption(day, null, 70, 68, firstPoint: new DateTime(2026, 12, 21)));   // every point is under today's rule

        Assert.Contains(note, FinancialMetricDefinitions.Definitions["PortfolioTrend"].Description);
        Assert.Contains(note, FinancialMetricDefinitions.Definitions["Exec_DeliveryRiskCriticalCount"].Description);
    }

    // ── 6: a range with no complete month has no Current, Prior, MoM, YTD or TTM ─────────────────────────
    [Fact]
    public void Item6_ARangeOfMonthsNotBegun_HasNoCurrentMonth()
    {
        var w = GlProfitLossService.ExecutiveWindow(new[] { 202701, 202702, 202703 }, lastPostedPeriod: 202611, fyStartMonth: 1);
        Assert.Equal(-1, w.CurrentIndex);
        Assert.Equal(-1, w.PriorIndex);
        Assert.Null(w.YtdIndexes);
        Assert.Null(w.TtmIndexes);
        Assert.Equal(0..0, GlProfitLossService.TrendMonths(new[] { 202701, 202702, 202703 }, 202611));

        // With no last month given, and with one inside the range, nothing changes.
        Assert.Equal(2, GlProfitLossService.ExecutiveWindow(new[] { 202701, 202702, 202703 }, null, 1).CurrentIndex);
        Assert.Equal(0, GlProfitLossService.ExecutiveWindow(new[] { 202611, 202612, 202701 }, 202611, 1).CurrentIndex);
    }

    [Theory]
    [InlineData(1, 3, 0)]       // three months, none begun (Jan to Mar 2027 on 22 Dec 2026)
    [InlineData(0, 1, -360)]    // this month and the next (Dec 2026 to Jan 2027): this month is not complete
    public void Item6_BilledPnl_WithNoCompleteMonthInTheRange_CurrentPriorAndYtdAreBlank(int firstOffset, int lastOffset, int thisMonth)
    {
        static int P(DateTime d) => (d.Year * 100) + d.Month;
        var t = DateTime.Today;
        var periods = Enumerable.Range(firstOffset, lastOffset - firstOffset + 1).Select(i => P(t.AddMonths(i))).ToArray();
        var names = periods.Select(p => "M" + p).ToArray();
        var amounts = periods.ToDictionary(p => p, p => p == P(t) ? (decimal)thisMonth : 0m);
        var zeros = periods.Select(_ => 0m).ToArray();
        var result = new BilledFinancialsResult(periods, names, new List<BilledLine>
        {
            new("Revenue", "Fees", "Detail", 10, 1, amounts, "4001.00"),
            new("Summary", "Total Revenue", "GrandTotal", -1, 1, amounts),
        }, zeros, zeros, zeros, names, P(t.AddMonths(-1)), null!);
        var presenter = System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(BilledFinancialsPresenter));
        typeof(BilledFinancialsPresenter).GetField("_financialsOptions", Any)!.SetValue(presenter, new FinancialsOptions());
        var table = (DataTable)Method(typeof(BilledFinancialsPresenter), "BuildDataTable").Invoke(presenter, new object[] { result })!;

        Assert.Equal(2, table.Rows.Count);
        foreach (DataRow row in table.Rows)
        {
            foreach (var column in new[] { "Current", "Prior", "MoM", "MoMPct", "YTD", "TTM", "PctOfRevenue" })
                Assert.True(row[column] is DBNull, $"{row["LineItem"]} {column} reads {row[column]}: no month of the range is complete");
            Assert.Equal(thisMonth == 0, row["IsAllZero"]);
        }

        // The Current column shows a dash for it, as a month column does.
        var parts = File.ReadAllText(AppFile("Financials", "PnlPresenterParts.cs"));
        Assert.Contains("header(\"Current\", \"GlPnL_Current\"), \"[Current]\", \"{0:C0}\", 120, NoFigure)", parts);
    }

    // ── 7: the staff detail footer counts the rows it shows ──────────────────────────────────────────────
    [Fact]
    public void Item7_StaffDetailFooter_SaysCalendarWeeks_AndHowManyArePartWeeks()
    {
        string Text(List<WeekDetailRow> weeks, string span)
            => (string)Method(typeof(StaffHoursDetailWindow), "WeeksShownText").Invoke(null, new object[] { weeks, span })!;

        // 84 days ending Tuesday 22 Dec 2026 touch 13 calendar weeks: the first and the last are part weeks.
        var today = new DateTime(2026, 12, 22);
        var rows = WeekDetailRow.ByWeek(Array.Empty<(DateTime, double, double)>(), today.AddDays(-83), today.AddDays(1), compareWithTarget: true);
        Assert.Equal(13, rows.Count);
        Assert.Equal(2, rows.Count(r => r.IsPartial));
        Assert.Equal("13 calendar weeks shown, 2 of them part weeks (the last 12 weeks)", Text(rows, "the last 12 weeks"));

        // 84 days ending on a Sunday are 12 whole weeks.
        var sunday = new DateTime(2026, 12, 20);
        var whole = WeekDetailRow.ByWeek(Array.Empty<(DateTime, double, double)>(), sunday.AddDays(-83), sunday.AddDays(1), compareWithTarget: true);
        Assert.Equal("12 calendar weeks shown (the last 12 weeks)", Text(whole, "the last 12 weeks"));

        var one = whole.Take(1).ToList();
        one[0].IsPartial = true;
        Assert.Equal("1 calendar week shown, a part week (the year to date)", Text(one, "the year to date"));
    }

    // ── 8: the clients the Clients screen leaves out are counted and said ─────────────────────────────────
    [Fact]
    public void Item8_ClientsWithNoFeeBillingOrOpenAr_AreCounted_AndTheTileSaysSo()
    {
        static (ClientProjectRow Project, string ClientId, string ClientName, double Fx) Job(string wbs1, string client, double fee, bool active)
            => (new ClientProjectRow { Wbs1 = wbs1, Name = wbs1, Status = active ? "A" : "D", IsActive = active, Fee = fee }, client, "Client " + client, 1.0);

        var counted = Method(typeof(FinancialsService), "RollUpClientsCounted").Invoke(null, new object?[]
        {
            new[] { Job("1", "A", 5_000, true), Job("2", "B", 0, true), Job("3", "B", 0, false), Job("4", "C", 0, false) },
            Array.Empty<ArInvoiceOutstandingRow>(), null, new DateTime(2026, 12, 22),
        })!;
        var listed = (List<ClientRollupRow>)counted.GetType().GetField("Item1")!.GetValue(counted)!;
        var leftOut = counted.GetType().GetField("Item2")!.GetValue(counted)!;
        Assert.Equal("A", Assert.Single(listed).ClientId);
        Assert.Equal(2, Prop(leftOut, "Clients"));
        Assert.Equal(3, Prop(leftOut, "Projects"));
        Assert.Equal(1, Prop(leftOut, "ActiveProjects"));
        Assert.Equal("1 of the 3 clients with a project in Deltek; the other 2 are not listed, because their 3 projects (1 active) have no fee, no billing and no open AR",
            (string)Method(leftOut.GetType(), "NotListedNote").Invoke(leftOut, new object[] { 1 })!);

        // Nobody left out: nothing to say.
        var all = Method(typeof(FinancialsService), "RollUpClientsCounted").Invoke(null, new object?[]
            { new[] { Job("1", "A", 5_000, true) }, Array.Empty<ArInvoiceOutstandingRow>(), null, new DateTime(2026, 12, 22) })!;
        var nobody = all.GetType().GetField("Item2")!.GetValue(all)!;
        Assert.Equal("", (string)Method(nobody.GetType(), "NotListedNote").Invoke(nobody, new object[] { 1 })!);

        var xaml = File.ReadAllText(AppFile("Financials", "FinancialsWindow.xaml"));
        Assert.Contains("{Binding ClientsLeftOutNote", xaml);
        Assert.True(typeof(FinancialsSnapshot).GetProperty("ClientsLeftOut") is not null, "the snapshot does not carry the count");
    }

    // ── 9: the Delivery Health tooltip says running jobs count ───────────────────────────────────────────
    [Fact]
    public void Item9_DeliveryHealthTooltip_SaysRunningJobsCount()
    {
        var words = Const(typeof(HistoricalAnalyticsViewModel), "DeliveryHealthRunningJobs");
        Assert.Contains("still running", words);
        Assert.Contains("so far", words);

        var source = File.ReadAllLines(AppFile("PMTools", "HistoricalAnalyticsViewModel.cs"));
        var line = Assert.Single(source, l => l.Contains("new DetailMetric(\"Delivery Health\"", StringComparison.Ordinal));
        Assert.Contains("DeliveryHealthRunningJobs", line);
        Assert.DoesNotContain("BUDGETED projects not over budget (", line);   // it read as closed, finished jobs

        // What the words say is what the rule counts: a running job is in the base, and healthy while its hours so far are within the limit.
        var rule = File.ReadAllText(Path.Combine(XamlStaticResourceOrderTests.GetRepoRoot(), "Kor.Operations.Business", "Analytics", "PmPerformanceService.cs"));
        Assert.Contains("var budgeted = rows.Where(r => Budget(r) > 0 && !r.HoursIncomplete).ToList();", rule);
        Assert.Contains("var healthyCount = budgeted.Count(r => Hours(r) <= Budget(r) * AnalyticsThresholds.OverBudgetFactor);", rule);
    }
}
