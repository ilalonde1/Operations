#nullable enable
using System;
using System.Data;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using Kor.Operations.App.Options;
using Kor.Operations.App.Tests.Financials.ClassChecks;
using Kor.Operations.Services;
using Kor.Operations.Tests.Financials.Executive;
using Kor.Operations.Financials;
using Xunit;
using T = Kor.Operations.Tests.Financials.Executive.ExecutiveSummaryTestSupport;

namespace Kor.Operations.App.Tests.Financials;

/// <summary>
/// Row 10707, step 6: the words a partner reads in Financials and Analytics. One test per item of the look at 2fbbc96a.
/// COMPARES: the text each view model or definition gives its tooltip, note, heading or tile detail.
/// DOES NOT COMPARE: how it is drawn, or any figure. Names of tables, settings and code are walked by
/// ClassChecks/InternalCodesAreNotShownTests, not here.
/// A same-class fault it would NOT catch: a sentence said twice in two different wordings.
/// </summary>
public sealed class PartnerPlainWordsRow10707Tests
{
    private static readonly DateOnly Dec22 = new(2026, 12, 22);
    private static readonly FinancialsOptions Options = new()
    {
        BilledUsdToCadRate = "1.36", CashUsdToCadRate = "1.36", UsdToCadRateByYear = "2024:~1.3698,2025:1.3985,2026:1.378457",
    };

    private static FxRates NoTables => FxRates.NotRead(FxConfiguredRates.From(Options), Dec22, FxRateStore.NotSetUp);
    private static string Src(params string[] parts) => File.ReadAllText(Path.Combine(new[] { XamlStaticResourceOrderTests.GetRepoRoot(), "Kor.Operations.App" }.Concat(parts).ToArray()));
    private static int Count(string text, string words) => text.Split(words).Length - 1;
    private static string Def(string key) => FinancialMetricDefinitions.Definitions[key].Description;

    [Fact]
    public void Item1_TheRateNote_NamesNoTableOrSetting_AndSaysWhyOnce()
    {
        var note = FinancialsViewModel.FxRateNoteFor(NoTables);
        Assert.Contains("1.36 (the configured rate, provisional: the US dollar rate tables are not set up yet)", note, StringComparison.Ordinal);
        Assert.Equal(1, Count(note, "not set up yet"));
        foreach (var name in new[] { "KorTransmittals", "migration", "Financials.", "UsdToCadRate" })
        {
            Assert.DoesNotContain(name, note, StringComparison.Ordinal);
            foreach (var use in Enum.GetValues<FxConfiguredUse>())
                Assert.DoesNotContain(name, NoTables.ForYear(2026, use).Describe(), StringComparison.Ordinal);
            Assert.DoesNotContain(name, FxRateStore.NoConnection, StringComparison.Ordinal);
        }
        // Two years on the configured rates give the reason once, and each year keeps its own rate.
        Assert.Equal("US dollars at each year's rate: 2025 1.3985; 2026 1.378457 (the configured rates, provisional: the US dollar rate tables are not set up yet).",
            NoTables.RatesNote(2025, 2026, FxConfiguredUse.ByYear));
    }

    [Fact]
    public void Item2_NoTooltipEndsWithItsFormula_AndTheTechnicalDetailIsHiddenWhenItOnlyRepeats()
    {
        foreach (var (key, d) in FinancialMetricDefinitions.Definitions)
        {
            Assert.Equal(d.Description.Trim(), FinancialMetricDefinitions.TryGetTooltipText(key));
            Assert.True(d.TechnicalDetail.Length == 0 || !d.Description.Contains(d.TechnicalDetail, StringComparison.Ordinal), key + " repeats its own words as technical detail");
        }
        Assert.Contains("Formula:", FinancialMetricDefinitions.TryGetAiMethodology("ProjectProfit"), StringComparison.Ordinal);   // Ask AI keeps it
        Assert.NotEqual("", FinancialMetricDefinitions.Definitions["ProjectProfit"].TechnicalDetail);
        Assert.Equal("", FinancialMetricDefinitions.Definitions["GlPnL_HideZeros"].TechnicalDetail);   // its Formula was a copy of the paragraph
        foreach (var file in new[] { "FinancialMetricDictionaryWindow.xaml", "MetricDetailWindow.xaml" })
        {
            var xaml = Src("Financials", file);
            Assert.DoesNotContain("Technical Query\"", xaml, StringComparison.Ordinal);
            Assert.Equal(1, Count(xaml, "<Expander Header=\"Technical detail (for the accounting team)\""));
            Assert.DoesNotContain("IsExpanded=\"True\"", xaml, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Item4_TheNetIncomeDetail_GivesEachAssumptionItsOwnParagraph_AndTheBadDebtNoteOnce()
    {
        var paragraphs = Def("Exec_GlNetIncome").Split("\n\n");
        foreach (var a in FinancialCaveats.PostedPnlAssumptions)
            Assert.Single(paragraphs, a);

        var data = SyntheticDeltekData.Default() with { GlPnlDataLoaded = true, GlPnlFromPeriod = 202512, GlPnlToPeriod = 202611 };
        var kpi = T.Kpi(T.Build(deltek: data), "Net Income (T12mo)");
        var drill = new MetricDetailVm(MetricKind.Kpi, kpi.Title, kpi.ValueText, kpi.SubText, kpi.StatusMessage, "").ToClipboardText();
        Assert.Equal(1, Count(drill, FinancialCaveats.BadDebtNote));

        // Ask AI is sent the caption and not the definition, so it is given the note beside the assumptions.
        var vm = new ExecutiveSummaryViewModel((ExecutiveSummaryService)RuntimeHelpers.GetUninitializedObject(typeof(ExecutiveSummaryService)));
        vm.Kpis.Add(new KpiCardVm(kpi));
        Assert.Equal(1, Count(((IAiContextProvider)vm).BuildContext(), FinancialCaveats.BadDebtNote));
    }

    [Fact]
    public void Item6_TheLabourCostingAssumption_IsOnThePostedCards_AndNotOnTheBilledOnes()
    {
        var gl = new GlProfitLossViewModel(Options);
        var billed = new BilledFinancialsViewModel(Options);
        foreach (var (posted, onBilled, key) in new[] { (gl.RevenueTooltip, billed.RevenueTooltip, "GlPnL_RevenuePeriod"), (gl.ExpensesTooltip, billed.ExpensesTooltip, "GlPnL_ExpensesPeriod") })
        {
            Assert.Contains(FinancialCaveats.AssumeLabourCostingUnderRevenue, posted, StringComparison.Ordinal);
            Assert.DoesNotContain(FinancialCaveats.NotConfirmed, onBilled, StringComparison.Ordinal);
            Assert.Equal(posted, onBilled + FinancialMetricDefinitions.LabourCostingOnPostedOnly);   // nothing else differs
            Assert.Equal(Def(key), posted);
        }
        var xaml = Src("Financials", "GlProfitLossView.xaml");
        Assert.Contains("ToolTip=\"{Binding RevenueTooltip}\"", xaml, StringComparison.Ordinal);
        Assert.Contains("ToolTip=\"{Binding ExpensesTooltip}\"", xaml, StringComparison.Ordinal);
    }

    [Fact]
    public void Item7_ThePnlTitles_AndTheBillingTrend_SayInvoicesAndGeneralLedger()
    {
        var view = Src("Financials", "GlProfitLossView.xaml") + Src("Financials", "GlProfitLossView.xaml.cs");
        Assert.DoesNotContain("(LedgerAR)", view, StringComparison.Ordinal);
        Assert.DoesNotContain("(GLSummary)", view, StringComparison.Ordinal);
        Assert.Contains("Header=\"Billed P&amp;L (from invoices)\"", view, StringComparison.Ordinal);
        Assert.Contains("Header=\"Posted GL P&amp;L (from the general ledger)\"", view, StringComparison.Ordinal);
        var reconciliation = new BilledFinancialsViewModel(Options).ReconciliationTooltip;
        Assert.DoesNotContain("LedgerAR", reconciliation, StringComparison.Ordinal);
        Assert.DoesNotContain("GLSummary", reconciliation, StringComparison.Ordinal);
    }

    [Fact]
    public void Item8_TheProvisionalBadge_HasOneTooltip_WithTheRateAndTheMark()
    {
        var xaml = Src("Financials", "PartnerFinancialsView.xaml");
        Assert.DoesNotContain("Key=BM_FxProvisional", xaml, StringComparison.Ordinal);
        Assert.Equal(1, Count(xaml, "ToolTip=\"{Binding FxTooltip}\""));
        var tip = PartnerFinancialsViewModel.FxTooltipFor(NoTables, 2026);
        Assert.Contains("2025 1.3985; 2026 1.378457", tip, StringComparison.Ordinal);
        Assert.Equal(1, Count(tip, "the US dollar rate tables are not set up yet)"));
        Assert.Contains("should not be read as reconciled to the accounting team's final deck", tip, StringComparison.Ordinal);
        Assert.Contains(FinancialCaveats.UsRateAwaitingNote, tip, StringComparison.Ordinal);
    }

    [Fact]
    public void Item5_NoDefinitionQuotesADatedReading_OutsideTheMarkedAssumptions()
    {
        // Kept: the assumption sentences (said "as read on"), the bad debt entry (a posted entry, watched by a live test; it says when it was read since the third review, 1-47), the
        // week the rating rule changed, and the partners' draws of a named finished 12 months.
        var dated = new System.Text.RegularExpressions.Regex(@"\b\d{1,2} (?:Dec|Nov)\w* 2026|\bFeb 2026");
        var found = FinancialMetricDefinitions.Definitions
            .Select(kv => (kv.Key, Text: kv.Value.Description.Replace(PortfolioTrendPoint.RuleChangeNote, "", StringComparison.Ordinal).Replace(FinancialCaveats.BadDebtNote, "", StringComparison.Ordinal)))
            .SelectMany(d => d.Text.Split('\n').Where(p => !p.Contains(FinancialCaveats.NotConfirmed, StringComparison.Ordinal)).SelectMany(p => dated.Matches(p).Select(m => $"{d.Key}: {m.Value}"))).ToList();
        Assert.True(found.Count == 0, $"{found.Count} dated readings in definitions: " + string.Join("; ", found));
    }

    [Theory]
    [InlineData("Billed", false)]
    [InlineData("GL", true)]
    public void Item4_ThePnlWorkbook_GivesEachAssumptionItsOwnLine_InOneCellHighEnough(string basis, bool posted)
    {
        var want = posted ? FinancialCaveats.PostedPnlAssumptions : FinancialCaveats.BilledPnlAssumptions;
        var dir = Directory.CreateTempSubdirectory("fin-plain-").FullName;
        try
        {
            var path = Path.Combine(dir, "b.xlsx");
            PnlPresenterParts.ExportToExcel(path, PnlPresenterParts.BuildExportSnapshot(OneMonth(), new[] { "Jan-26 (202601)" }, false), basis, new[] { ("From", "2026-01-01"), ("To", "2026-01-31") });
            using var wb = new ClosedXML.Excel.XLWorkbook(path);
            var ws = wb.Worksheet(1);
            var cell = Assert.Single(ws.CellsUsed(), c => c.GetString().StartsWith("Assumption, ", StringComparison.Ordinal));
            Assert.Equal(want, cell.GetString().ReplaceLineEndings("\n").Split('\n'));
            var width = cell.MergedRange().Columns().Sum(c => c.WorksheetColumn().Width);
            Assert.True(ws.Row(cell.Address.RowNumber).Height >= 15 * want.Sum(a => Math.Ceiling(a.Length / width)), $"the note's row is {ws.Row(cell.Address.RowNumber).Height} high");
            // Item 7: the month heading is the month, without Deltek's period number.
            Assert.Contains("Jan-26", Assert.Single(ws.Tables).HeadersRow().Cells().Select(c => c.GetString()));
        }
        finally { Directory.Delete(dir, true); }
    }

    private static DataTable OneMonth()
    {
        var table = new DataTable();
        foreach (var c in new[] { "Section", "LineItem", "RowKind" }) table.Columns.Add(c, typeof(string));
        foreach (var c in new[] { "Jan-26 (202601)", "Current", "Prior", "MoM", "MoMPct", "YTD", "TTM", "PctOfRevenue" }) table.Columns.Add(c, typeof(decimal));
        table.Rows.Add("Revenue", "Fees", "Detail", 100m);
        return table;
    }

    [Fact]
    public void Item7_AMonthsBreakdown_NamesTheMonth_AndStillReadsItsFigureAndPeriod()
    {
        var row = OneMonth().Rows[0];
        var billed = Assert.Single(GlProfitLossView.BilledPeriodRows(row, "4001", new[] { "Jan-26 (202601)" }, new[] { 202601 }));
        Assert.Equal(("Jan-26", "Jan-26", 202601, 100m), (billed.Period, billed.PeriodLabel, billed.PeriodInt, billed.AmountRaw));
        var posted = Assert.Single(GlProfitLossView.PostedPeriodRows(row, new[] { "Jan-26 (202601)" }, new[] { 202601 }));
        Assert.Equal(("Jan-26", 202601, 100m), (posted.PeriodLabel, posted.Period, posted.AmountRaw));
        Assert.Contains("\" | Invoices since {0}: {1:C0}\"", Src("Financials", "ExecutiveSummaryService.cs"), StringComparison.Ordinal);
    }
}
