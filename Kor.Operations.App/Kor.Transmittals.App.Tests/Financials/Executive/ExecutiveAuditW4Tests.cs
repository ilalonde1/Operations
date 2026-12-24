#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Kor.Operations.Data;
using Kor.Operations.Financials;
using Kor.Operations.Financials.Loaders;
using Xunit;
using T = Kor.Operations.Tests.Financials.Executive.ExecutiveSummaryTestSupport;

namespace Kor.Operations.Tests.Financials.Executive;

/// <summary>
/// Codex whole audit of 20 Dec, worker 4 (D56-D70), Executive Summary side. Built on ExecutiveSummaryTestSupport /
/// SyntheticDeltekData, the same pattern as FailedReadIsUnavailableTests (D55). Compares: tile / trend / alert text and
/// rows built from synthetic data with a part marked as failed or shaped as Codex described; the window, grouping,
/// overlay-matching and weekly helpers. Does NOT compare: the Deltek SQL (read in code), the loaders setting the flags
/// (read in code), WPF windows. Same-class fault it would miss: a new tile reading a part's fields without its flag.
/// </summary>
public sealed class ExecutiveAuditW4Tests
{
    private const string Billings = "Billings (Invoiced) (latest 1 / 3 periods)";
    private const string ArTrend = "AR Outstanding (Recent Months)";

    [Fact]
    public void D56_AFailedRevenueRead_IsUnavailable()
    {
        var deltek = SyntheticDeltekData.Default(revenue30: 0, billed30: 0, revenue90: 0, billed90: 0) with { RevenueLoaded = false };
        Assert.Contains("failed", T.Trend(T.Build(deltek: deltek), Billings).StatusMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void D56_AFailedRealtimeRead_SaysSo_NotZeroSince()
    {
        var deltek = SyntheticDeltekData.Default() with { RealtimeOverlayLoaded = false, LedgerArInvoicedSincePeriod = 0 };
        Assert.Contains("read failed", T.Trend(T.Build(deltek: deltek), Billings).ValueText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void D56_AFailedTimesheetRead_IsFailed_NotNoHours()
    {
        var deltek = SyntheticDeltekData.Default() with { UtilizationLoaded = false, UtilizationTotalHours30 = 0 };
        Assert.Contains("failed", T.Kpi(T.Build(deltek: deltek), "Utilization").StatusMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void D57_TwelveWholeMonths_OnTwentiethOfDecember()
    {
        var w = FirmHealthService.Trailing12MonthWindow(new DateTime(2026, 12, 20));
        Assert.Equal(202512, w.FromPeriod);
        Assert.Equal(202611, w.ToPeriod);
        Assert.Equal(new DateTime(2025, 12, 1), w.Start);
        Assert.Equal(new DateTime(2026, 12, 1), w.EndExclusive);
        Assert.Equal(12, ((w.EndExclusive.Year - w.Start.Year) * 12) + w.EndExclusive.Month - w.Start.Month);
    }

    [Fact]
    public void D58_ThirtyDates_NoFuture()
    {
        var today = new DateTime(2026, 12, 20);
        var (start, end) = UtilizationService.Last30DaysWindow(today);
        Assert.Equal(30, (end - start).Days);
        Assert.Equal(today, end);
    }

    [Fact]
    public void D59_CashHistoryTotal_IsCadEquivalent_AndANegativeBccIsShown()
    {
        var deltek = SyntheticDeltekData.Default(cashCad: 100, cashUsa: 100, cashBcc: -10, cashFx: 1.36);
        var kpi = T.Kpi(T.Build(deltek: deltek), "Cash Position");
        T.AssertClose(100 + 136 - 10, kpi.CashHistoryRows!.Single().Total);
        Assert.Contains("BCC", kpi.SubText, StringComparison.Ordinal);
    }

    [Fact]
    public void D60_AFailedOverlay_IsGlOnly_InTheCaption()
    {
        var deltek = SyntheticDeltekData.Default() with { CashOverlayLoaded = false };
        Assert.Contains("GL ONLY", T.Kpi(T.Build(deltek: deltek), "Cash Position").SubText, StringComparison.Ordinal);
    }

    /// <summary>Row 10464: the newest period is often an unfinished month, so the caption calls nothing a month-end, and the
    /// added part is what the GL summary lacks, whatever its date.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheCashCaption_SaysWhatIsAdded_AndNamesNoMonthEnd(bool overlayLoaded)
    {
        var text = T.Kpi(T.Build(deltek: SyntheticDeltekData.Default() with { CashOverlayLoaded = overlayLoaded }), "Cash Position").SubText;
        Assert.Contains("up to Apr 2026", text, StringComparison.Ordinal);   // the month in words, not the period number (row 10707, the second look)
        Assert.DoesNotContain("202604", text, StringComparison.Ordinal);
        Assert.Contains("not yet in the GL summary", text, StringComparison.Ordinal);
        foreach (var wrong in new[] { "at the end of", "month-end", "dated after" })
            Assert.DoesNotContain(wrong, text, StringComparison.OrdinalIgnoreCase);
    }

    private static readonly (string, string)[] Banks = { ("1110.00", "CAD"), ("1111.00", "CAD"), ("1120.00", "USA"), ("1121.00", "USA") };

    /// <summary>Row 10464: a ledger line on no single bank account was left out with only a log warning. CAD and USD stay apart.</summary>
    [Fact]
    public void LedgerLinesThatMatchNoBankAccount_AreAddedUp_PerCurrency()
    {
        var matched = new Dictionary<(string Account, string Org, string Period), CashFinancialsService.CashLedgerSum>();
        static CashFinancialsService.CashLedgerAmount Line(string account, string org, double amount) => new(account, org, "202612", amount, 1, Math.Abs(amount), 1);
        var left = CashFinancialsService.MatchLedgerLines(Banks, new[]
        {
            Line("1110.00", "CAD", 500.0), Line("1110", "CAD", 50.0),            // the account, then its short form
            Line("1199.00", "CAD", 1_000.0), Line("1110.00", "HOLD", -200.0),    // no such account; an org with no bank
            Line("1199.00", "USA", 300.0),
        }, matched, new HashSet<string>());
        Assert.Equal((800.0, 300.0), (left.Cad, left.Usd));
        Assert.Equal((1_200.0, 300.0, 3), (left.GrossCad, left.GrossUsd, left.Lines));   // third review 1-9d
        Assert.Equal(550.0, Assert.Single(matched).Value.ToDate, 6);
    }

    [Theory]
    [InlineData(1_000, 500, "CAD 1,000 and USD 500")]
    [InlineData(-1_000, 0, "CAD -1,000")]
    [InlineData(0, 0, null)]
    public void TheCashTile_StatesUnmatchedLedgerLines_WhenThereAreAny(double cad, double usd, string? says)
    {
        var text = T.Kpi(T.Build(deltek: SyntheticDeltekData.Default() with { CashUnmatchedCad = cad, CashUnmatchedUsd = usd }), "Cash Position").SubText;
        if (says is null) Assert.DoesNotContain("not matched to a bank account", text, StringComparison.Ordinal);
        else Assert.Contains("Ledger lines not matched to a bank account: " + says, text, StringComparison.Ordinal);
    }

    /// <summary>Row 10464: open AR on lines with no date is in the total and in no age bucket; the tiles and the detail say so.</summary>
    [Theory]
    [InlineData(2_500)]
    [InlineData(0)]
    public void UndatedAr_IsStated_WhenThereIsAny(double undated)
    {
        var rows = new[] { new ArProjectOutstandingRow("P1", "Job", "PM", 10_000, 7_500 - undated, 0, 2_500, 0, new DateTime(2026, 6, 1), undated) };
        var kpis = T.Build(deltek: SyntheticDeltekData.Default(arProjectRows: rows));
        var amount = undated.ToString("C0");
        foreach (var title in new[] { "AR Outstanding", "AR > 60 Days" })
            Assert.Equal(undated > 0, T.Kpi(kpis, title).SubText.Contains($"{amount} CAD-equivalent of open AR has no due or invoice date", StringComparison.Ordinal));

        var detail = new MetricDetailVm(MetricKind.Kpi, "AR Outstanding", "", "", "", arOutstandingRows: T.Kpi(kpis, "AR Outstanding").ArOutstandingRows);
        Assert.Equal(undated > 0, detail.ArAgingSummaryText.Contains($"No date {amount}", StringComparison.Ordinal));
    }

    /// <summary>E5 (Codex second review): December was partly in the GL summary, so the app looked only for lines dated after
    /// December and left out the rest of it (live 21 Dec 2026: 17,062.50). What the summary lacks is added, never twice.</summary>
    [Fact]
    public void E5_APartlySummarisedMonth_StillCountsItsUnpostedCash()
    {
        (string, string) cad = ("1110.00", "CAD"), usa = ("1170.00", "USA"), old = ("1120.00", "CAD");
        static (string Account, string Org, string Period) Dec((string Account, string Org) a) => (a.Account, a.Org, "202612");
        var (add, noLine) = CashFinancialsService.UnpostedCash(
            new Dictionary<(string Account, string Org, string Period), CashFinancialsService.CashLedgerSum> { [Dec(cad)] = new(80_132.57, 9), [Dec(usa)] = new(500.10, 1) },
            new Dictionary<(string Account, string Org, string Period), double> { [Dec(cad)] = 63_070.07, [Dec(usa)] = 500.10, [Dec(old)] = 25.0 });
        Assert.Equal(17_062.50, add[cad], 2);
        Assert.False(add.ContainsKey(usa));   // fully in the summary: nothing to add
        // Third review 1-8a: in the summary with no ledger line at any date. It was taken off (-25); it stays, and is said.
        Assert.False(add.ContainsKey(old));
        Assert.Equal(25.0, Assert.Single(noLine).Value, 2);
        Assert.Equal("202610", CashFinancialsService.OverlayFromPeriod("202612"));
        Assert.Equal("202511", CashFinancialsService.OverlayFromPeriod("202601"));
        Assert.Equal("", CashFinancialsService.OverlayFromPeriod("n/a"));
    }

    [Fact]
    public void D60_TwoAccountsSharingAPrefix_AreToldApart()
    {
        var banks = new[] { ("1110.00", "CAD"), ("1110.10", "CAD") };
        Assert.Equal(("1110.10", "CAD"), CashFinancialsService.MatchOverlayAccount(banks, "1110.10", "CAD"));
        Assert.Null(CashFinancialsService.MatchOverlayAccount(banks, "1110", "CAD"));
        Assert.Equal(("1170.00", "USA"), CashFinancialsService.MatchOverlayAccount(new[] { ("1170.00", "USA") }, "1170", "USA"));
    }

    [Fact]
    public void D61_AlertRows_CarryTheOver60Amount_NotTheWholeBalance()
    {
        var ar = new[] { new ArProjectOutstandingRow("P001", "A", "PM", 100, 30, 0, 0, 70, null) };
        var alert = T.Alert(T.Build(deltek: SyntheticDeltekData.Default(arProjectRows: ar)), "AR > 60 Days");
        T.AssertClose(70, alert.ArOutstandingRows!.Single().Total);
    }

    [Fact]
    public void D61_ACreditOffsettingAnOverdueDebit_IsNotTheAllClear()
    {
        var invoices = new[]
        {
            new ArInvoiceOutstandingRow("P001", "A", "PM", "I1", "C", "Client", null, DateTime.Today.AddDays(-91), 91, 100),
            new ArInvoiceOutstandingRow("P001", "A", "PM", "I2", "C", "Client", null, DateTime.Today.AddDays(-91), 91, -100),
        };
        var deltek = SyntheticDeltekData.Default(arInvoiceRows: invoices, arOver60: 0);
        var alert = T.Alert(T.Build(deltek: deltek), "AR > 60 Days");
        Assert.DoesNotContain("No open AR", alert.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void D62_SparseMonths_AreFilled_AndFutureOnlyIsNotClosed()
    {
        var today = new DateTime(2026, 12, 20);
        var pr = new Dictionary<string, PrAgg>
        {
            ["202601"] = new("202601", 10, 10, 100),
            ["202604"] = new("202604", 20, 20, -40),
        };
        var series = RevenueLoader.BuildSeries(pr, new Dictionary<string, CalRow>(), points: 12, today);
        Assert.Equal(new[] { "202601", "202602", "202603", "202604" }, series.Periods.Select(p => p.Period));
        Assert.Equal(new[] { 100d, 100d, 100d, 60d }, series.Periods.Select(p => p.Ar));

        var futureOnly = new Dictionary<string, PrAgg> { ["202701"] = new("202701", 5, 5, 5) };
        Assert.Empty(RevenueLoader.BuildSeries(futureOnly, new Dictionary<string, CalRow>(), points: 12, today).Periods);
    }

    [Fact]
    public void D62_AnEmptyScope_HasNoArTrend()
    {
        var trend = T.Trend(T.Build(snap: SyntheticSnapshot.Empty()), ArTrend);
        Assert.Equal("Data unavailable", trend.ValueText);
    }

    [Fact]
    public void D63_ABilledProject_IsInTheBillingsList()
    {
        var deltek = SyntheticDeltekData.Default() with
        {
            RevenuePayerRows = new[] { new TrendPayerAmountRow("P001", "One", 100) },
            BilledPayerRows = new[] { new TrendPayerAmountRow("P001", "One", 80), new TrendPayerAmountRow("P002", "Two", 50) },
        };
        var rows = T.Trend(T.Build(deltek: deltek), Billings).TrendPayerRows!;
        var p2 = Assert.Single(rows, r => r.Wbs1 == "P002");
        T.AssertClose(50, p2.BilledAmount!.Value);
    }

    [Fact]
    public void D64_ArWithNoRecentBilling_IsNotZeroExposure()
    {
        var deltek = SyntheticDeltekData.Default(billed90: 0, arScopedOutstanding: 500);
        var status = T.Trend(T.Build(deltek: deltek), Billings).StatusMessage;
        Assert.Contains("not measurable", status, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("0.0%", status, StringComparison.Ordinal);
    }

    [Fact]
    public void D65_TheBurnList_UsesTheAlertsInputs()
    {
        // 50/50 budget, 10 engineering + 80 drafting hours (90% burn), 20% billed: the alert fires and lists it.
        var snap = SyntheticSnapshot.WithProjects(("P001", "One", 100_000, 20_000, 10, 50, "CAD"));
        snap.Rows[0].DraftHrs = 80;
        snap.Rows[0].DraftBudget = 50;
        snap.Headline = FinancialsHeadlineCalculator.Compute(snap.Rows, 1.36);
        var alert = T.Alert(T.Build(snap: snap), "Billing Lagging Burn");
        var row = Assert.Single(alert.BudgetBurnRows!);
        T.AssertClose(0.9, row.PercentUsed);
    }

    [Fact]
    public void D66_OneSeriesPerWeek_TheLastOfEachWeek_AndTheDayIsUpdated()
    {
        var rows = new[]
        {
            new SqlFinancialPortfolioSnapshotStore.SnapshotRow(new DateTime(2026, 12, 14), 1, 1, 2, 4),
            new SqlFinancialPortfolioSnapshotStore.SnapshotRow(new DateTime(2026, 12, 16), 1, 1, 1, 3),
            new SqlFinancialPortfolioSnapshotStore.SnapshotRow(new DateTime(2026, 12, 21), 1, 1, 5, 7),
        };
        var weekly = SqlFinancialPortfolioSnapshotStore.LastPerWeek(rows);
        Assert.Equal(new[] { 1, 5 }, weekly.Select(r => r.CriticalCount));
        Assert.Contains("UPDATE dbo.FinancialPortfolioSnapshot", SqlFinancialPortfolioSnapshotStore.InsertSql, StringComparison.Ordinal);
    }

    [Fact]
    public void D69_TwoLoaders_KeepTheirOwnCatalog()
    {
        var opts = new Kor.Operations.App.Options.FinancialsOptions();
        var a = new ExecutiveSummaryDeltekLoader(new Kor.Operations.App.Options.DeltekOdbcOptions { Catalog = "CatalogA" }, opts);
        var b = new ExecutiveSummaryDeltekLoader(new Kor.Operations.App.Options.DeltekOdbcOptions { Catalog = "CatalogB" }, opts);
        var blank = new ExecutiveSummaryDeltekLoader(new Kor.Operations.App.Options.DeltekOdbcOptions { Catalog = "" }, opts);
        Assert.Equal("CatalogA", a.Catalog);
        Assert.Equal("CatalogB", b.Catalog);
        Assert.Equal(DeltekCatalogValidator.ResolveCatalog(null), blank.Catalog);
        // Third review D69: the text sent, not only the property, read from A after B was built.
        Assert.Contains("FROM [CatalogA].dbo.GLSummary", a.AllowanceSql, StringComparison.Ordinal);
        Assert.Contains("FROM [CatalogB].dbo.GLSummary", b.AllowanceSql, StringComparison.Ordinal);
    }

    /// <summary>Third review D69: every table named in the texts of the two loaders that take the catalog as an argument is in the
    /// catalog they were given, never the shared default. Read in the source. DOES NOT COVER: the text as sent (these commands
    /// are built on an open connection).</summary>
    [Fact]
    public void D69_TwoLoaders_CommandTextNamesItsOwnCatalog()
    {
        var root = new System.IO.DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !System.IO.Directory.Exists(System.IO.Path.Combine(root.FullName, "Kor.Operations.Business"))) root = root.Parent;
        foreach (var file in new[] { "RevenueLoader.cs", "GlPnlT12moLoader.cs" })
        {
            var code = System.IO.File.ReadAllText(System.IO.Path.Combine(root!.FullName, "Kor.Operations.App", "Financials", "Loaders", file));
            var tables = System.Text.RegularExpressions.Regex.Matches(code, @"\[([^\]]+)\]\.dbo\.");
            Assert.NotEmpty(tables);
            Assert.All(tables, t => Assert.Equal("{catalog}", t.Groups[1].Value));
        }
    }


    private static MetricDetailVm Detail(ExecutiveTrend t) => new(MetricKind.Trend, t.Title, t.ValueText, "", t.StatusMessage, trendPayerRows: t.TrendPayerRows);

    /// <summary>Second review 21 Dec, E1: the card said the AR read failed; opening or copying it showed AR $0, 0.0% and no
    /// reason. Checks the detail's model and copied text, not the window's layout.</summary>
    [Theory]
    [InlineData(Billings)]
    public void E1_AFailedArRead_IsADashWithItsReason_InTheTrendDetail(string title)
    {
        var vm = Detail(T.Trend(T.Build(deltek: SyntheticDeltekData.Default() with { ArLoaded = false, ArPayerRows = Array.Empty<TrendPayerAmountRow>(), ArScopedOutstanding = 0 }), title));
        Assert.Equal(System.Windows.Visibility.Visible, vm.TrendStatusVisibility);
        Assert.All(vm.PagedTrendPayerRows, r => Assert.Equal(("—", "—"), (r.ArOutstandingText, r.ArVsBilledText)));
        Assert.DoesNotContain("0.0%", vm.TrendPayerSummaryText.Replace("100.0%", ""), StringComparison.Ordinal);
        var copied = vm.ToClipboardText();
        Assert.Contains("AR read from Deltek failed", copied, StringComparison.Ordinal);
        Assert.Contains("AR —", copied, StringComparison.Ordinal);
    }

    [Fact]
    public void E1_AFailedBreakdown_LeavesInvoicedBlank_AndNamesNoProjectAsUnbilled()
    {
        var none = Array.Empty<TrendPayerAmountRow>();
        var summary = T.Build(deltek: SyntheticDeltekData.Default() with { RevenuePayerRowsLoaded = false, RevenuePayerRows = none, BilledPayerRows = none });
        var row = Assert.Single(Detail(T.Trend(summary, ArTrend)).PagedTrendPayerRows);
        Assert.Equal("—", row.BilledText);
        Assert.DoesNotContain("no positive billing", T.Trend(summary, Billings).StatusMessage, StringComparison.Ordinal);
    }

    /// <summary>E8: A owes 500 with no recent billing, B was billed 100. A was missing from the list, so its AR did not add up.</summary>
    [Fact]
    public void E8_AProjectWithArAndNoBilling_IsInTheBillingsList_WithNoRatio()
    {
        var deltek = SyntheticDeltekData.Default() with
        {
            RevenuePayerRows = Array.Empty<TrendPayerAmountRow>(),
            BilledPayerRows = new[] { new TrendPayerAmountRow("P002", "B", 100) },
            ArPayerRows = new[] { new TrendPayerAmountRow("P001", "A", 500) },
        };
        var a = Assert.Single(Detail(T.Trend(T.Build(deltek: deltek), Billings)).PagedTrendPayerRows, r => r.Wbs1 == "P001");
        Assert.Equal(500.0.ToString("C0", System.Globalization.CultureInfo.CurrentCulture), a.ArOutstandingText);
        Assert.Equal("n/a", a.ArVsBilledText);
    }
}
