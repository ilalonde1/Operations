#nullable enable
using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Linq;
using System.Text.Json;
using Kor.Operations.App.Options;
using Kor.Operations.Financials;
using Kor.Operations.Mcp.Tools;
using Kor.Operations.PMTools;
using Kor.Operations.Tests.Financials.Executive;
using Xunit;
using T = Kor.Operations.Tests.Financials.Executive.ExecutiveSummaryTestSupport;

namespace Kor.Operations.Tests.Financials;

/// <summary>
/// The six faults of the third Codex review that showed on the screens of 23 Dec 2026: rows 1-8c (cash posted under a later
/// date), 1-7 and 3-7 (a US dollar job's months), D81 (an account on two P&amp;L lines), 3-8 (invoices of no year), 3-29 (hours dated ahead),
/// D44 (the calendar's percent).
/// COMPARES: the figure and the words of each, on built inputs, through the code the screen and the tool use.
/// DOES NOT COMPARE: the SQL as Deltek runs it (that the ledger read splits at midnight of today; that the hours read binds the
/// window it is given: read as text), nor anything drawn, except that the XAML binds the words.
/// A same-class fault it would NOT catch: another figure that leaves out money or time by its date and does not say so.
/// </summary>
public sealed class SixOnScreenTests
{
    // ── 1. Cash, row 1-8c ──
    private static readonly (string Account, string Org)[] Banks = { ("1110.00", "CAD"), ("1170.00", "USA") };
    private static readonly HashSet<string> NoUsdList = new(StringComparer.OrdinalIgnoreCase);

    private static CashFinancialsService.CashLedgerRun Run(int seq, double toDate, double ahead, string account = "1110.00", string org = "CAD")
        => new(account, org, "202612", seq, toDate, ahead);

    /// <summary>The four lines of 23 Dec (runs 106, 116, 118, 121) and one of run 130 that the GL summary does not hold yet.</summary>
    private static readonly CashFinancialsService.CashLedgerRun[] December =
    {
        Run(100, 45_000, 0), Run(106, 0, 630), Run(116, 0, -152_000), Run(118, 0, -19_000), Run(121, 0, -18_400), Run(122, 45_492.57, 0),
        Run(124, 63_041.88, 0), Run(130, 0, -88_372.45),
    };

    private static readonly (string, string, string, double)[] DecemberPosted = { ("1110.00", "CAD", "202612", -98_277.43) };

    [Fact]
    public void Cash_PostedLineDatedAhead_LeavesTheFigure_AndIsSaid()
    {
        var ahead = CashFinancialsService.PostedAheadOf(Banks, December, DecemberPosted, NoUsdList);
        Assert.Equal((-188_770.0, 0.0, 0.0, 0.0), (ahead.Cad, ahead.Usd, ahead.UnknownCad, ahead.UnknownUsd));   // run 130 is not posted: not in it
        Assert.Equal($"Already posted in Deltek but dated after today, so not in this figure: CAD {188_770:N0} of payments, net.", ahead.Note());

        var plain = SyntheticDeltekData.Default();
        var said = plain with { CashPostedAheadNote = ahead.Note() };
        foreach (var title in new[] { "Cash Position", "Liquidity (Cash + AR)" })
        {
            var (was, now) = (T.Kpi(T.Build(deltek: plain), title), T.Kpi(T.Build(deltek: said), title));
            Assert.Equal(was.ValueText, now.ValueText);                                       // the figure stays
            Assert.Contains($"CAD {188_770:N0} of payments, net", now.SubText, StringComparison.Ordinal);
            Assert.DoesNotContain("dated after today", was.SubText, StringComparison.Ordinal);
        }

        var result = CashFinancialsResult.Empty with { DataLoaded = true, Period = "202612", Cad = 1_000, PostedAhead = ahead };
        using var json = JsonDocument.Parse(CashTool.Answer(result, 1));
        var block = json.RootElement.GetProperty("postedButDatedAfterToday");
        Assert.Equal(-188_770, block.GetProperty("cad").GetDouble());
        Assert.Equal(ahead.Note(), block.GetProperty("note").GetString());
        Assert.Equal(1_000, json.RootElement.GetProperty("buckets").GetProperty("cad").GetDouble());
    }

    [Fact]
    public void Cash_NoPostedLineDatedAhead_SaysNothing()
    {
        // Lines dated ahead that no posting run up to the summary holds are not "posted".
        var none = CashFinancialsService.PostedAheadOf(Banks, new[] { Run(100, -98_277.43, 0), Run(130, 0, -88_372.45) }, DecemberPosted, NoUsdList);
        Assert.Equal("", none.Note());
        using var json = JsonDocument.Parse(CashTool.Answer(CashFinancialsResult.Empty with { DataLoaded = true, PostedAhead = none }, 1));
        Assert.Equal(JsonValueKind.Null, json.RootElement.GetProperty("postedButDatedAfterToday").ValueKind);
    }

    [Fact]
    public void Cash_UsDollarsStandApart_AndWhatCannotBeToldIsSaidSo()
    {
        var both = CashFinancialsService.PostedAheadOf(Banks, December.Append(Run(5, 0, 2_500, "1170.00", "USA")).ToArray(),
            DecemberPosted.Append(("1170.00", "USA", "202612", 2_500.0)).ToArray(), NoUsdList);
        Assert.Contains($"CAD {188_770:N0} of payments, net and USD {2_500:N0} of receipts, net", both.Note(), StringComparison.Ordinal);
        var unknown = CashFinancialsService.PostedAheadOf(Banks, new[] { Run(1, 100, 0), Run(2, 0, -40) }, new[] { ("1110.00", "CAD", "202612", 77.0) }, NoUsdList);
        Assert.Equal((0.0, -40.0), (unknown.Cad, unknown.UnknownCad));
        Assert.Contains("not known to be posted: CAD 40 of payments, net", unknown.Note(), StringComparison.Ordinal);
        Assert.Contains("could not be read", CashPostedAhead.NotRead.Note(), StringComparison.Ordinal);
    }

    // ── 2. US dollar jobs' months, rows 1-7 and 3-7 ──
    /// <summary>2025 at 1.40 and 2026 at 1.39 (one stored day each).</summary>
    private static readonly FxRates Fx = FxRates.Build(
        new[] { new FxDailyRate(new DateOnly(2025, 6, 2), 1.40m), new FxDailyRate(new DateOnly(2026, 6, 2), 1.39m) },
        Array.Empty<FxYearFinalRate>(), FxConfiguredRates.From(new FinancialsOptions { BilledUsdToCadRate = "1.36" }), new DateOnly(2026, 12, 22));

    private static HistoricalProjectRow Job(string org, params PeriodRevenue[] months)
    {
        var rate = org == "USA" ? 1.39 : 1.0;
        var job = new HistoricalProjectRow
        {
            Wbs1 = "39001-01", Org = org, Pm = "A", Status = "C", OpenDate = new DateTime(2025, 11, 1), EngHrs = 10,
            Fee = months.Sum(m => m.Billed) * rate, FeeBilled = months.Sum(m => m.Billed) * rate,
        };
        new ProjectAnalyticsService(new DeltekOdbcOptions(), new FinancialsOptions { BilledUsdToCadRate = "1.36", FxRatesSource = new FixedFxRatesSource(Fx) })
            .AttachRevenueTimelines(new List<HistoricalProjectRow> { job }, new Dictionary<string, List<PeriodRevenue>>(StringComparer.OrdinalIgnoreCase) { [job.Wbs1] = months.ToList() });
        return job;
    }

    private static string Methodology(HistoricalProjectRow job)
    {
        using var json = JsonDocument.Parse(ProjectDetailTool.Answer(job, 1));
        return json.RootElement.GetProperty("methodology").GetString()!;
    }

    [Fact]
    public void UsdJob_MonthsAndTotal_TextDoesNotPromiseEquality()
    {
        var usd = Job("USA", new PeriodRevenue("202512", 100), new PeriodRevenue("202601", 100));
        Assert.NotEqual(usd.FeeBilled, usd.RevenueTimeline!.Sum(m => m.Billed), 6);   // 140 + 139 against 278
        Assert.Contains("each month is at its own year's rate and Billed is at this year's rate, so the months do not add up", usd.MonthsNote, StringComparison.Ordinal);
        Assert.DoesNotContain("they add up to", Methodology(usd), StringComparison.Ordinal);
        Assert.Contains("each period is at its own year's rate", Methodology(usd), StringComparison.Ordinal);

        var cad = Job("CAD", new PeriodRevenue("202512", 100), new PeriodRevenue("202601", 100));
        Assert.Equal(cad.FeeBilled, cad.RevenueTimeline!.Sum(m => m.Billed), 6);
        Assert.Contains("add up to Billed.", cad.MonthsNote, StringComparison.Ordinal);
        Assert.Contains("they add up to feeBilled + unpostedFeeBilled.", Methodology(cad), StringComparison.Ordinal);

        var xaml = Source("Kor.Operations.App", "PMTools", "HistoricalAnalyticsWindow.xaml");
        Assert.DoesNotContain("They add up to Billed", xaml, StringComparison.Ordinal);
        Assert.Contains("{Binding MonthsNote", xaml, StringComparison.Ordinal);
        Assert.Contains("{Binding RateNote", xaml, StringComparison.Ordinal);
    }

    [Fact]
    public void PctIn6_UsdJobFullyBilled_Is100()
    {
        var usd = PmPerformanceService.Build(new[] { Job("USA", new PeriodRevenue("202512", 100), new PeriodRevenue("202601", 100)) }).Single();
        Assert.Equal(1.0, usd.PctBilledWithin6Months, 9);
        var cad = PmPerformanceService.Build(new[] { Job("CAD", new PeriodRevenue("202512", 100), new PeriodRevenue("202601", 100)) }).Single();
        Assert.Equal(1.0, cad.PctBilledWithin6Months, 9);
    }

    // ── 3. An account on two P&L lines, row D81 ──
    private static readonly (short, string, string)[] TwoLines = { (56, "Fees", "Revenue"), (68, "Project Costing - Internal", "Revenue"), (41, "Salaries & Benefits", "Expenses") };

    [Fact]
    public void Statement_AccountInTwoGroups_IsNamedWithItsTwoLines()
    {
        var note = GlProfitLossService.AccountsOnTwoShownLines(
            new (short, string)[] { (56, "4001.00"), (68, "7001.00"), (41, "7001.00"), (68, "7002.00"), (41, "7002.00"), (41, "6100.00"), (120, "4001.00") }, TwoLines);
        Assert.StartsWith("Deltek's layout of this statement puts 2 accounts on more than one line", note, StringComparison.Ordinal);
        Assert.Contains("Project Costing - Internal under Revenue and Salaries & Benefits under Expenses (7001.00, 7002.00)", note, StringComparison.Ordinal);
        Assert.Contains("whether the statement means it so is not known", note, StringComparison.Ordinal);
        Assert.DoesNotContain("4001.00", note, StringComparison.Ordinal);   // its second line, 120, is not one the statement shows

        var vm = new GlProfitLossViewModel(new FinancialsOptions());
        vm.ApplySummary(Posted(note), "CAD");
        Assert.Equal(note, vm.ResultNotes);
        Assert.Equal(System.Windows.Visibility.Visible, vm.ResultNotesVisibility);
        Assert.Contains("{Binding ResultNotes", Source("Kor.Operations.App", "Financials", "GlProfitLossView.xaml"), StringComparison.Ordinal);
        Assert.Contains("notes = result.Notes", Source("Kor.Operations.Mcp", "Tools", "GlPnLTool.cs"), StringComparison.Ordinal);
        // Both shows the Billed view model over the two grids: the posted grid's note is named as its own.
        var both = new BilledFinancialsViewModel(new FinancialsOptions());
        both.SetPostedSideNotes(note);
        Assert.Equal("Posted GL P&L: " + note, both.ResultNotes);
    }

    [Fact]
    public void Statement_NoAccountInTwoShownGroups_SaysNothing()
    {
        Assert.Equal("", GlProfitLossService.AccountsOnTwoShownLines(new (short, string)[] { (56, "4001.00"), (41, "7001.00"), (120, "7001.00") }, TwoLines));
        var vm = new GlProfitLossViewModel(new FinancialsOptions());
        vm.ApplySummary(Posted(), "CAD");
        Assert.Equal(("", System.Windows.Visibility.Collapsed), (vm.ResultNotes, vm.ResultNotesVisibility));
    }

    private static GlProfitLossService.BuildResult Posted(params string[] notes)
    {
        var dt = new DataTable();
        foreach (var c in new[] { "Section", "LineItem", "RowKind" }) dt.Columns.Add(c, typeof(string));
        dt.Columns.Add("Nov", typeof(decimal));
        dt.Rows.Add("Summary", "Total Revenue", "GrandTotal", 100m);
        dt.Rows.Add("Summary", "Total Expenses", "GrandTotal", -40m);
        dt.Rows.Add("Summary", "Net Income", "GrandTotal", 60m);
        return new GlProfitLossService.BuildResult(dt, new[] { 202611 }, new[] { "Nov" }, Array.Empty<decimal>(), Array.Empty<decimal>(), Array.Empty<decimal>(), Array.Empty<string>(), 202611) { Notes = notes };
    }

    // ── 4. Invoices of no year, row 3-8 ──
    [Fact]
    public void OpeningBalanceRow_CarriesItsReason()
    {
        var usd = Job("USA", new PeriodRevenue("0", 100), new PeriodRevenue("202513", 10), new PeriodRevenue("202512", 100));
        var (opening, malformed, real) = (usd.RevenueTimeline![0], usd.RevenueTimeline[1], usd.RevenueTimeline[2]);
        Assert.Equal((139.0, 13.9, 140.0), (Math.Round(opening.Billed, 6), Math.Round(malformed.Billed, 6), Math.Round(real.Billed, 6)));   // the opening balance's figure stays
        foreach (var row in new[] { opening, malformed })
        {
            Assert.True(row.HasRateNote);
            Assert.Contains("belong to no year, so they are converted at this year's rate: an assumption, not yet confirmed", row.RateNote, StringComparison.Ordinal);
        }
        Assert.False(real.HasRateNote);
        Assert.All(Job("CAD", new PeriodRevenue("0", 100)).RevenueTimeline!, r => Assert.False(r.HasRateNote));   // nothing was converted
        using var json = JsonDocument.Parse(ProjectDetailTool.Answer(usd, 1));
        Assert.Equal(new[] { opening.RateNote, malformed.RateNote, null },
            json.RootElement.GetProperty("project").GetProperty("revenueTimeline").EnumerateArray().Select(p => p.GetProperty("note").GetString()));
    }

    [Theory]
    [InlineData("2025xx")]
    [InlineData("202513")]
    [InlineData("202500")]
    public void YearOfPeriod_RejectsABadMonth(string period)
    {
        Assert.Null(FxRates.YearOfPeriod(period));
        Assert.Equal(1.39, Fx.RateForPeriod(period), 9);                       // this year's rate, not 2025's 1.40
        Assert.Contains(period, Fx.PeriodsNotReadNote(), StringComparison.Ordinal);
        Assert.Equal(2025, FxRates.YearOfPeriod("202512"));
        // The cash balance's rate line says it too, where it used to name this year as if the month were in it.
        var cash = SyntheticDeltekData.Default() with { Fx = Fx, CashPeriod = period };
        Assert.Contains("no year", cash.FxCashNote(), StringComparison.Ordinal);
        Assert.StartsWith(" US dollars at the 2025 ", (cash with { CashPeriod = "202512" }).FxCashNote(), StringComparison.Ordinal);
    }

    // ── 5. Hours dated ahead, row 3-29 ──
    [Fact]
    public void FirmYear_StopsAtToday()
    {
        var today = new DateTime(2026, 12, 23, 15, 0, 0);
        var window = FirmAnalyticsService.Window(null, null, today);
        bool Counted(DateTime d) => (window.From is null || d >= window.From) && d < window.Until;
        Assert.True(Counted(new DateTime(2026, 12, 23)));
        Assert.True(Counted(new DateTime(2017, 1, 3)));
        Assert.False(Counted(new DateTime(2026, 12, 24)));                       // dated tomorrow
        Assert.Equal((new DateTime(2026, 1, 1), new DateTime(2026, 7, 1)), FirmAnalyticsService.Window(new DateTime(2026, 1, 1), new DateTime(2026, 7, 1), today));
        var sql = Source("Kor.Operations.Business", "Analytics", "FirmAnalyticsService.cs");
        Assert.Contains("\n  AND TransDate < ?\n", sql, StringComparison.Ordinal);      // outside any condition: every call has the bound
        Assert.Contains("Add(\"until\", OdbcType.DateTime).Value = window.Until", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void FirmYear_WithNoHours_GivesNoPercent()
    {
        var stats = FirmAnalyticsService.Compose(new[] { (2025, 100.0, 80.0), (2026, 0.0, 0.0) });
        Assert.Equal(0.8, stats.BillablePct);
        using var json = JsonDocument.Parse(FirmUtilizationByYearTool.Answer(stats, 1));
        var rows = json.RootElement.GetProperty("rows").EnumerateArray().ToDictionary(r => r.GetProperty("year").GetInt32(), r => r.GetProperty("billablePct"));
        Assert.Equal(JsonValueKind.Null, rows[2026].ValueKind);
        Assert.Equal(0.8, rows[2025].GetDouble());
        Assert.Null(FirmAnalyticsService.Compose(Array.Empty<(int, double, double)>()).BillablePct);
        // The Analytics header shows a dash for it.
        Assert.Contains("{Binding FirmBillablePct, Mode=OneWay, StringFormat='\\{0:P0\\}', TargetNullValue='—'}", Source("Kor.Operations.App", "PMTools", "HistoricalAnalyticsWindow.xaml"), StringComparison.Ordinal);
    }

    [Fact]
    public void AskDoesNotPromiseThatThe30DaysMatchStaffUtilization()
    {
        var ask = Source("Kor.Operations.Mcp", "Ai", "AskService.cs");
        Assert.DoesNotContain("Staff Util window by construction", ask, StringComparison.Ordinal);
        Assert.Contains("that window opens on the last 12 weeks", ask, StringComparison.Ordinal);
        Assert.Equal(84, StaffUtilizationPeriod.Weeks12.Days);
    }

    // ── 6. The calendar's percent, row D44 ──
    [Fact]
    public void Calendar_BillableAboveTotal_LabelMatchesStaff()
    {
        var cell = new CalendarDayCell();
        cell.Fill(new List<DayProjectEntry>
        {
            new() { Wbs1 = "30001", ProjectName = "Job", Hours = 8, BillableHours = 8 },
            new() { Wbs1 = "99000-01", ProjectName = "Admin", Hours = -2, BillableHours = 0 },
        }, maxProjectHours: 8);
        Assert.StartsWith((8.0 / 6.0).ToString("P0"), cell.BillablePctLabel, StringComparison.Ordinal);   // 133%, as Staff Utilization
        Assert.Equal((100.0, 0.0), (cell.BillableBarWidth, cell.UnbillableBarWidth));
        // A net billable correction: below zero in the label, no width.
        var minus = new CalendarDayCell();
        minus.Fill(new List<DayProjectEntry>
        {
            new() { Wbs1 = "30001", ProjectName = "Job", Hours = -2, BillableHours = -2 },
            new() { Wbs1 = "99000-01", ProjectName = "Admin", Hours = 8, BillableHours = 0 },
        }, maxProjectHours: 8);
        Assert.Equal((0.0, 100.0), (minus.BillableBarWidth, minus.UnbillableBarWidth));
    }

    private static string Source(params string[] parts)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var path = Path.Combine(new[] { dir.FullName }.Concat(parts).ToArray());
            if (File.Exists(path)) return File.ReadAllText(path).Replace("\r\n", "\n");
        }
        throw new FileNotFoundException(string.Join("/", parts));
    }
}
