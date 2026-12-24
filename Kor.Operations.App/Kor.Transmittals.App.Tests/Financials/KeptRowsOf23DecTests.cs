#nullable enable
using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Shapes;
using System.Windows.Threading;
using Kor.Operations.App.Options;
using Kor.Operations.App.Tests.Financials;
using Kor.Operations.Financials;
using Kor.Operations.Financials.Loaders;
using Kor.Operations.Mcp.Tools;
using Kor.Operations.Tests.Financials.Executive;
using Xunit;
using T = Kor.Operations.Tests.Financials.Executive.ExecutiveSummaryTestSupport;

namespace Kor.Operations.Tests.Financials;

/// <summary>
/// The rows of the third Codex review that were begun on 23 Dec 2026 and finished beside the six of SixOnScreenTests: failed reads, the
/// posted and Billed P&amp;L, the Overview, Clients and Forecast pages. Each test names its row.
/// COMPARES: the figure, the words or the call each row is about, on built inputs through the code the screen or the tool uses.
/// DOES NOT COMPARE: the SQL as Deltek runs it (the batch read of 1-16a and the vendor join of 1-18b are read as text), nor anything drawn.
/// A same-class fault it would NOT catch: a new read, tile or export that is not named here.
/// </summary>
public sealed class KeptRowsOf23DecTests
{
    // ── Failed reads on the Executive Summary (1-9a, 1-11a, D56c, D57a, D57c, 1-25, D56a) ──
    private static readonly CashFinancialsResult Cash = CashFinancialsResult.Empty with { DataLoaded = true, Period = "202611", Cad = 100, CombinedCadEquivalent = 100 };
    private static readonly RevenueLoadResult Revenue = RevenueLoadResult.Empty with { SeriesLoaded = true, PayerRowsLoaded = true, RealtimeLoaded = true, CalendarLoaded = true };
    private static readonly FirmHealthResult Health = FirmHealthService.Compose(1_200_000, 400_000, 100_000, 202512, 202611);
    private static readonly UtilizationResult Hours = new(80, 100, Array.Empty<UtilizationProjectRow>());

    private static ExecutiveSummaryDeltekData Assembled(CashFinancialsResult? cash = null, UtilizationResult? hours = null, ArFinancialsResult? ar = null,
        RevenueLoadResult? revenue = null, FirmHealthResult? health = null, params string[] listed)
        => ExecutiveSummaryDeltekLoader.Assemble(cash ?? Cash, hours ?? Hours, ar ?? ArFinancialsResult.Empty, revenue ?? Revenue, health ?? Health,
            GlPnlT12moLoadResult.Empty with { DataLoaded = true }, new[] { "30001-01" }, Array.Empty<string>(), listed, cashRead: true, arRead: true);

    [Fact]
    public void EveryPartOfAReadThatFails_IsNamedOnTheBanner_AndCarriedToTheTiles()
    {
        static string Banner(ExecutiveSummaryDeltekData d) => string.Join("\n", d.LoaderFailureMessages ?? Array.Empty<string>());
        var good = Banner(Assembled());
        foreach (var words in new[] { "No bank account was found", "monthly billing", "per-project breakdown", "invoices since the last posted month", "accounting calendar", "timesheet", "could not be worked out" })
            Assert.DoesNotContain(words, good, StringComparison.Ordinal);

        var noBank = Assembled(cash: CashFinancialsService.NoBankAccounts(1.39));                                   // 1-9a
        Assert.False(noBank.CashLoaded);
        Assert.Contains("Cash: No bank account was found in Deltek", Banner(noBank), StringComparison.Ordinal);
        Assert.Contains("found no bank account", T.Kpi(T.Build(deltek: noBank), "Cash Position").StatusMessage, StringComparison.Ordinal);

        Assert.Contains("monthly billing and AR figures failed", Banner(Assembled(revenue: Revenue with { SeriesLoaded = false })), StringComparison.Ordinal);
        Assert.Contains("Revenue: the per-project breakdown", Banner(Assembled(revenue: Revenue with { PayerRowsLoaded = false })), StringComparison.Ordinal);
        Assert.Contains("invoices since the last posted month failed", Banner(Assembled(revenue: Revenue with { RealtimeLoaded = false })), StringComparison.Ordinal);
        Assert.Contains("each period is taken as its calendar month", Banner(Assembled(revenue: Revenue with { CalendarLoaded = false })), StringComparison.Ordinal);   // 1-11a
        Assert.Contains("Utilization: the timesheet read failed", Banner(Assembled(hours: UtilizationResult.Empty)), StringComparison.Ordinal);
        Assert.DoesNotContain("Utilization: the timesheet read failed", Banner(Assembled(hours: UtilizationResult.Empty, listed: "Utilization: TimeoutException")), StringComparison.Ordinal);

        // D56c: rows that cannot be worked out are not "no project owes anything".
        var broken = Assembled(ar: ArFinancialsResult.Empty with { ProjectRows = new ArProjectOutstandingRow[] { null! } });
        Assert.False(broken.ArPayerRowsLoaded);
        Assert.Contains("could not be worked out from the rows read", Banner(broken), StringComparison.Ordinal);
    }

    [Fact]
    public void AFailedLabourRead_LeavesDsoStanding_AndEachTileSaysWhichReadFailed()
    {
        var noLabour = FirmHealthService.Compose(1_000_000, null, 100_000, 202512, 202611);
        Assert.Equal(36.5, noLabour.DaysSalesOutstanding!.Value, 6);
        Assert.Null(noLabour.NetMultiplier);
        Assert.Equal((false, true, false), (noLabour.DataLoaded, noLabour.BilledLoaded, noLabour.LabourLoaded));
        Assert.Null(FirmHealthService.Compose(1_000, 0, 100, 1, 2).NetMultiplier);       // D57c: no labour cost is no multiplier, not 0
        Assert.Null(FirmHealthService.Compose(0, 100, 100, 1, 2).DaysSalesOutstanding);

        var ar = new[] { new ArProjectOutstandingRow("P1", "Job", "PM", 100_000, 100_000, 0, 0, 0, null) };
        var kpis = T.Build(deltek: SyntheticDeltekData.Default(arProjectRows: ar) with { FirmHealthDataLoaded = false, FirmHealthLabourLoaded = false });
        Assert.DoesNotContain("failed", T.Kpi(kpis, "Days Sales Outstanding").SubText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(T.Kpi(kpis, "Days Sales Outstanding").ValueText, c => char.IsDigit(c));
        foreach (var title in new[] { "Net Multiplier", "Labor Margin (T12mo)" })
            Assert.Contains(FirmHealthResult.FailedLabour, T.Kpi(kpis, title).StatusMessage, StringComparison.Ordinal);      // 1-25
        var noBilled = T.Build(deltek: SyntheticDeltekData.Default(arProjectRows: ar) with { FirmHealthDataLoaded = false, FirmHealthBilledLoaded = false });
        Assert.Contains(FirmHealthResult.FailedBilled, T.Kpi(noBilled, "Days Sales Outstanding").StatusMessage, StringComparison.Ordinal);
    }

    [Fact]
    public void ASummaryWithAFailedRead_IsNotKept()   // D56a
    {
        var snap = new FinancialsSnapshot();
        var trend = new[] { new PortfolioTrendPoint(new DateTime(2026, 12, 14), 1, 1, 1, 3) };
        var good = SyntheticDeltekData.Default() with { FirmHealthDataLoaded = true };
        Assert.True(ExecutiveSummaryService.CanCache(snap, trend, good));
        foreach (var bad in new[] { good with { CashLoaded = false }, good with { ArLoaded = false }, good with { ArPayerRowsLoaded = false }, good with { RevenueLoaded = false },
                     good with { RealtimeOverlayLoaded = false }, good with { UtilizationLoaded = false }, good with { FirmHealthLabourLoaded = false } })
            Assert.False(ExecutiveSummaryService.CanCache(snap, trend, bad));
    }

    [Fact]
    public void APeriodOfYearZero_DoesNotTakeTheSeriesDown()   // 1-11b
    {
        var periods = new[] { "000001", "202610", "202611" }.ToDictionary(p => p, p => new PrAgg(p, 10, 10, 0), StringComparer.OrdinalIgnoreCase);
        var built = RevenueLoader.BuildSeries(periods, new Dictionary<string, CalRow>(StringComparer.OrdinalIgnoreCase), 6, new DateTime(2026, 12, 23));
        Assert.Contains(built.Periods, p => p.Period == "202611");
        Assert.DoesNotContain(built.Periods, p => p.Period == "000001");
    }

    [Fact]
    public async Task AFailedHotListRead_StillFindsTheProjectOnAllActive()   // D67a
    {
        var job = new FinancialsProjectRow { Wbs1 = "30001-01" };
        var found = await MetricDetailWindow.FindProjectAsync("30001-01", hotList => hotList
            ? Task.FromException<FinancialsSnapshot>(new TimeoutException()) : Task.FromResult(new FinancialsSnapshot { Rows = new List<FinancialsProjectRow> { job } }));
        Assert.Same(job, found);
        await Assert.ThrowsAsync<TimeoutException>(() => MetricDetailWindow.FindProjectAsync("x", _ => Task.FromException<FinancialsSnapshot>(new TimeoutException())));
    }

    [Fact]
    public async Task ASourceWithNoName_IsCheckedEachTime()   // D91
    {
        var probes = 0;
        Task<(IReadOnlyList<string>, bool)> Probe() { probes++; return Task.FromResult(((IReadOnlyList<string>)new[] { "AR.X" }, true)); }
        var now = DateTime.UtcNow;
        for (var i = 0; i < 2; i++) await DeltekSchemaValidator.ValidateAsync(DeltekSchemaValidator.UnknownSource + "|cat", Probe, now);
        Assert.Equal(2, probes);
        for (var i = 0; i < 2; i++) await DeltekSchemaValidator.ValidateAsync("kept-rows-server|db|cat", Probe, now);
        Assert.Equal(3, probes);   // a named source is still kept for the hour
    }

    // ── The tools' answers for a read that failed, or with nothing to divide by (1-13, 1-13c, 1-14b, 1-15b, 1-32c) ──
    private static JsonElement Json(string text) => JsonDocument.Parse(text).RootElement;
    private static bool IsNull(JsonElement e, string name) => e.GetProperty(name).ValueKind == JsonValueKind.Null;

    [Fact]
    public void TheTools_GiveNoZeroForAReadThatFailed()
    {
        var u = Json(UtilizationTool.Answer(UtilizationResult.Empty with { DataLoaded = false }, 1));
        Assert.True(IsNull(u, "pct") && IsNull(u, "totalHours") && IsNull(u, "topProjects"));
        Assert.Contains("failed", u.GetProperty("notLoaded").GetString(), StringComparison.Ordinal);
        var rowsOnly = Json(UtilizationTool.Answer(Hours with { ProjectRowsLoaded = false }, 1));
        Assert.Equal(0.8, rowsOnly.GetProperty("pct").GetDouble());
        Assert.True(IsNull(rowsOnly, "topProjects"));
        Assert.True(IsNull(Json(UtilizationTool.Answer(new UtilizationResult(0, 0, Array.Empty<UtilizationProjectRow>()), 1)), "pct"));

        var noBilling = Json(CollectionExposureTool.Answer(ArFinancialsResult.Empty with { FirmwideOutstandingCadEquiv = 500 }, RecentBilledResult.Empty, 1));
        Assert.True(IsNull(noBilling, "ratio") && IsNull(noBilling, "billed90CadEquiv"));
        Assert.Contains("read of the recent billing failed", noBilling.GetProperty("ratioNote").GetString(), StringComparison.Ordinal);
        var ratio = Json(CollectionExposureTool.Answer(ArFinancialsResult.Empty with { FirmwideOutstandingCadEquiv = 500 }, RecentBilledResult.Empty with { DataLoaded = true, Billed90 = 250 }, 1));
        Assert.Equal(2.0, ratio.GetProperty("ratio").GetDouble());

        var h = Json(FirmHealthTool.Answer(FirmHealthService.Compose(1_000, null, 100, 202512, 202611), 1));
        Assert.True(IsNull(h, "directLaborCost12Mo") && IsNull(h, "netMultiplier") && IsNull(h, "laborMargin12Mo"));
        Assert.Equal((1_000.0, 202512), (h.GetProperty("netServiceRevenue12Mo").GetDouble(), h.GetProperty("fromPeriod").GetInt32()));
        Assert.Contains(FirmHealthResult.FailedLabour, h.GetProperty("notLoaded").GetString(), StringComparison.Ordinal);

        var b = Json(BacklogTool.Answer(BacklogResult.Empty with { Failure = "The jobs read failed." }, 1));
        Assert.True(IsNull(b, "firmwide") && IsNull(b, "topProjects") && IsNull(b, "activeProjectCount"));
        Assert.Contains("The jobs read failed.", b.GetProperty("notLoaded").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public void AJobWithNoFee_HasNoBilledShare()   // 1-32c
    {
        var none = new Dictionary<string, (double Posted, double Unposted)>();
        var result = BacklogService.Compose(new[] { Active("30001-01", 0), Active("30002-01", 100) }, none, new Dictionary<string, double>(), 1.39);
        Assert.Null(result.TopProjects.Single(p => p.Wbs1 == "30001-01").PercentBilled);
        Assert.Equal(0.0, result.TopProjects.Single(p => p.Wbs1 == "30002-01").PercentBilled);
        Assert.Equal((2, 100.0), (result.ActiveProjectCount, result.FirmwideBacklog));
    }

    private static ActiveProjectRow Active(string wbs1, double fee) => new(wbs1, "CAD", fee, "Job", "C", "Client", "PM");

    [Fact]
    public void Utilization_ReadsTodayOnce_ForItsTwoReads()   // 1-13c
    {
        var src = Source("Kor.Operations.Business", "UtilizationService.cs");
        Assert.Equal(2, src.Split("Last30DaysWindow(").Length - 1);   // its declaration, and one call
    }

    // ── The P&L pages ──
    private static DataTable Statement(params (string Section, string Line, string Kind, short? Code, int Sort, decimal Nov, string Bucket)[] rows)
    {
        var dt = new DataTable();
        foreach (var c in new[] { "Section", "LineItem", "RowKind", GlProfitLossService.TotalBucketColumn }) dt.Columns.Add(c, typeof(string));
        dt.Columns.Add("LineGroupCode", typeof(short));
        dt.Columns.Add("SectionSort", typeof(int));
        dt.Columns.Add("Nov", typeof(decimal));
        foreach (var r in rows) dt.Rows.Add(r.Section, r.Line, r.Kind, r.Bucket, r.Code is { } code ? code : (object)DBNull.Value, r.Sort, r.Nov);
        return dt;
    }

    [Fact]
    public void APostedFigureItsLedgerRowsDoNotExplain_IsMarked_WithItsTotals()   // 1-16a
    {
        var dt = Statement(("Revenue", "Fees", "Detail", 56, 1, 1_000m, "Income"), ("Revenue", "Job Cost Variance", "Detail", 120, 1, 31.13m, "Income"), ("Expenses", "Rent", "Detail", 41, 2, -400m, "Expense"),
            ("Revenue", "Total", "SectionTotal", null, 1, 1_031.13m, ""), ("Expenses", "Total", "SectionTotal", null, 2, -400m, ""),
            ("Summary", "Total Revenue", "GrandTotal", null, -1, 1_031.13m, ""), ("Summary", "Total Expenses", "GrandTotal", null, -1, -400m, ""), ("Summary", "Net Income", "GrandTotal", null, -1, 631.13m, ""));
        // Fees: a later posting run (9) is in the ledgers and not in the GL yet, which explains it. Variance: 31.13 with no row. Rent agrees.
        var check = GlProfitLossService.ApplyTieCheck(dt, new[] { 202611 }, new[] { "Nov" }, new (short, int, int, decimal)[] { (56, 202611, 5, 1_000m), (56, 202611, 9, -200m), (120, 202611, 5, 0.01m), (41, 202611, 5, -400m) });

        Assert.Equal((3, "Job Cost Variance"), (check.Compared, Assert.Single(check.NotExplained).LineItem));
        Assert.Contains($"1 of 3 posted figures are NOT EXPLAINED by their ledger rows", check.Note, StringComparison.Ordinal);
        string Mark(string line, string section) => dt.Rows.Cast<DataRow>().Single(r => (string)r["LineItem"] == line && (string)r["Section"] == section)[GlProfitLossService.TieColumn("Nov")] as string ?? "";
        Assert.Contains("NOT EXPLAINED by posting order", Mark("Job Cost Variance", "Revenue"), StringComparison.Ordinal);
        foreach (var (line, section) in new[] { ("Total", "Revenue"), ("Total Revenue", "Summary"), ("Net Income", "Summary") }) Assert.Contains("Job Cost Variance", Mark(line, section), StringComparison.Ordinal);
        foreach (var (line, section) in new[] { ("Fees", "Revenue"), ("Rent", "Expenses"), ("Total", "Expenses"), ("Total Expenses", "Summary") }) Assert.Equal("", Mark(line, section));
        Assert.Contains("[ledger rows do not explain", GlProfitLossService.ShownLineItem(dt.Rows[1]), StringComparison.Ordinal);
        Assert.Contains("NOT compared", new GlProfitLossService.PostedTieCheck(false, "x", 0, Array.Empty<GlProfitLossService.PostedTieCell>()).Note, StringComparison.Ordinal);
    }

    [Fact]
    public void AGapUnderADollar_MarksNothing_AndAMarkNeverSetsTheWeight()   // 1-16a: 4 cents underlined Net Income on 23 Dec; totals lost their bold
    {
        DataTable With(decimal posted) => Statement(("Revenue", "Job Cost Variance", "Detail", 120, 1, posted, "Income"), ("Summary", "Net Income", "GrandTotal", null, -1, posted, ""));
        (int Marked, string Net) Check(DataTable dt) => (GlProfitLossService.ApplyTieCheck(dt, new[] { 202611 }, new[] { "Nov" }, new (short, int, int, decimal)[] { (120, 202611, 5, 191.98m) }).NotExplained.Count, dt.Rows[1][GlProfitLossService.TieColumn("Nov")] as string ?? "");
        Assert.Equal((0, ""), Check(With(192.02m)));
        var dollar = Check(With(192.98m));
        Assert.Equal(1, dollar.Marked);
        Assert.Contains("Job Cost Variance", dollar.Net, StringComparison.Ordinal);
        Assert.DoesNotContain("FontWeightProperty", Source("Kor.Operations.App", "Financials", "PnlPresenterParts.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public void ThePostedDrill_SaysTheCents_AndDoesNotSayItsRowsAreTheLines()   // 1-16b, 1-16c
    {
        static GlProfitLossService.LedgerTransactionDrilldownRow Row(int seq, decimal amount) => new("AP", 202611, null, "", "", "", "", "", amount, 1) { PostSeq = seq };
        Assert.Contains($"Difference {0.31m:C2} NOT EXPLAINED", GlProfitLossService.TieToPostedLine(new[] { Row(1, 100m) }, 100.31m).Summary, StringComparison.Ordinal);
        var split = GlProfitLossService.TieToPostedLine(new[] { Row(1, 100m), Row(2, 40m) }, 100m).Summary;
        Assert.Contains("the first 1 grouped entries add up to it", split, StringComparison.Ordinal);
    }

    [Fact]
    public void AGroupTypeCountedAsIncomeAndExpense_IsRefused_InPlainWords()   // 1-19b, 1-42
    {
        var e = Assert.Throws<InvalidOperationException>(() => GlProfitLossService.SumShownSections(new (short, short)[] { (1, 4) }, new (short, short?)[] { (56, 1) }, new Dictionary<short, decimal> { [56] = 1m },
            new HashSet<short> { 4, 8 }, new HashSet<short> { 5, 8 }));
        Assert.Contains("group type 8 as income and as expense at once", e.Message, StringComparison.Ordinal);
        var none = Assert.Throws<InvalidOperationException>(() => GlProfitLossService.SumShownSections(Array.Empty<(short, short)>(), Array.Empty<(short, short?)>(), new Dictionary<short, decimal>(), new HashSet<short> { 4 }, new HashSet<short> { 5 }));
        Assert.DoesNotContain("GLParent", none.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TheNotes_NameAFourthOrg_AndAChartOfUnfinishedMonths()   // 1-36, D77
    {
        Assert.Empty(BilledFinancialsService.NotesFor(new[] { "CAD", " usa ", "BCC" }, false));
        Assert.Contains("org XYZ", Assert.Single(BilledFinancialsService.NotesFor(new[] { "CAD", "XYZ" }, false)), StringComparison.Ordinal);
        Assert.Contains("rows of no org", GlProfitLossService.OtherOrgsNote(new string?[] { null }), StringComparison.Ordinal);
        Assert.Equal(FinancialCaveats.UnfinishedMonthsCharted, Assert.Single(BilledFinancialsService.NotesFor(Array.Empty<string?>(), true)));
        var vm = new BilledFinancialsViewModel(new FinancialsOptions());
        vm.ApplySummary(Billed(new[] { 202611 }, 100m) with { Notes = new[] { "the note" } }, "CAD");
        Assert.Equal("the note", vm.ResultNotes);
    }

    private static BilledFinancialsResult Billed(int[] periods, decimal revenue, int? maxBilled = null) => new(periods, periods.Select(p => p.ToString()).ToArray(),
        new[] { new BilledLine("Revenue", "Total Revenue", "GrandTotal", 0, 0, periods.ToDictionary(p => p, _ => revenue)) },
        Array.Empty<decimal>(), Array.Empty<decimal>(), Array.Empty<decimal>(), Array.Empty<string>(), maxBilled ?? periods[^1], new BilledPostedReconciliation(revenue, revenue, 0m, periods[^1]));

    [Fact]
    public void AMonthWhoseInvoiceWasReversed_IsStillTheLastInvoicedMonth()   // D84b
    {
        var vm = new BilledFinancialsViewModel(new FinancialsOptions());
        vm.ApplySummary(Billed(new[] { 202609, 202610 }, 0m, maxBilled: 202612) with { LastInvoicedPeriodInRange = 202610 }, "CAD");
        Assert.Contains(FinancialPostingPeriodLabels.BilledThrough(202610), vm.AsOfLabel, StringComparison.Ordinal);
    }

    [Fact]
    public void AskIsToldSignedTrends()   // 1-37
    {
        static string Told(bool flip) { var sb = new StringBuilder(); var s = flip ? 1m : -1m;
            PnlPresenterParts.AppendPostedTrends(sb, new GlProfitLossService.BuildResult(new DataTable(), new[] { 202610, 202611 }, new[] { "Oct", "Nov" }, new[] { -s, -2 * s }, new[] { 10m, 20m }, new[] { 5m, 5m }, new[] { "Oct", "Nov" }, 202611, flip)
            { RevenueTrendSigned = new[] { -10m * s, -20m * s }, ExpenseTrendSigned = new[] { -5m * s, -5m * s } }); return sb.ToString(); }
        foreach (var flip in new[] { true, false })
        {
            Assert.Contains("Revenue trend (revenue positive) (oldest → newest): Oct=-10, Nov=-20", Told(flip), StringComparison.Ordinal);
            Assert.Contains("falling", Told(flip).Split('\n').Single(l => l.StartsWith("Revenue trend", StringComparison.Ordinal)), StringComparison.Ordinal);
            Assert.Contains("a net credit) (oldest → newest): Oct=5, Nov=5", Told(flip), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void ALongSectionName_KeepsItsNameInItsTotal()   // 1-39
    {
        var dt = Statement(("Costs of sales and of services provided to clients", "Total", "SectionTotal", null, 1, 1m, ""));
        Assert.Equal("Costs of sales and of services provided... section total", GlProfitLossService.ShownLineItem(dt.Rows[0]));
    }

    private static readonly FxRates Fx = FxRates.Build(new[] { new FxDailyRate(new DateOnly(2025, 6, 2), 1.40m), new FxDailyRate(new DateOnly(2026, 6, 2), 1.39m) },
        Array.Empty<FxYearFinalRate>(), FxConfiguredRates.From(new FinancialsOptions { BilledUsdToCadRate = "1.36" }), new DateOnly(2026, 12, 22));

    [Fact]
    public void ADrillsCaption_NamesTheRateOfItsMonth()   // 1-41
    {
        Assert.Contains("the 2025 average rate: 1.4", PnlPresenterParts.DrillBasis(null, Fx, 202511), StringComparison.Ordinal);
        Assert.DoesNotContain("1.39", PnlPresenterParts.DrillBasis(null, Fx, 202511), StringComparison.Ordinal);
    }

    [Fact]
    public void BothDrills_TakeOneNamePerVendor()   // 1-18b
    {
        Assert.Contains("GROUP BY Vendor", GlProfitLossService.OneNamePerVendorSql("cat"), StringComparison.Ordinal);
        Assert.Contains("LEFT JOIN {OneNamePerVendorSql(catalog)} cv", Source("Kor.Operations.Business", "GlProfitLossService.cs"), StringComparison.Ordinal);
        Assert.Contains("LEFT JOIN {GlProfitLossService.OneNamePerVendorSql(_catalog)} cv", Source("Kor.Operations.Business", "BilledFinancialsService.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public void TheBilledPagesTooltip_DoesNotSayTheGlIsLarger()   // 1-33b
        => Assert.DoesNotContain("which is larger", new BilledFinancialsViewModel(new FinancialsOptions()).ReconciliationTooltip, StringComparison.Ordinal);

    /// <summary>D75: a drill opens at the rates of the result on screen. D79a: a workbook made ready before a refresh is still written after it,
    /// and in Both the two are made ready before the first dialog. D78a: the posted grid's sign is said in Both.</summary>
    [Fact]
    public void ADrillUsesTheScreensRates_AndAPreparedWorkbookOutlivesARefresh() => FinancialsWindowRenderTests.WithTheApp(() =>
    {
        var o = new FinancialsOptions();
        FxRates? askedBilled = null, askedPosted = null;
        var fail = false;
        var billed = new BilledFinancialsPresenter(new BilledFinancialsService(new DeltekOdbcOptions(), o), o, new DataGrid(), new Canvas(), new Polyline(), new Canvas(), new UniformGrid(), new UniformGrid(),
            build: (_, _, _, _, _) => fail ? Task.FromException<BilledFinancialsResult>(new TimeoutException()) : Task.FromResult(Billed(new[] { 202611 }, 100m) with { Fx = Fx }),
            drill: (_, _, _, _, fx, _) => { askedBilled = fx; return Task.FromResult((IReadOnlyList<BilledLedgerTransaction>)Array.Empty<BilledLedgerTransaction>()); });
        Pump(billed.RefreshAsync(false));
        Assert.Equal("", billed.ViewModel.ErrorMessage);
        Pump(billed.LoadDrillAsync("4001.00", 202611, "Revenue", default));
        Assert.Same(Fx, askedBilled);

        var ready = billed.PrepareExport();
        Assert.NotNull(ready);
        fail = true;
        Pump(billed.RefreshAsync(true));
        Assert.Null(billed.PrepareExport());          // nothing on screen now
        var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"kor-kept-{Guid.NewGuid():N}.xlsx");
        var said = "";
        billed.PickPath = (_, _) => path;
        billed.Say = (_, text, _) => said = text;
        try { Pump(billed.SaveAsync(ready!, null)); Assert.Equal(("Export completed.", true), (said, File.Exists(path))); }
        finally { File.Delete(path); }

        var gl = new GlProfitLossPresenter(new Border(), new GlProfitLossService(new DeltekOdbcOptions { Dsn = "kor-test-no-such-dsn" }, o), o, new DataGrid(), new Canvas(), new Polyline(), new Canvas(), new UniformGrid(), new UniformGrid(),
            drill: (_, _, _, _, _, fx, _) => { askedPosted = fx; return Task.FromResult((IReadOnlyList<GlProfitLossService.LedgerTransactionDrilldownRow>)Array.Empty<GlProfitLossService.LedgerTransactionDrilldownRow>()); });
        Assert.Equal("", gl.SignNote);
        const System.Reflection.BindingFlags any = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
        var filters = typeof(GlProfitLossPresenter).GetProperty("AppliedFilters")!;
        filters.SetValue(gl, Activator.CreateInstance(Nullable.GetUnderlyingType(filters.PropertyType)!, (short)1500, "Income Statement", new DateTime(2026, 11, 1), new DateTime(2026, 11, 30), "CAD", false));
        typeof(GlProfitLossPresenter).GetField("_lastResult", any)!.SetValue(gl, new GlProfitLossService.BuildResult(new DataTable(), new[] { 202611 }, new[] { "Nov" }, Array.Empty<decimal>(), Array.Empty<decimal>(), Array.Empty<decimal>(), Array.Empty<string>(), 202611, false) { Fx = Fx });
        Pump(gl.LoadDrillAsync(56, 202611, default));
        Assert.Same(Fx, askedPosted);
        Assert.Equal("Signs: signs as Deltek stores them.", gl.SignNote);

        var view = Source("Kor.Operations.App", "Financials", "GlProfitLossView.xaml.cs");
        Assert.True(view.IndexOf("_sideBySidePostedPresenter.PrepareExport()", StringComparison.Ordinal) is > 0 and var second && second < view.IndexOf("_billedPresenter.SaveAsync(", StringComparison.Ordinal));
        Assert.DoesNotContain(".LoadLedgerTransactionsAsync(", view, StringComparison.Ordinal);
        Assert.Contains("_sideBySidePostedPresenter.SignNote", view, StringComparison.Ordinal);
    });

    private static void Pump(Task task)
    {
        var frame = new DispatcherFrame();
        task.ContinueWith(_ => frame.Continue = false, TaskScheduler.Default);
        Dispatcher.PushFrame(frame);
        task.GetAwaiter().GetResult();
    }

    /// <summary>Review 6799: in Both, the posted grid's notes of the load before stood beside "Loading the figures".</summary>
    [Fact]
    public void ANewLoad_TakesThePostedNotesOfTheLoadBeforeAway()
    {
        var vm = new BilledFinancialsViewModel(new FinancialsOptions());
        vm.SetPostedSideNotes("a note of the load before");
        Assert.Contains("a note of the load before", vm.ResultNotes, StringComparison.Ordinal);
        vm.ClearSummary();
        Assert.Equal("", vm.ResultNotes);
    }

    // ── The Overview, Clients and Forecast pages ──
    [Fact]
    public void AnInvoiceLineWithNoPeriod_IsInTheSplitAndInTheHistoryNote()   // 1-5b, D16
    {
        Assert.Equal((FxRates.NoYear, 100m), FinancialsService.BilledPeriodRow(DBNull.Value, 100m));
        Assert.Equal((2025, 100m), FinancialsService.BilledPeriodRow(202512, 100m));
        Assert.Null(FinancialsService.BilledPeriodRow(202512, DBNull.Value));
        // Package 4's leftover: a period that is no month is of no year; it was priced at the rate of the year its number begins with.
        foreach (var bad in new[] { 0, 202500, 202513, 189912, 210101 }) Assert.Equal((FxRates.NoYear, 100m), FinancialsService.BilledPeriodRow(bad, 100m));
        var byPeriod = FinancialsService.ClientRevenueByPeriod(new[] { ("", "30001", "CAD", 50.0), ("202611", "30001", "CAD", 70.0) }, Fx);
        Assert.Equal(50.0, byPeriod[FinancialsService.NoPeriod]);
        var note = FinancialsService.RevenueHistoryNote(true, new Dictionary<string, double> { [FinancialsService.NoPeriod] = 50 }, null);
        Assert.Contains("invoice lines that hold no period, " + 50.ToString("C0"), note, StringComparison.Ordinal);
        Assert.DoesNotContain("period(s)", note, StringComparison.Ordinal);
    }

    [Fact]
    public void ALabourCodesCost_IsNotOneSumOfTwoCurrencies()   // 2-5
    {
        var cost = new FinancialsService.LaborByCode();
        cost.Add("30001", "90", 1_000);
        cost.Add("39001", "90", 200);
        var note = FinancialsService.LaborCodeNote(new FinancialsService.LaborByCode(), cost, job => job == "39001");
        Assert.Contains($"CAD {1_000:N0} and USD {200:N0} of labour cost, each in its own currency", note, StringComparison.Ordinal);
        Assert.Contains("LaborCodeNote(t3.Result, t3b.Result, usdJobs.Contains)", Source("Kor.Operations.App", "Financials", "FinancialsService.cs"), StringComparison.Ordinal);
    }

    private static object? Call(object o, string method, params object?[] args) => o.GetType().GetMethod(method, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public)!.Invoke(o, args);

    [Fact]
    public void AForecastThatCannotBeMade_IsADash_AndANegativePaceGivesNoRunway()   // D14, 2-16, 2-8
    {
        Assert.Null(FinancialsViewModel.MonthsOfRunway(1_000, -100, true));
        var vm = FinancialsR3OverviewTests.NewVm(out _);
        Call(vm, "RecomputeForecast", Array.Empty<RevenueMonthRow>(), Array.Empty<FinancialsProjectRow>(), 1.39, true);
        Assert.All(new[] { vm.ForecastTrailing12Text, vm.ForecastTrailing3Text, vm.ForecastNext3Text, vm.ForecastNext12Text, vm.ForecastMonthsOfBacklogDisplay }, t => Assert.Equal("—", t));
        Assert.StartsWith("no pace", vm.ForecastRunwayNote, StringComparison.Ordinal);
        Assert.Contains("(—)", vm.ForecastIdleBacklogNote, StringComparison.Ordinal);       // no backlog: no share of it
        var first = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        Call(vm, "RecomputeForecast", Enumerable.Range(1, 12).Select(i => new RevenueMonthRow { MonthStart = first.AddMonths(-i), Revenue = 100, IsActual = true }).Reverse().ToArray(), Array.Empty<FinancialsProjectRow>(), 1.39, true);
        Assert.Equal(1_200.ToString("C0"), vm.ForecastTrailing12Text);
        Assert.Equal("—", vm.ClientsRepeatPercentText);                                       // no client with a valued job
        Assert.Equal("—", vm.TopClientPercentOfTotalText);
        var xaml = Source("Kor.Operations.App", "Financials", "FinancialsWindow.xaml");
        foreach (var bound in new[] { "ForecastTrailing12Text", "ForecastTrailing3Text", "ForecastNext3Text", "ForecastNext12Text", "ClientsRepeatPercentText", "TopClientPercentOfTotalText", "OverviewCardLine", "ForecastFxNote" })
            Assert.Contains("{Binding " + bound, xaml, StringComparison.Ordinal);
        foreach (var box in new[] { "EngRate", "DraftRate", "TargetBilling" })                 // 2-4: 185.49 read 185
            Assert.Contains("{Binding " + box + ", UpdateSourceTrigger=LostFocus, StringFormat={}{0:0.##}}", xaml, StringComparison.Ordinal);
    }

    [Fact]
    public void TheOverviewCard_TheForecastRates_AndAFailedLoad_SayWhatIsShown()   // 2-12, 2-35c, 2-19a
    {
        var vm = FinancialsR3OverviewTests.NewVm(out _);
        Assert.StartsWith(vm.ShowWatchlistOnly ? "The hot-list projects'" : "Every active project's", vm.OverviewCardLine, StringComparison.Ordinal);
        var note = FinancialsViewModel.ForecastFxNoteFor(Fx, new[] { new RevenueMonthRow { MonthStart = new DateTime(2025, 12, 1) }, new RevenueMonthRow { MonthStart = new DateTime(2026, 11, 1) } });
        Assert.Contains("2025 1.4", note, StringComparison.Ordinal);
        Assert.Contains("2026 1.39", note, StringComparison.Ordinal);
        Assert.Null(FinancialsViewModel.ForecastFxNoteFor(Fx, null));
        var src = Source("Kor.Operations.App", "Financials", "FinancialsViewModel.cs");
        Assert.DoesNotContain("try Refresh.\\n\\n", src, StringComparison.Ordinal);
        Assert.Contains("The technical detail is in the log.", src, StringComparison.Ordinal);
        Assert.Equal(2, src.Split("AppendLine($\"  {FinancialCaveats.AssumeSupplierCostOnJobs}\")").Length - 1);   // 2-35b: a job's and a client's profit
        Assert.Contains("\"  {0} {1} ({2}): {3} {4:N0}\"", src, StringComparison.Ordinal);                        // 2-35e: a balance with its currency
    }

    private static string Source(params string[] parts)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var path = System.IO.Path.Combine(new[] { dir.FullName }.Concat(parts).ToArray());
            if (File.Exists(path)) return File.ReadAllText(path).Replace("\r\n", "\n");
        }
        throw new FileNotFoundException(string.Join("/", parts));
    }
}
