#nullable enable
using System;
using System.IO;
using System.Linq;
using Kor.Operations.App.Options;
using Kor.Operations.Financials;
using Kor.Operations.PMTools;
using Xunit;

namespace Kor.Operations.App.Tests.Financials;

/// <summary>
/// Items 4 and 5 of the leftovers (row 10464, 21 Dec). 4: after a Recalculate the open Analytics window rereads; it was only
/// told to close and reopen. 5: the /ask P&amp;L tools said "Whole months" of a range that reaches the unfinished month, and
/// a copied alert tile named no scope.
/// COMPARES: when rows count as budgeted at other rates; the words for a range of months (finished, in progress, not
/// begun), one wording for the app and the tools; which alerts are scoped; and, as source text, that the window listens
/// and stops listening, that the warning is gone, and that both tools return the note. DOES NOT COMPARE: the window
/// itself rereading (no window is opened here), the tool's JSON as served, the clipboard.
/// A same-class fault it would NOT catch: a new alert built from the scope's jobs and not marked Scoped.
/// </summary>
public sealed class LeftoversRereadAndScopeTests
{
    private static string Source(params string[] path)
        => File.ReadAllText(Path.Combine(path.Prepend(XamlStaticResourceOrderTests.GetRepoRoot()).ToArray()));

    [Fact]
    public void RowsBudgetedAtOtherRates_AreSeenAsChanged_AndNothingIsBeforeTheFirstLoad()
    {
        var o = new DeltekOdbcOptions { EngRate = 150, DraftRate = 100, TargetBillingRate = 180, UseTargetRateBudget = true };
        var rows = HistoricalAnalyticsWindow.RatesOf(o);
        Assert.False(HistoricalAnalyticsWindow.RatesChanged(rows, o));
        Assert.False(HistoricalAnalyticsWindow.RatesChanged(null, o));      // not loaded yet: the first load reads the rates itself
        o.EngRate = 160;
        Assert.True(HistoricalAnalyticsWindow.RatesChanged(rows, o));
        o.EngRate = 150; o.UseTargetRateBudget = false;
        Assert.True(HistoricalAnalyticsWindow.RatesChanged(rows, o));
    }

    [Fact]
    public void TheAnalyticsWindow_ListensForSettledRates_AndTheWarningIsGone()
    {
        var window = Source("Kor.Operations.App", "PMTools", "HistoricalAnalyticsWindow.xaml.cs");
        Assert.Contains("_rateOptions.BudgetRatesSettled += OnBudgetRatesSettled;", window);
        Assert.Contains("_rateOptions.BudgetRatesSettled -= OnBudgetRatesSettled;", window);
        Assert.Contains("await LoadAsync(reread: true)", window);
        Assert.Contains("_rowsRates = rates;", window);
        Assert.DoesNotContain("Close it and open it again", Source("Kor.Operations.App", "Financials", "FinancialsWindow.xaml.cs"));
    }

    [Fact]
    public void WholeMonths_IsSaidOnlyOfFinishedMonths_InOneWordingForTheAppAndTheTools()
    {
        var today = new DateTime(2026, 12, 21);
        Assert.Equal("Whole months Sep 2026 - Nov 2026.", PnlMonths.Label(new[] { 202609, 202610, 202611 }, today));
        Assert.Equal("Months Oct 2026 - Dec 2026. Dec 2026 is not finished: its figures run to 21 Dec 2026 and will change.", PnlMonths.Label(new[] { 202610, 202611, 202612 }, today));
        Assert.Equal("Months Dec 2026 - Jan 2027. Dec 2026 is not finished: its figures run to 21 Dec 2026 and will change. The months after it have not begun.", PnlMonths.Label(new[] { 202612, 202701 }, today));
        Assert.Equal("Months Jan 2027 - Feb 2027. These months have not begun.", PnlMonths.Label(new[] { 202701, 202702 }, today));
        Assert.Equal(PnlMonths.Label(new[] { 202610, 202611, 202612 }, today), PnlPresenterParts.MonthsLabel(new[] { 202610, 202611, 202612 }, today));
        Assert.Equal(PnlMonths.UnfinishedNote(new[] { 202612, 202701 }, today), PnlPresenterParts.UnfinishedMonthNote(new[] { 202612, 202701 }, today));

        var rules = Source("Kor.Operations.Mcp", "Tools", "PnLToolRules.cs");
        Assert.Contains("internal static string PeriodNote(int[] periods, DateTime? today = null) => PnlMonths.Label(periods, today);", rules);
        Assert.DoesNotContain("Whole months are read", rules);
        foreach (var tool in new[] { "BilledPnLTool.cs", "GlPnLTool.cs" })
            Assert.Contains("periodNote = PnLToolRules.PeriodNote(result.Periods),", Source("Kor.Operations.Mcp", "Tools", tool));
    }

    [Fact]
    public void AnAlertBuiltFromTheScopesJobs_IsScoped_AndItsCopiedTextNamesTheScope()
    {
        Assert.False(new ExecutiveAlert("AR Over 60 Days", "x").Scoped);
        var service = Source("Kor.Operations.App", "Financials", "ExecutiveSummaryService.cs");
        foreach (var rows in new[] { "ProjectDrilldownRows: overBudgetProjects", "BacklogRows: backlogRows", "BudgetBurnRows: laggingBurnRows" })
            Assert.Contains(rows + ") { Scoped = true };", service);
        Assert.Equal(3, service.Split("{ Scoped = true }").Length - 1);       // the AR alerts are firm-wide: no scope line, as a firm-wide tile
        Assert.Contains("a.BudgetBurnRows) { Scoped = a.Scoped });", Source("Kor.Operations.App", "Financials", "ExecutiveSummaryViewModel.cs"));
        Assert.Contains("{ ScopeLine = ScopeLineOf(a.Scoped ? \"Scoped\" : \"\") }", Source("Kor.Operations.App", "Financials", "ExecutiveSummaryView.xaml.cs"));
        var vm = new MetricDetailVm(MetricKind.Alert, "Backlog", "", "msg", "", "", null) { ScopeLine = "Scope of this figure: all active jobs (12 projects)." };
        Assert.Contains("Scope of this figure: all active jobs (12 projects).", vm.ToClipboardText());
    }

    /// <summary>Item 7: the rule for a leaver is stated where availability is defined, with what the screen does about it (no dated count: row 10707, item 5).</summary>
    [Fact]
    public void TheAvailabilityDefinition_StatesTheLeavingDateRule_AndThatTheScreenDoesNotReadItYet()
    {
        var d = FinancialMetricDefinitions.Definitions["StaffUtil_UtilizationPct"].Description;
        Assert.Contains("availability ends at the leaving date (EMCompany.TerminationDate)", d);
        Assert.Contains("If one of them has a leaving date in Deltek, the screen does not read it yet", d);
        Assert.DoesNotContain("A leaving date is not read;", d);
    }
}
