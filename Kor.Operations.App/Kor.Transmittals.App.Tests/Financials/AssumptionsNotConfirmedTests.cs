#nullable enable
using System;
using System.IO;
using System.Linq;
using ClosedXML.Excel;
using Kor.Operations.App.Options;
using Kor.Operations.Financials;
using Xunit;

namespace Kor.Operations.App.Tests.Financials;

/// <summary>
/// Row 10652 (22 Dec 2026). Ian: "make the educated assumption and build the app. Mark the assumptions as such and provide
/// the questions." Eight of the nine open questions for Daler touch a figure on a screen; each is one sentence in
/// FinancialCaveats, and this file holds it where that figure is explained.
/// COMPARES: that each sentence says it is an assumption not yet confirmed by accounting and carries the amount of
/// 21 December as of that date; that the sentence is in the figure's definition (the real dictionary text), in the tile
/// caption or tooltip (the tooltip's real text, or the caption's source line), in the P&amp;L workbook (a real workbook, read
/// back, with the row high enough for the note), and in the MCP tool's answer (source text); that the 2025 US dollar rate
/// carries its mark wherever FxRates names it, only while 1.3985 is the rate entered as final, and that the rate and
/// whether it is provisional are what they were.
/// DOES NOT COMPARE: any figure (none is read from Deltek and none may change: the sentences are constants no
/// calculation reads); what the XAML draws from the dictionary; the MCP tools' serialised answers (Mcp.Tests hold those);
/// the question sheet for Daler, which is not in the repository.
/// A same-class fault it would NOT catch: a figure that rests on one of these assumptions and is shown on a screen
/// this file does not name (for example a client's profit in a list with no info icon) carries no mark and passes.
/// </summary>
public sealed class AssumptionsNotConfirmedTests
{
    private static readonly string Root = FindRoot();

    private static string FindRoot()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !Directory.Exists(Path.Combine(d.FullName, "Kor.Operations.Business"))) d = d.Parent;
        return d?.FullName ?? throw new InvalidOperationException("repo root not found");
    }

    private static string Src(params string[] parts) => File.ReadAllText(Path.Combine(new[] { Root }.Concat(parts).ToArray()));
    private static string Def(string key) => FinancialMetricDefinitions.Definitions[key].Description;
    private static string Exec => Src("Kor.Operations.App", "Financials", "ExecutiveSummaryService.cs");
    private static string Tool(string name) => Src("Kor.Operations.Mcp", "Tools", name);

    private static readonly string[] Eight =
    {
        FinancialCaveats.AssumeLabourCostingUnderRevenue, FinancialCaveats.AssumeSupplierCostOnJobs, FinancialCaveats.AssumeOtherIncomeCreditIsIncome,
        FinancialCaveats.UsRateAwaitingNote, FinancialCaveats.AssumeDividendAccountWhollyLeftOut, FinancialCaveats.AssumeLedgerOnlyInvoicesNotOwed,
        FinancialCaveats.AssumeCashIncludes1120, FinancialCaveats.AssumeBeforeAccountantsAdjustments,
    };

    [Fact]
    public void EachOfTheEight_SaysItIsAnAssumption_NotYetConfirmedByAccounting()
    {
        Assert.Equal(8, Eight.Distinct().Count());
        foreach (var s in Eight)
        {
            Assert.StartsWith("Assumption, ", s);
            Assert.Contains("not yet confirmed by accounting", s);
            Assert.DoesNotContain("today", s);   // the amounts are of 21 December, never said as today's
        }
        // The amounts of 21 December, each said as of that date (question 4's is arithmetic on a rate, question 8's is a balance not read).
        foreach (var (s, amount) in new[]
                 {
                     (FinancialCaveats.AssumeLabourCostingUnderRevenue, "158,593"), (FinancialCaveats.AssumeSupplierCostOnJobs, "76,625"),
                     (FinancialCaveats.AssumeOtherIncomeCreditIsIncome, "4,203.25"), (FinancialCaveats.AssumeDividendAccountWhollyLeftOut, "22,952"),
                     (FinancialCaveats.AssumeLedgerOnlyInvoicesNotOwed, "86,499"),
                 })
        {
            Assert.Contains(amount, s);
            Assert.Contains("as read on 21 December 2026", s, StringComparison.OrdinalIgnoreCase);
        }
        Assert.Contains("by the balance of account 1120", FinancialCaveats.AssumeCashIncludes1120);
        Assert.Contains("on a note of 14 May 2026", FinancialCaveats.AssumeCashIncludes1120);
        Assert.Contains("KOR's treatment", FinancialCaveats.AssumeOtherIncomeCreditIsIncome);
        Assert.Contains("about 550", FinancialCaveats.UsRateAwaitingNote);
    }

    [Fact]
    public void Q1_LabourCostingUnderRevenue_IsOnTheGlTotals_TheBannerTooltip_AndTheGlTool()
    {
        var a = FinancialCaveats.AssumeLabourCostingUnderRevenue;
        Assert.Contains(a, Def("GlPnL_RevenuePeriod"));
        Assert.Contains(a, Def("GlPnL_ExpensesPeriod"));
        Assert.Contains(a, new BilledFinancialsViewModel(new FinancialsOptions()).ReconciliationTooltip);
        Assert.Contains(a, FinancialCaveats.PostedPnlAssumptions);
        Assert.DoesNotContain(a, FinancialCaveats.BilledPnlAssumptions);   // the Billed P&L holds none of those accounts
        Assert.Contains("assumptionsNotConfirmed = FinancialCaveats.PostedPnlAssumptions", Tool("GlPnLTool.cs"));
    }

    [Fact]
    public void Q2_SupplierCostOnOverheadAccounts_IsOnProfitMarginAndSupplierCost_AndTheProjectTool()
    {
        var a = FinancialCaveats.AssumeSupplierCostOnJobs;
        foreach (var key in new[] { "ProjectProfit", "ProjectMargin", "Hist_SubCost", "Client_Profit" })
            Assert.Contains(a, Def(key));
        foreach (var tool in new[] { "ProjectDetailTool.cs", "AtRiskProjectsTool.cs" })   // the second returns marginPct (review 6644)
            Assert.Contains("assumptionsNotConfirmed = new[] { FinancialCaveats.AssumeSupplierCostOnJobs, FinancialCaveats.AssumeOverheadRate }", Tool(tool));   // row 10572 added the overhead rate
    }

    /// <summary>Review 6644 found two tools that return a marked figure with no mark. The class, checked whole: a tool whose
    /// answer names supplier cost, a job's margin, receivables outstanding, cash or a P&amp;L net carries the field.
    /// DOES NOT COVER: a tool that returns such a figure under a field name not listed here; FirmHealthTool's labour margin
    /// (revenue less labour, which none of the eight touches) is left out on purpose.</summary>
    [Fact]
    public void EveryMcpTool_ThatReturnsAMarkedFigure_CarriesTheAssumptions()
    {
        var fields = new[] { "subCost =", "totalSubCost =", "marginPct =", "arOutstandingCadEquiv =", "totalArOutstanding =", "firmwideOutstandingCadEquiv =", "totals = new { revenue", "combinedCadEquivalent" };
        var dir = Path.Combine(Root, "Kor.Operations.Mcp", "Tools");
        var returning = Directory.EnumerateFiles(dir, "*.cs").Where(f => fields.Any(x => File.ReadAllText(f).Contains(x, StringComparison.Ordinal))).Select(f => Path.GetFileName(f)!).OrderBy(f => f, StringComparer.Ordinal).ToList();
        Assert.Equal(new[] { "ArTool.cs", "AtRiskProjectsTool.cs", "BilledPnLTool.cs", "CashTool.cs", "CollectionExposureTool.cs", "DmPerformanceTool.cs", "GlPnLTool.cs", "PmPerformanceTool.cs", "ProjectDetailTool.cs", "ProjectYoYTrendTool.cs" }, returning);
        foreach (var f in returning)
            Assert.Contains("assumptionsNotConfirmed = ", Tool(f));
    }

    [Fact]
    public void Q3_Q5_Q9_AreOnNetIncome_TheDictionary_TheTile_AndTheTools()
    {
        var other = FinancialCaveats.AssumeOtherIncomeCreditIsIncome;
        var dividend = FinancialCaveats.AssumeDividendAccountWhollyLeftOut;
        var before = FinancialCaveats.AssumeBeforeAccountantsAdjustments;
        foreach (var key in new[] { "GlPnL_NetIncomePeriod", "Exec_GlNetIncome" })
            foreach (var a in new[] { other, dividend, before })
                Assert.Contains(a, Def(key));
        Assert.Contains(other, Def("Billed_Net"));
        Assert.Contains(before, Def("Billed_Net"));
        Assert.DoesNotContain(dividend, Def("Billed_Net"));   // Billed never holds account 4500
        // The Net Income card's definition serves both bases, so it says which one the account 4500 sentence is about (review 6644).
        Assert.Contains("On Posted GL only (Billed never holds account 4500): " + dividend, Def("GlPnL_NetIncomePeriod"));
        Assert.Equal(new[] { FinancialCaveats.AssumeLabourCostingUnderRevenue, other, dividend, before }, FinancialCaveats.PostedPnlAssumptions);
        Assert.Equal(new[] { other, before }, FinancialCaveats.BilledPnlAssumptions);
        // The Net Income tile's drill-in says them in its definition (above) and not again in its caption (row 10707, item 7;
        // MarksBeforePartnersTests counts them there and in the Ask AI text).
        Assert.DoesNotContain("PnlAssumptionsNote", Exec);
        Assert.Contains("assumptionsNotConfirmed = FinancialCaveats.BilledPnlAssumptions", Tool("BilledPnLTool.cs"));
    }

    [Theory]
    [InlineData("Billed", false)]
    [InlineData("GL", true)]
    public void ThePnlWorkbook_CarriesItsAssumptions_UnderTheBadDebtNote_OnARowHighEnough(string basis, bool posted)
    {
        var snap = new PnlPresenterParts.ExportSnapshot
        {
            PeriodHeaders = new[] { "Oct 2026", "Nov 2026" },
            Rows = new[] { new PnlPresenterParts.ExportRow { Section = "Indirect Expenses", LineItem = "Rent", RowKind = "Detail", PeriodValues = new[] { 1m, 2m }, PeriodBlank = new[] { false, false } } },
        };
        var dir = Directory.CreateTempSubdirectory("fin-assume-").FullName;
        try
        {
            var path = Path.Combine(dir, "b.xlsx");
            PnlPresenterParts.ExportToExcel(path, snap, basis, new[] { ("From", "2026-10-01"), ("To", "2026-11-30") });
            using var wb = new XLWorkbook(path);
            var ws = wb.Worksheet(1);
            var note = ws.CellsUsed().Single(c => c.GetString() == FinancialCaveats.PnlAssumptionsNote(posted));
            var badDebt = ws.CellsUsed().Single(c => c.GetString() == FinancialCaveats.BadDebtNote);
            Assert.Equal(badDebt.Address.RowNumber + 1, note.Address.RowNumber);
            Assert.True(note.IsMerged() && note.Style.Alignment.WrapText, "the note is not wrapped over the table's columns");
            var width = note.MergedRange().Columns().Sum(c => c.WorksheetColumn().Width);
            Assert.True(ws.Row(note.Address.RowNumber).Height >= 15 * Math.Ceiling(note.GetString().Length / width), $"the note's row is {ws.Row(note.Address.RowNumber).Height} high");
            Assert.Equal("Section", Assert.Single(ws.Tables).HeadersRow().Cell(1).GetString());
            // The other basis's note is not on this workbook.
            Assert.DoesNotContain(ws.CellsUsed(), c => c.GetString() == FinancialCaveats.PnlAssumptionsNote(!posted));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Q7_LedgerOnlyInvoices_IsOnArOutstanding_TheTile_TheClientsHeadline_AndTheArTool()
    {
        var a = FinancialCaveats.AssumeLedgerOnlyInvoicesNotOwed;
        Assert.Contains(a, Def("Exec_ArOutstanding"));
        Assert.Contains(a, ArWording.HeadlineTip);
        Assert.Contains("collectionsDetail + \" \" + FinancialCaveats.AssumeLedgerOnlyInvoicesNotOwed,", Exec);
        foreach (var tool in new[] { "ArTool.cs", "CollectionExposureTool.cs" })   // the second returns AR outstanding (review 6644)
            Assert.Contains("assumptionsNotConfirmed = new[] { FinancialCaveats.AssumeLedgerOnlyInvoicesNotOwed }", Tool(tool));
    }

    [Fact]
    public void Q8_CashIncludes1120_IsOnCashPosition_TheTile_AndTheCashTool()
    {
        var a = FinancialCaveats.AssumeCashIncludes1120;
        Assert.Contains(a, Def("Exec_CashPosition"));
        Assert.Contains("the newest month may be unfinished. \" + CashCaveats(deltek),", Exec);   // third review 1-21b: Liquidity says it too (ThirdReviewPackage1Tests)
        Assert.Contains("assumptionsNotConfirmed = new[] { FinancialCaveats.AssumeCashIncludes1120 }", Tool("CashTool.cs"));
        // The sentence names the accounts the app is set to count: if the setting changes, the sentence must.
        Assert.Contains("<add key=\"Financials.Cash.AccountWhitelist\" value=\"1110.00,1120.00,1170.00\"/>", Src("Kor.Operations.App", "App.config"));
        Assert.Contains("\"CashAccountWhitelist\": \"1110.00,1120.00,1170.00\"", Src("Kor.Operations.Mcp", "appsettings.json"));
    }

    // ── Question 4: the 2025 US dollar rate ──────────────────────────────────────────────────────────────────────
    private static readonly FxConfiguredRates Configured = FxConfiguredRates.From(new FinancialsOptions
    {
        BilledUsdToCadRate = "1.36", CashUsdToCadRate = "1.36", UsdToCadRateByYear = "2024:~1.3698,2025:1.3985,2026:1.378457",
    });

    private static FxRates Rates(params FxYearFinalRate[] finals)
        => FxRates.Build(new[] { new FxDailyRate(new DateOnly(2026, 12, 21), 1.39m) }, finals, Configured, new DateOnly(2026, 12, 22));

    [Fact]
    public void Q4_The2025Rate_CarriesItsMark_WhereverTheRateIsNamed_AndIsStillFinalAt13985()
    {
        var r = Rates(new FxYearFinalRate(2025, 1.3985m, "migration 017")).ForYear(2025);
        // The rate and the rule are what they were: 1.3985, final, the entered rate.
        Assert.Equal(1.3985m, r.Rate);
        Assert.False(r.IsProvisional);
        Assert.Equal(FxRateBasis.FinalEntered, r.Basis);
        // The words say where it came from and that it is not confirmed.
        Assert.Equal("2025 1.3985 (worked out from the accounting team's 2025 figures, not yet confirmed by accounting)", FxRates.YearNote(r));
        Assert.Equal("Entered as the final rate for 2025. " + FinancialCaveats.UsRateAwaitingNote, r.Reason);
        Assert.DoesNotContain("The accountants' final rate", r.Describe());
        // The definitions that call a closed year's rate final say the same of 2025.
        foreach (var key in new[] { "Billed_Revenue", "Billed_Expenses", "BM_CombinedGrid", "BM_FxProvisional" })
            Assert.Contains(FinancialCaveats.UsRateAwaitingNote, Def(key));
    }

    [Fact]
    public void Q4_TheMarkIsTiedToTheRateInUse_AnotherYearARateTheAccountantsGive_OrTheConfiguredRate_CarryNone()
    {
        // Another year's final rate, and a 2025 rate other than 1.3985 (the accountants' own, once given): no mark.
        var y2024 = Rates(new FxYearFinalRate(2024, 1.3698m, "ilalonde")).ForYear(2024);
        Assert.Equal("2024 1.3698", FxRates.YearNote(y2024));
        Assert.Equal("The accountants' final rate for 2024.", y2024.Reason);
        var given = Rates(new FxYearFinalRate(2025, 1.397762m, "ilalonde")).ForYear(2025);
        Assert.Equal("2025 1.397762", FxRates.YearNote(given));
        Assert.Equal("The accountants' final rate for 2025.", given.Reason);
        // Before the rate tables are set up the configured rate is in use and is marked provisional, not with this mark.
        var configured = FxRates.NotRead(Configured, new DateOnly(2026, 12, 22), "The US dollar rate tables are not set up yet.").ForYear(2025, FxConfiguredUse.ByYear);
        Assert.True(configured.IsProvisional);
        Assert.DoesNotContain("not yet confirmed by accounting", FxRates.YearNote(configured));
        Assert.Contains("the configured rate, provisional", FxRates.YearNote(configured));
    }

    // ── The third review's rule questions that the code answers with an assumption (23 Dec 2026) ──
    // COVERS the words of each. DOES NOT COVER where they are shown: YearNote and the split lines (FxRatesTests, ThirdReviewPackage5Tests),
    // the invoices of no year (SixOnScreenTests), the Billed page's notes (KeptRowsOf23DecTests).
    [Fact]
    public void TheThirdReviewsAssumptions_SayTheyAreNotYetConfirmedByThePartners()
    {
        foreach (var s in new[] { FinancialCaveats.NoYearAtThisYearsRate, FinancialCaveats.FinalRateOfARunningYearIgnored, FinancialCaveats.UnfinishedMonthsCharted })
        {
            Assert.StartsWith("Assumption, not yet confirmed by the partners: ", s);
            Assert.EndsWith(".", s);
            Assert.DoesNotContain("today", s);
            Assert.DoesNotContain(FinancialCaveats.NotConfirmed, s);   // these are the partners' questions, not accounting's
        }
        foreach (var s in new[] { FinancialCaveats.NoYearAtThisYearsRateShort, FinancialCaveats.FinalRateOfARunningYearIgnoredShort, FinancialCaveats.NoYearInvoicesNote.TrimEnd('.') })
            Assert.EndsWith(": an assumption, not yet confirmed by the partners", s);
    }
}
