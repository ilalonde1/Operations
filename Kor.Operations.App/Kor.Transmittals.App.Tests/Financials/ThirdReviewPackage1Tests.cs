#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using Kor.Operations.App.Options;
using Kor.Operations.Services;
using Kor.Operations.Financials;
using Kor.Operations.Financials.Loaders;
using Kor.Operations.Tests.Financials.Executive;
using Xunit;
using T = Kor.Operations.Tests.Financials.Executive.ExecutiveSummaryTestSupport;

namespace Kor.Operations.Tests.Financials;

/// <summary>
/// The third Codex review, package 1 (23 Dec 2026): the rows of the Executive Summary, cash and receivables left open by ec95812e.
/// Each test names its row.
/// COMPARES: the figure, the words or the row list each row is about, on built inputs through the code the screen or the tool uses.
/// DOES NOT COMPARE: the SQL as Deltek runs it (three texts are read as text: 1-8b, 1-23a, D62b), nor anything drawn.
/// A same-class fault it would NOT catch: another list that leaves out part of its headline, or another tile built on cash that does
/// not call CashCaveats.
/// </summary>
public sealed class ThirdReviewPackage1Tests
{
    private const string Billings = "Billings (Invoiced) (latest 1 / 3 periods)", ArTrend = "AR Outstanding (Recent Months)";
    private static readonly HashSet<string> NoUsdList = new();
    private static readonly (string Account, string Org)[] Banks = { ("1110.00", "CAD"), ("1170.00", "USA") };

    private static string Source(params string[] parts)
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !Directory.Exists(Path.Combine(d.FullName, "Kor.Operations.Business"))) d = d.Parent;
        return File.ReadAllText(Path.Combine(new[] { d!.FullName }.Concat(parts).ToArray()));
    }

    private static string Def(string key) => FinancialMetricDefinitions.Definitions[key].Description;
    private static CashFinancialsService.CashLedgerAmount Line(string account, string org, double net, double size, int lines = 1, int toDate = 1)
        => new(account, org, "202612", net, lines, size, toDate);
    private static ExecutiveSummaryDeltekData Data => SyntheticDeltekData.Default();
    private static CashFinancialsResult CashRead => CashFinancialsResult.Empty with { DataLoaded = true, Period = "202611", Cad = 100, CombinedCadEquivalent = 100 };

    private static ExecutiveSummaryDeltekData Assembled(CashFinancialsResult cash, FirmHealthResult? health = null)
        => ExecutiveSummaryDeltekLoader.Assemble(cash, new UtilizationResult(80, 100, Array.Empty<UtilizationProjectRow>()), ArFinancialsResult.Empty,
            RevenueLoadResult.Empty with { SeriesLoaded = true, PayerRowsLoaded = true, RealtimeLoaded = true, CalendarLoaded = true },
            health ?? FirmHealthService.Compose(1_200_000, 400_000, 100_000, 202512, 202611), GlPnlT12moLoadResult.Empty with { DataLoaded = true },
            new[] { "30001-01" }, Array.Empty<string>(), Array.Empty<string>(), cashRead: true, arRead: true);

    private static ExecutiveSummaryViewModel Vm() => new((ExecutiveSummaryService)RuntimeHelpers.GetUninitializedObject(typeof(ExecutiveSummaryService)));

    // ── Cash (1-8, 1-9, D59, D60, 1-21, 1-44b) ──

    [Fact]
    public void Cash_PostedWithNoLedgerLine_IsNotTakenOff_AndIsSaid()   // 1-8a, D60
    {
        var ledger = new Dictionary<(string Account, string Org, string Period), CashFinancialsService.CashLedgerSum>
        {
            [("1110.00", "CAD", "202611")] = new(40, 1),
            [("1170.00", "USA", "202612")] = new(0, 2),       // its lines are all dated after today: taken off, as before, and named by PostedAhead
        };
        var posted = new Dictionary<(string Account, string Org, string Period), double>
        {
            [("1110.00", "CAD", "202611")] = 30, [("1110.00", "CAD", "202612")] = 100, [("1170.00", "USA", "202612")] = -500,
        };
        var (unposted, noLine) = CashFinancialsService.UnpostedCash(ledger, posted);
        Assert.Equal(10, unposted[("1110.00", "CAD")]);      // it was -90: the 100 of December was taken off
        Assert.Equal(500, unposted[("1170.00", "USA")]);
        Assert.Equal((("1110.00", "CAD"), 100.0), (Assert.Single(noLine).Key, noLine.Values.Single()));

        var d = Assembled(CashRead with { PostedNoLedgerLineCad = 100 });
        foreach (var title in new[] { "Cash Position", "Liquidity (Cash + AR)" })
        {
            var text = T.Kpi(T.Build(deltek: d), title).SubText;
            Assert.Contains("with no ledger line behind it: CAD 100 of receipts, net", text, StringComparison.Ordinal);
            Assert.Contains(FinancialCaveats.PostedCashNoLedgerLineCounted, text, StringComparison.Ordinal);
        }
        Assert.Equal("", CashRead.PostedNoLedgerLineNote());
    }

    [Fact]
    public void CashOverlaySql_LeavesOutLinesThatDoNotPost()   // 1-8b
    {
        var sql = CashFinancialsService.OverlaySql("CAT", "LedgerMisc", 3);
        Assert.Contains("AND " + LedgerSql.PostsToGl(), sql, StringComparison.Ordinal);
        Assert.Equal(7, sql.Count(c => c == '?'));   // three dates, the first period, three prefixes
    }

    [Fact]
    public void Overlay_SamePrefixOtherAccount_IsUnmatched()   // 1-9c
    {
        Assert.Null(CashFinancialsService.MatchOverlayAccount(Banks, "1110.10", "CAD"));
        Assert.Equal(("1110.00", "CAD"), CashFinancialsService.MatchOverlayAccount(Banks, "1110", "CAD"));               // the short way to write it
        Assert.Equal(("1110", "CAD"), CashFinancialsService.MatchOverlayAccount(new[] { ("1110", "CAD") }, "1110.00", "CAD"));
    }

    [Fact]
    public void Unmatched_OffsettingLines_StillWarn()   // 1-9d
    {
        var matched = new Dictionary<(string Account, string Org, string Period), CashFinancialsService.CashLedgerSum>();
        var left = CashFinancialsService.MatchLedgerLines(Banks, new[] { Line("1199.00", "CAD", 0, 200, 2, 2), Line("1198.00", "CAD", 0, 0, 1, 0) }, matched, NoUsdList);
        Assert.Empty(matched);
        Assert.Equal(new CashUnmatched(0, 0, 200, 0, 2), left);   // the second holds only lines dated after today

        var text = T.Kpi(T.Build(deltek: Assembled(CashRead with { Unmatched = left })), "Cash Position").SubText;
        Assert.Contains("not matched to a bank account: CAD 0 net, of 200 in and out", text, StringComparison.Ordinal);
        Assert.DoesNotContain("not matched", T.Kpi(T.Build(deltek: Assembled(CashRead)), "Cash Position").SubText, StringComparison.Ordinal);
    }

    [Fact]
    public void ALineOnAListedUsDollarAccount_IsUsDollars_MatchedOrNot()   // 1-9e
    {
        var usd = new HashSet<string> { "1199" };
        var left = CashFinancialsService.MatchLedgerLines(Banks, new[] { Line("1199.00", "CAD", 300, 300) },
            new Dictionary<(string Account, string Org, string Period), CashFinancialsService.CashLedgerSum>(), usd);
        Assert.Equal((0.0, 300.0), (left.Cad, left.Usd));
        Assert.Equal("USA", CashFinancialsService.CurrencyGroup("1199.00", "CAD", "CAD", usd));
        Assert.Equal("BCC", CashFinancialsService.CurrencyGroup("1110.00", "", "bcc", usd));
    }

    [Fact]
    public void Cash_NoPropertyAddsUsdToCadUnconverted()   // D59
    {
        Assert.Null(typeof(ExecutiveSummaryDeltekData).GetProperty("CashTotal"));
        foreach (var type in new[] { typeof(CashFinancialsResult), typeof(CashHistoryPoint), typeof(CashUnpostedOverlay) })
            Assert.Null(type.GetProperty("Total"));
        Assert.DoesNotContain("Cad + Usa + Bcc", Source("Kor.Operations.Business", "CashFinancialsService.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public void Liquidity_SaysOfItsCash_WhatCashPositionSays()   // 1-9f, 1-21a, 1-21b, 1-21c, 1-44b
    {
        var d = Data with { CashUnmatchedCad = 1_000, CashUnmatchedGrossCad = 1_000, CashUnmatchedLines = 1, CashPostedAheadNote = "Posted ahead." };
        var caveats = ExecutiveSummaryService.CashCaveats(d);
        foreach (var words in new[] { "not matched to a bank account: CAD 1,000 (last", "Posted ahead.", FinancialCaveats.CashBalanceDateAssumed, FinancialCaveats.AssumeCashIncludes1120 })
            Assert.Contains(words, caveats, StringComparison.Ordinal);
        var kpis = T.Build(deltek: d);
        Assert.Contains(caveats, T.Kpi(kpis, "Cash Position").SubText, StringComparison.Ordinal);
        Assert.Contains(caveats, T.Kpi(kpis, "Liquidity (Cash + AR)").SubText, StringComparison.Ordinal);
        Assert.Contains("the last 12 months that have an entry", T.Kpi(kpis, "Cash Position").SubText, StringComparison.Ordinal);
        Assert.DoesNotContain("all bank GL balances", Def("Exec_Liquidity"), StringComparison.Ordinal);
    }

    // ── Receivables (1-10, D61, 1-22, 1-23) ──

    [Fact]
    public void Ar_BlankJobInvoice_IsARow_AndTheRowsAddUp()   // 1-10a, D61, 1-22c
    {
        var byWbs = new Dictionary<string, ArProjectOutstandingRow>(StringComparer.OrdinalIgnoreCase);
        ArFinancialsService.AddProjectRow(byWbs, new ArProjectOutstandingRow("30001-01", "A", "PM", 100, 100, 0, 0, 0, null));
        ArFinancialsService.AddProjectRow(byWbs, new ArProjectOutstandingRow("", "", "", 70, 0, 0, 0, 70, new DateTime(2026, 1, 1)));
        ArFinancialsService.AddProjectRow(byWbs, new ArProjectOutstandingRow(" ", "", "", 5, 5, 0, 0, 0, null));
        Assert.Equal((75.0, 70.0), (byWbs[ArFinancialsService.NoJobWbs1].Total, byWbs[ArFinancialsService.NoJobWbs1].Aged90Plus));
        Assert.Equal(175.0, byWbs.Values.Sum(r => r.Total));

        // The invoice list and the alert, which said "No open AR over 60 days" beside such an invoice.
        var service = Source("Kor.Operations.Business", "ArFinancialsService.cs");
        Assert.Contains("var w = JobOrNone(GetTrimmed(rd, 0));", service, StringComparison.Ordinal);
        Assert.DoesNotContain(".Length == 0) continue", service, StringComparison.Ordinal);
        var alert = T.Alert(T.Build(deltek: SyntheticDeltekData.Default(arProjectRows: byWbs.Values.ToList())), "AR > 60 Days");
        Assert.Contains("Over 60 days: $70", alert.Message, StringComparison.Ordinal);
        Assert.Equal(ArFinancialsService.NoJobWbs1, Assert.Single(alert.ArOutstandingRows!).Wbs1);
    }

    [Fact]
    public void ArInvoiceRow_NoDate_ShowsADash()   // 1-10c
    {
        static string Days(DateTime? invoiced, DateTime? due) => new ArInvoiceRowVm("1", "", "", "", "", "", invoiced, due, 0, 5).DaysPastDueText;
        Assert.Equal(("—", "0", "0"), (Days(null, null), Days(DateTime.Today, null), Days(null, DateTime.Today)));
    }

    [Fact]
    public void Ar60Rows_OffsettingOldBuckets_JobStays()   // 1-22a
    {
        var rows = new[]
        {
            new ArProjectOutstandingRow("P1", "One", "PM", 0, 0, 0, -100, 100, null),
            new ArProjectOutstandingRow("P2", "Two", "PM", 50, 50, 0, 0, 0, null),
        };
        var built = T.Build(deltek: SyntheticDeltekData.Default(arProjectRows: rows));
        Assert.Equal("P1", Assert.Single(T.Kpi(built, "AR > 60 Days").ArOutstandingRows!).Wbs1);
        Assert.Equal("P1", Assert.Single(T.Alert(built, "AR > 60 Days").ArOutstandingRows!).Wbs1);
    }

    [Fact]
    public void TheAgeOfAnInvoice_IsSaidAsARule_NotAsAReadingOfOneDay()   // 1-22b
    {
        foreach (var text in new[] { T.Kpi(T.Build(), "AR > 60 Days").SubText, Def("Exec_ArOver60"), Def("Alert_ArOver60") })
        {
            Assert.Contains("from the due date when an invoice has one, else from the invoice date", text, StringComparison.Ordinal);
            Assert.DoesNotContain("no open invoice in Deltek has a due date", text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Allowance_NoRows_IsNotAZero_AndAnEntryAheadIsNotInIt()   // 1-23a, 1-23b
    {
        Assert.Null(ExecutiveSummaryDeltekLoader.SumAllowance(Array.Empty<(string, double)>(), 1.39));
        Assert.Equal(239.0, ExecutiveSummaryDeltekLoader.SumAllowance(new[] { ("CAD", 100.0), ("USA", 100.0) }, 1.39)!.Value, 6);
        Assert.Contains("AND Period <= ?", new ExecutiveSummaryDeltekLoader(new DeltekOdbcOptions(), new FinancialsOptions()).AllowanceSql, StringComparison.Ordinal);

        static string Said(double? amount, bool read) => ExecutiveSummaryService.ArQualityText(Data with { ArDoubtfulAllowance = amount, ArDoubtfulAllowanceRead = read });
        Assert.Contains("allowance of $0", Said(0, true), StringComparison.Ordinal);          // entries that add up to nothing
        Assert.Contains("hold no entry on the allowance", Said(null, true), StringComparison.Ordinal);
        Assert.Contains("could not be read", Said(null, false), StringComparison.Ordinal);
    }

    // ── The two trends (D62a, D62b, 1-11, 1-29, 1-30, D66c) ──

    [Fact]
    public void BuildSeries_FutureOnly_IsNoClosedMonth_NotZero()   // D62a
    {
        var d = Data with { BilledSeries = Array.Empty<double>(), RevenueSeries = Array.Empty<double>(), ArSeries = Array.Empty<double>(), SeriesLatestPeriod = "", Billed30 = 0, Billed90 = 0 };
        foreach (var title in new[] { Billings, ArTrend })
        {
            var trend = T.Trend(T.Build(deltek: d), title);
            Assert.Equal("No closed month yet", trend.ValueText);
            Assert.StartsWith("The jobs in scope have no closed month", trend.StatusMessage, StringComparison.Ordinal);
        }
        Assert.Contains("$0", T.Trend(T.Build(deltek: Data with { Billed30 = 0, Billed90 = 0 }), Billings).ValueText, StringComparison.Ordinal);   // a real zero stays
    }

    [Fact]
    public void RecentBilled_MissingMonth_IsAZeroMonth_NotSkipped()   // D62b, 1-11e
    {
        Assert.Equal(new[] { "202611", "202610", "202609" }, RecentBilledService.LastThreeMonths("202611"));
        Assert.Equal(new[] { "202701", "202612", "202611" }, RecentBilledService.LastThreeMonths("202701"));
        foreach (var bad in new[] { "", "0", "202613", "000101" }) Assert.Empty(RecentBilledService.LastThreeMonths(bad));
        Assert.DoesNotContain("TOP 3", Source("Kor.Operations.Business", "RecentBilledService.cs").Replace("TOP 3 used", ""), StringComparison.Ordinal);
    }

    [Fact]
    public void InvoicesSince_SaysItCountsAPeriodStillToCome()   // 1-11d
    {
        string Status(ExecutiveSummaryDeltekData d) => T.Trend(T.Build(deltek: d), Billings).StatusMessage;
        Assert.Contains(FinancialCaveats.FuturePeriodInvoicesCounted, Status(Data with { LedgerArInvoicedSincePeriod = 202612, LedgerArInvoicedSinceLatestPosted = 5 }), StringComparison.Ordinal);
        Assert.DoesNotContain(FinancialCaveats.FuturePeriodInvoicesCounted, Status(Data), StringComparison.Ordinal);   // no such amount on the tile
    }

    [Fact]
    public void ArTrend_LastRowMonthsAgo_IsNotCalledLastClosedMonth()   // 1-29
    {
        var closed = DateTime.Today.AddDays(1 - DateTime.Today.Day).AddMonths(-1);
        string Status(DateTime month) => T.Trend(T.Build(deltek: Data with { SeriesLatestPeriod = month.ToString("yyyyMM", CultureInfo.InvariantCulture) }), ArTrend).StatusMessage;
        Assert.Contains("the last closed month.", Status(closed), StringComparison.Ordinal);
        Assert.DoesNotContain("the last closed month", Status(closed.AddMonths(-7)), StringComparison.Ordinal);
        Assert.Contains("the months closed since have none", Status(closed.AddMonths(-7)), StringComparison.Ordinal);
    }

    [Fact]
    public void CriticalTrend_OnePoint_SaysTwoAreNeeded()   // 1-30, D66c
    {
        string Status(params PortfolioTrendPoint[] points) => ExecutiveSummaryService.Build(SyntheticSnapshot.WithProjects(("P001", "One", 100, 20, 10, 100, "CAD")), points, null, Data)
            .Trends.Single(t => t.Title == "Delivery Risk (Critical Count)").StatusMessage;
        Assert.Contains("a trend needs two", Status(new PortfolioTrendPoint(new DateTime(2026, 12, 21), 1, 1, 7, 9)), StringComparison.Ordinal);
        Assert.Contains("unavailable", Status(), StringComparison.Ordinal);
    }

    // ── The other tiles (D58, 1-28, 1-15, 1-26, 1-32) ──

    [Fact]
    public void Utilization_NetNegativeHours_SaysCorrections()   // D58, 1-28
    {
        string Status(double total, params UtilizationProjectRow[] rows) => T.Kpi(T.Build(deltek: Data with { UtilizationTotalHours30 = total, UtilizationProjectRows = rows }), "Utilization").StatusMessage;
        Assert.Contains("corrections of the last 30 days leave no positive hours", Status(-5), StringComparison.Ordinal);
        Assert.Contains("corrections of the last 30 days", Status(0, new UtilizationProjectRow("P1", -5, -5), new UtilizationProjectRow("P2", 5, 5)), StringComparison.Ordinal);
        Assert.Contains("No timesheet hours found", Status(0), StringComparison.Ordinal);

        var rows = T.Kpi(T.Build(deltek: Data with { UtilizationProjectRows = new[] { new UtilizationProjectRow("CORR", -2, -2), new UtilizationProjectRow("ZERO", 0, 8) } }), "Utilization").UtilizationRows!;
        Assert.Equal(new[] { "ZERO", "CORR" }, rows.Select(r => r.Wbs1));
        Assert.Equal(new[] { "ZERO", "CORR" }, new MetricDetailVm(MetricKind.Kpi, "Utilization", "", "", "", utilizationRows: rows.Reverse().ToList()).PagedUtilizationRows.Select(r => r.Wbs1));
    }

    /// <summary>The look of 23 Dec at b974f4af: the drill is firm-wide, and a job outside the hot list stood there with no name and no PM.</summary>
    [Fact]
    public void Utilization_AJobOutsideTheScope_HasItsNameAndPm()
    {
        var rows = T.Kpi(T.Build(deltek: Data with { UtilizationProjectRows = new[] { new UtilizationProjectRow("OUTSIDE-01", 6, 8, "Outside Tower", "Lee, Pat") } }), "Utilization").UtilizationRows!;
        var row = Assert.Single(rows);
        Assert.Equal("Outside Tower", row.ProjectName);
        Assert.Equal("Lee, Pat", row.Pm);
    }

    [Fact]
    public void NegativeBilling_IsNotCalledZeroDollars_OnTheBanner()   // 1-15a
    {
        var banner = string.Join("\n", Assembled(CashRead, FirmHealthService.Compose(-100, 400_000, 100, 202512, 202611)).LoaderFailureMessages!);
        Assert.Contains("billed is zero or less", banner, StringComparison.Ordinal);
        Assert.DoesNotContain("billed is $0", banner, StringComparison.Ordinal);
    }

    [Fact]
    public void TheWordsOfTheFirmTiles_SayWhatTheCodeDoes()   // 1-15c, 1-26, 1-27
    {
        Assert.DoesNotContain("fixed rate", ExecutiveSummaryService.NsrBasisText, StringComparison.Ordinal);
        Assert.Contains("the US dollar rate of the year they are in", Def("Exec_NetMultiplier"), StringComparison.Ordinal);
        var net = T.Kpi(T.Build(deltek: Data with { GlPnlDataLoaded = true, GlPnlFromPeriod = 202512, GlPnlToPeriod = 202611 }), "Net Income (T12mo)").SubText;
        foreach (var claim in new[] { "complete months", "every expense" }) Assert.DoesNotContain(claim, net, StringComparison.Ordinal);
        Assert.DoesNotContain("every overhead line in the chart of accounts", Def("Exec_GlNetIncome"), StringComparison.Ordinal);
        const string noBudget = "Projects with no engineering budget are left out: there is nothing to be over.";
        Assert.All(new[] { "Exec_ProjectsOverBudget", "Alert_ProjectsOverBudget" }, k => Assert.Contains(noBudget, Def(k), StringComparison.Ordinal));
    }

    [Fact]
    public void Contribution_ZeroTotal_IsADash()   // 1-32a
    {
        var snap = SyntheticSnapshot.WithProjects(("P001", "One", 1_000, 100, 10, 100, "CAD"), ("P002", "Two", 1_000, -100, 10, 100, "CAD"));
        var rows = T.Kpi(T.Build(snap: snap), "Billings To Date").BillingsRows!;
        var vm = new MetricDetailVm(MetricKind.Kpi, "Billings To Date", "", "", "", billingsRows: rows);
        Assert.Equal(new[] { "—", "—" }, vm.PagedBillingsRows.Select(r => r.ContributionText));
        Assert.Contains("% of total billed —", vm.ToClipboardText(), StringComparison.Ordinal);
        Assert.True(T.Kpi(T.Build(), "Billings To Date").BillingsRows!.Single().HasContribution);
    }

    [Fact]
    public void HasUnpostedBilling_Credit_IsTrue()   // 1-12b, by the one rule of class K8
    {
        Assert.True(new KpiBacklogRow("1", "", "", 100, 50, -20, 70, 0.5).HasUnpostedBilling);
        Assert.True(new KpiBillingsRow("1", "", "", 50, -20, 100, 0.5, 0.1).HasUnpostedBilling);
        Assert.False(new KpiBillingsRow("1", "", "", 50, 0, 100, 0.5, 0.1).HasUnpostedBilling);
    }

    [Fact]
    public void Ratio_TinyNegative_NoMinusZero()   // 1-32b
    {
        Assert.Equal(PercentText.Of(0.0, "P1"), TrendPayerRowVm.Ratio(-1, 100_000));
        Assert.Equal(PercentText.Of(0.0, "P1"), new UtilizationRowVm("P1", "", "", -0.01, 100, 100, -0.0001).UtilizationPctText);
    }

    // ── What is copied and what Ask AI is given (1-31, D68a) ──

    [Fact]
    public void CopySummary_CarriesGlOnlyAndUnmatched_AndAskAiTheScope()   // 1-31a, 1-31b
    {
        var vm = Vm();
        foreach (var d in new[] { Data with { CashOverlayLoaded = false }, Data with { CashUnmatchedCad = 1_000 } })
            vm.Kpis.Add(new KpiCardVm(T.Kpi(T.Build(deltek: d), "Cash Position")));
        var copied = vm.BuildMarkdownSummary();
        Assert.Contains("GL ONLY", copied, StringComparison.Ordinal);
        Assert.Contains("not matched to a bank account: CAD 1,000", copied, StringComparison.Ordinal);
        Assert.Contains(FinancialCaveats.AssumeCashIncludes1120, copied, StringComparison.Ordinal);

        Assert.DoesNotContain("Scope:", ((IAiContextProvider)vm).BuildContext(), StringComparison.Ordinal);
        vm.SetScope("All Active", 12);
        Assert.Contains("Scope: All Active  12 projects", ((IAiContextProvider)vm).BuildContext(), StringComparison.Ordinal);
    }

    [Fact]
    public void CopySummary_HoldsTheSplitByYear()   // D68a
    {
        var vm = new MetricDetailVm(MetricKind.Kpi, "Billings To Date", "$1", "", "");
        Assert.DoesNotContain("US dollars by year", vm.ToClipboardText(), StringComparison.Ordinal);
        vm.FxSplitText = "US dollars by year: 2026 USD 5";
        Assert.Contains("US dollars by year: 2026 USD 5", vm.ToClipboardText(), StringComparison.Ordinal);
    }
}
