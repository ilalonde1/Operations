#nullable enable
using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using System.Xml.Linq;
using ClosedXML.Excel;
using Kor.Operations.App.Options;
using Kor.Operations.App.Tests.PMTools;
using Kor.Operations.Financials;
using Kor.Operations.PMTools;
using Kor.Operations.Services;
using Xunit;

namespace Kor.Operations.App.Tests.Financials;

/// <summary>
/// The second code review's findings a user can see, V1 to V8 and V10 (row 10464, 22 Dec 2026).
/// COMPARES: the Analytics window's rows after a Recalculate that settles while it loads (the real window, a held read); the two
/// workbooks as read back; a month's breakdown against its grid cell; the dividend sentence at each side of the rounding; the
/// columns the YoY "No rate" tooltip names against the table's; the /ask pointer against DeliveryGapRule's levels; the Total Value
/// tooltip against JobFee; and what each undated-job count says it covers.
/// DOES NOT COMPARE: how any of it looks on screen, Excel's own opening of the workbooks, or a live Deltek read.
/// A same-class fault it would NOT catch: a wrong tooltip on a column other than the ones named here.
/// </summary>
public sealed class SecondReviewFixesTests
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    private static string AppFile(params string[] parts)
        => Path.Combine(new[] { XamlStaticResourceOrderTests.GetRepoRoot(), "Kor.Operations.App" }.Concat(parts).ToArray());

    // ── V1: a Recalculate that settles while a load is in flight ─────────────────────────────────────────────────────
    private sealed class AnalyticsServices : IServiceProvider
    {
        private readonly AppAiContextBuilder _builder = new();
        public object? GetService(Type t) => t == typeof(AppAiContextBuilder) ? _builder : t == typeof(DatabaseOptions) ? new DatabaseOptions() : null;
    }

    private static void PumpUntil(Func<bool> done)
    {
        var until = DateTime.UtcNow.AddSeconds(60);
        while (!done() && DateTime.UtcNow < until)
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame);
            Thread.Sleep(5);
        }
        Assert.True(done(), "the window did not get there in 60 seconds");
    }

    /// <summary>The Analytics window on a held Deltek read whose budget is 1000 / the target rate as it is when the read is asked for.</summary>
    private static void WithAnalytics(Action<HistoricalAnalyticsWindow, DeltekOdbcOptions, List<TaskCompletionSource>, Func<double>> body) => FinancialsWindowRenderTests.WithTheApp(() =>
    {
        AppServices.Initialize(new AnalyticsServices());
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        var odbc = new DeltekOdbcOptions { Dsn = "kor-test-no-such-dsn", Catalog = "NoSuchCatalog" };
        var window = new HistoricalAnalyticsWindow(odbc);
        var reads = new List<TaskCompletionSource>();
        window.ReadDeltek = async _ =>
        {
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            reads.Add(gate);
            var budget = 1000 / odbc.TargetBillingRate;
            await gate.Task;
            return (new List<HistoricalProjectRow> { new() { Wbs1 = "1", Name = "Job 1", Status = "A", Fee = 1000, EngHrs = 1, EstEngBudget = budget } },
                new FirmUtilizationStats(), new List<EmployeeProjectHours>(), new List<EmployeeWeeklyHours>(), new List<EmployeeRate>());
        };
        body(window, odbc, reads, () => ((HistoricalAnalyticsViewModel)window.DataContext).Rows.Single().EstEngBudget);
    });

    [Fact]
    public void V1_ARecalculateThatSettlesWhileAnalyticsLoads_IsReadAgainWhenTheLoadEnds() => WithAnalytics((window, odbc, reads, budget) =>
    {
        var load = window.LoadAsync(reread: false);
        PumpUntil(() => reads.Count == 1);
        odbc.TargetBillingRate = 250;            // Recalculate is pressed, and settles, while Deltek is still answering
        odbc.RaiseBudgetRatesSettled();
        reads[0].SetResult();
        PumpUntil(() => reads.Count == 2 || load.IsCompleted);
        Assert.Equal(2, reads.Count);
        reads[1].SetResult();
        PumpUntil(() => load.IsCompleted);
        Assert.Equal(1000 / 250.0, budget(), 6);
        Assert.Equal(2, reads.Count);            // once more, not for ever
    });

    [Fact]
    public void V1_RatesPressedAndPutBackDuringTheRead_AreReadAgain_AndSoIsAFailedLoadOnlyWhenTheRatesMoved() => WithAnalytics((window, odbc, reads, budget) =>
    {
        // The rates move to 250 as the read begins and are put back (the recalculation failed) before it ends: its budgets are at 250.
        var start = odbc.TargetBillingRate;
        var read = window.ReadDeltek;
        window.ReadDeltek = links => { if (reads.Count == 0) odbc.TargetBillingRate = 250; return read(links); };
        var load = window.LoadAsync(reread: false);
        PumpUntil(() => reads.Count == 1);
        odbc.TargetBillingRate = start;
        odbc.RaiseBudgetRatesSettled();
        reads[0].SetResult();
        PumpUntil(() => reads.Count == 2 || load.IsCompleted);
        Assert.Equal(2, reads.Count);
        reads[1].SetException(new InvalidOperationException("ODBC connection failed."));   // and a failed read is not tried for ever
        PumpUntil(() => load.IsCompleted);
        Assert.Equal(2, reads.Count);
        // A Financials refresh that changes no rate says "settled" too: nothing is read again for it.
        var again = window.LoadAsync(reread: false);
        PumpUntil(() => reads.Count == 3);
        odbc.TargetBillingRate = start;
        odbc.RaiseBudgetRatesSettled();
        reads[2].SetResult();
        PumpUntil(() => again.IsCompleted);
        Assert.Equal(3, reads.Count);
        Assert.Equal(1000 / start, budget(), 6);
    });

    /// <summary>The same shape in PM Tools: a rate pressed and put back within one read left the rows at the rate in between.</summary>
    [Fact]
    public void V1_PmTools_RatesPressedAndPutBackWithinOneRead_AreReadAgain() => UiThread.Run(async _ =>
    {
        var odbc = new DeltekOdbcOptions { Dsn = "kor-test-no-such-dsn", Catalog = "NoSuchCatalog" };
        var start = odbc.TargetBillingRate;
        var reads = 0;
        var pm = new PmToolsViewModel(new FinancialsService(odbc, new FinancialsOptions()), (_, _, _) =>
        {
            if (++reads == 1) odbc.TargetBillingRate = 250;
            var snap = new FinancialsSnapshot
            {
                RefreshedAt = DateTimeOffset.Now, UsdToCadRate = 1.36, Headline = new() { Projects = 1 },
                Rows = new List<FinancialsProjectRow> { new() { Wbs1 = "1", Name = "Job 1", Pm = "Pat", Org = "CAD", Fee = 1000, EngHrs = 1, EngBudget = 1000 / odbc.TargetBillingRate, DraftBudget = 50 } },
            };
            odbc.TargetBillingRate = start;
            return Task.FromResult(snap);
        });
        await pm.ReloadAsync(false);
        Assert.Equal(start, pm.TargetBilling);
        Assert.Equal(1000 / start, pm.ProjectRows[0].EngBudget, 6);
        Assert.Equal(2, reads);
    });

    // ── V2, V3: the workbooks as built ────────────────────────────────────────────────────────────────────────────────
    private static T ReadBack<T>(Action<string> write, Func<IXLWorksheet, T> read)
    {
        var dir = Directory.CreateTempSubdirectory("fin-review2-").FullName;
        try
        {
            var path = Path.Combine(dir, "b.xlsx");
            write(path);
            using var wb = new XLWorkbook(path);
            return read(wb.Worksheet(1));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Theory]
    [InlineData(true, 2)]
    [InlineData(false, 2)]
    [InlineData(true, 0)]
    public void V2_TheUtilizationWorkbooksTable_HasTheHeadingsAsItsHeaderRow(bool engineering, int count)
    {
        var jobs = Enumerable.Range(1, count).Select(i => new FinancialsProjectRow { Wbs1 = $"3100{i}-01", Name = $"Job {i}", Org = "CAD", Fee = 1000, EngBudget = 10, DraftBudget = 10 }).ToList();
        ReadBack(p => FinancialsWindow.WriteUtilizationWorkbook(p, engineering ? jobs.Select(UtilizationRow.FromProject).ToList() : null,
            engineering ? null : jobs.Select(DraftUtilizationRow.FromProject).ToList(), 1.36, "Basis."), ws =>
        {
            var headings = ws.Row(3).CellsUsed().Select(c => c.GetString()).ToArray();
            Assert.Equal(12, headings.Length);
            Assert.Equal("Project", headings[0]);
            Assert.Contains("Utilization", ws.Cell(1, 1).GetString());
            if (count == 0) { Assert.Empty(ws.Tables); return 0; }   // headings and nothing under them: no table
            var table = Assert.Single(ws.Tables);
            Assert.Equal(headings, table.HeadersRow().Cells().Select(c => c.GetString()).ToArray());
            Assert.Equal(headings, table.Fields.Select(f => f.Name).ToArray());
            Assert.Equal(jobs.Select(j => j.Name), table.DataRange.Rows().Select(r => r.Cell(1).GetString()));
            return 0;
        });
    }

    [Theory]
    [InlineData("Billed")]
    [InlineData("GL")]
    public void V3_ThePnlWorkbooksFirstColumn_IsAsWideAsItsSections_AndTheNoteIsWhole(string basis)
    {
        var snap = new PnlPresenterParts.ExportSnapshot
        {
            PeriodHeaders = new[] { "Oct 2026", "Nov 2026" },
            Rows = new[] { new PnlPresenterParts.ExportRow { Section = "Indirect Expenses", LineItem = "Rent", RowKind = "Detail", PeriodValues = new[] { 1m, 2m }, PeriodBlank = new[] { false, false } } },
        };
        ReadBack(p => PnlPresenterParts.ExportToExcel(p, snap, basis, new[] { ("From", "2026-10-01"), ("To", "2026-11-30") }), ws =>
        {
            var note = ws.CellsUsed().Single(c => c.GetString() == FinancialCaveats.BadDebtNote);
            Assert.True(ws.Column(1).Width is > 10 and < 40, $"column A is {ws.Column(1).Width:0.0} wide");
            Assert.True(ws.Column(2).Width < 40, $"column B is {ws.Column(2).Width:0.0} wide");
            // The note is over the table's width, on as many lines as it needs.
            Assert.True(note.IsMerged() && note.Style.Alignment.WrapText, "the note is not wrapped over the table's columns");
            var over = note.MergedRange();
            Assert.Equal(1, over.RowCount());
            Assert.Equal(11, over.ColumnCount());
            var width = over.Columns().Sum(c => c.WorksheetColumn().Width);
            Assert.True(ws.Row(note.Address.RowNumber).Height >= 15 * Math.Ceiling(note.GetString().Length / width), $"the note's row is {ws.Row(note.Address.RowNumber).Height} high");
            Assert.Equal("Section", Assert.Single(ws.Tables).HeadersRow().Cell(1).GetString());
            return 0;
        });
    }

    // ── V4: the period breakdown against the grid ─────────────────────────────────────────────────────────────────────
    [Fact]
    public void V4_TheBreakdownOfAMonthNotBegun_IsTheGridsDash_AndARealZeroIsZero()
    {
        var dt = new DataTable();
        foreach (var (name, type) in new[] { ("LineItem", typeof(string)), ("RowKind", typeof(string)), ("LineGroupCode", typeof(short)), ("Nov", typeof(decimal)), ("Dec", typeof(decimal)), ("Jan", typeof(decimal)) })
            dt.Columns.Add(name, type);
        var row = dt.Rows.Add("Rent", "Detail", (short)2, 1234m, 0m, 0m);
        var (names, periods) = (new[] { "Nov", "Dec", "Jan" }, new[] { 202611, 202612, 202701 });
        Assert.Equal(new[] { 202701 }, GlProfitLossService.BlankMonthsNotBegun(dt, periods, names, new DateTime(2026, 12, 22)));   // the rule the grid's cells go through
        var expected = new[] { 1234m.ToString("C0"), 0m.ToString("C0"), PnlPresenterParts.NoFigure };

        var billed = GlProfitLossView.BilledPeriodRows(row, "7010", names, periods);
        Assert.Equal(expected, billed.Select(r => r.Amount));
        Assert.Equal(1234m, billed.Sum(r => r.AmountRaw));
        var posted = GlProfitLossView.PostedPeriodRows(row, names, periods);
        Assert.Equal(expected, posted.Select(r => r.Amount));
        Assert.Equal(new[] { 1234m, 0m, 0m }, posted.Select(r => r.AmountRaw));
    }

    // ── V5: the dividend sentence under Net Income ────────────────────────────────────────────────────────────────────
    [Theory]
    [InlineData(0.49, true)]
    [InlineData(-0.49, true)]
    [InlineData(0.50, false)]
    [InlineData(-300, false)]
    [InlineData(0.49, true, false)]
    [InlineData(300, false, false)]
    public void V5_TheDividendSentence_IsWhole_OrNotThere(double dividend, bool none, bool allOrgs = true)
    {
        var dt = new DataTable();
        foreach (var (name, type) in new[] { ("Section", typeof(string)), ("LineItem", typeof(string)), ("RowKind", typeof(string)), ("Nov", typeof(decimal)) }) dt.Columns.Add(name, type);
        dt.Rows.Add("Summary", "Net Income", "GrandTotal", 1000m);
        dt.Rows.Add("Summary", allOrgs ? GlProfitLossService.NetWithOwnDividend : GlProfitLossService.NetWithoutOwnDividend, "GrandTotal", 1000m + (allOrgs ? 1 : -1) * (decimal)dividend);
        var vm = new GlProfitLossViewModel(new FinancialsOptions());
        vm.ApplySummary(new GlProfitLossService.BuildResult(dt, new[] { 202611 }, new[] { "Nov" }, Array.Empty<decimal>(), Array.Empty<decimal>(), Array.Empty<decimal>(), Array.Empty<string>(), 202611), allOrgs ? null : "CAD");
        if (none) { Assert.Equal("", vm.SummaryNetNote); return; }
        Assert.StartsWith(allOrgs ? "Left out: the dividend of " : "Includes the dividend of ", vm.SummaryNetNote);
        Assert.Contains(allOrgs ? " With it: " : " Without it: ", vm.SummaryNetNote);
    }

    // ── V6: the "No rate" tooltips name their own table's rate columns ────────────────────────────────────────────────
    [Fact]
    public void V6_EachNoRateTooltip_NamesTheRateColumnsOfItsOwnTable()
    {
        var doc = XDocument.Load(AppFile("PMTools", "HistoricalAnalyticsWindow.xaml"));
        var seen = 0;
        foreach (var columns in doc.Descendants().Where(e => e.Name.LocalName == "DataGrid.Columns"))
        {
            var noRate = columns.Elements().SingleOrDefault(c => (string?)c.Attribute("Header") == "No rate" && ((string?)c.Attribute("Binding"))?.Contains("UnratedJobs") == true);
            if (noRate is null) continue;
            seen++;
            var tip = (string)noRate.Attribute("ToolTipService.ToolTip")!;
            var named = Regex.Matches(Regex.Match(tip, "its (.*?) leave out").Groups[1].Value, @"[\w ]*\$/Hr").Select(m => Regex.Replace(m.Value.Trim(), "^and ", "")).OrderBy(x => x);
            var held = columns.Elements().Select(c => (string?)c.Attribute("Header") ?? "").Where(h => h.EndsWith("$/Hr", StringComparison.Ordinal)).OrderBy(x => x);
            Assert.Equal(held, named);
        }
        Assert.Equal(3, seen);   // fee bands, construction types, years
    }

    // ── V7: the pointer to get_at_risk_projects ───────────────────────────────────────────────────────────────────────
    [Fact]
    public void V7_TheAskPointer_CallsTheAtRiskToolByTheLevelsItReturns()
    {
        var context = (string)typeof(AnalyticsAiService).GetMethod("BuildContext", Any)!.Invoke(null, new object[] { new HistoricalAnalyticsViewModel() })!;
        var line = Assert.Single(context.Split('\n'), l => l.Contains("get_at_risk_projects"));
        // The two levels the tool's list is made of (DeliveryGapRule.AtRiskOrCritical), and not the 1.35 x budget rule it left.
        Assert.Contains(DeliveryGapRule.Critical, line);
        Assert.Contains(DeliveryGapRule.AtRisk, line);
        Assert.DoesNotContain("over-budget", line, StringComparison.OrdinalIgnoreCase);
    }

    // ── V8: Total Value ───────────────────────────────────────────────────────────────────────────────────────────────
    [Fact]
    public void V8_TotalValuesTooltip_IsTheTotalFeesOwnText_WhichCountsBillingPastTheFee()
    {
        Assert.Equal(130, JobFee.Total(100, 130));   // the figure: fixed fee and hourly work of 100, billed 130
        var label = XDocument.Load(AppFile("Financials", "ProjectFinancialDetailWindow.xaml")).Descendants()
            .Single(e => e.Name.LocalName == "TextBlock" && (string?)e.Attribute("Text") == "Total Value");
        var key = Regex.Match((string)label.Attribute("ToolTip")!, @"^\{fin:FinancialMetricTooltip Key=(\w+)\}$").Groups[1].Value;
        Assert.Equal("PmTools_Fee", key);            // the per-job Total Fee of the Overview, which this figure ties to (D86)
        Assert.Contains("plus anything billed past those two", FinancialMetricDefinitions.TryGetTooltipText(key));
        Assert.Contains("double grandTotal = JobFee.Total(beforeOverage, _billedToDate);", File.ReadAllText(AppFile("Financials", "ProjectFinancialDetailWindow.xaml.cs")));
    }

    // ── Follow-up 1: what an hours budget is made from ───────────────────────────────────────────────────────────────
    [Fact]
    public void TheBudgetTexts_NameTheFeeTheBudgetIsMadeFrom_NotTheTotalFee()
    {
        const string basis = "the fixed fee plus the work billed by the hour, without anything billed past those two";
        Assert.Equal(2, Regex.Matches(File.ReadAllText(AppFile("Financials", "FinancialsService.cs")), @"Budget = CalcBudget\(feeBeforeOverage, p\.Org, _odbcOptions\.(Eng|Draft)Rate, u3\);\s+(draftBudget|budgetSource = BudgetSources\.TargetRate)").Count);   // the code
        var xaml = File.ReadAllText(AppFile("Financials", "FinancialsWindow.xaml"));
        Assert.Equal(2, Regex.Matches(xaml, "\"Budgets are the fee ÷ the target rate[^\"]*" + basis + "[^\"]*\"").Count);   // the mode button and the badge
        Assert.DoesNotContain("Total Fee ÷ Target", xaml);
        var meeting = File.ReadAllText(AppFile("PMTools", "WorkloadMeetingWindow.xaml"));
        Assert.Contains(basis, meeting);
        Assert.DoesNotContain("Total Fee ÷ Target", meeting);
        // Analytics makes its budgets from the same fee (ProjectAnalyticsService: fee and hourly work, D18).
        Assert.Contains("var feeInJobCurrency = GetDouble(r, 9) + GetDouble(r, 36);", File.ReadAllText(AppFile("..", "Kor.Operations.Business", "Analytics", "ProjectAnalyticsService.cs")));
        foreach (var key in new[] { "HoursBudgeted", "PmTools_EngBudget", "PmTools_DraftBudget", "Hist_EstEngBgt", "Hist_EstDraftBgt" })
            Assert.Contains(basis, FinancialMetricDefinitions.TryGetTooltipText(key));
    }

    // ── Follow-up 2: the Executive Summary has no revenue figure ──────────────────────────────────────────────────────
    [Fact]
    public void TheExecutiveSummarysDescriptions_NameRevenueOnlyWhenATileOrTrendIsOne()
    {
        var titles = Regex.Matches(File.ReadAllText(AppFile("Financials", "ExecutiveSummaryService.cs")), @"(?:kpis|trends)\.Add\(Safe(?:Kpi|Trend)\(""([^""]+)""").Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(16, titles.Count);          // 13 tiles and 3 trends
        Assert.DoesNotContain(titles, t => t.Contains("revenue", StringComparison.OrdinalIgnoreCase));
        string Line(string file, string end) => Assert.Single(XDocument.Load(AppFile("Financials", file)).Descendants().Select(e => (string?)e.Attribute("Text") ?? ""), t => t.EndsWith(end, StringComparison.Ordinal));
        Assert.Equal("Billings, AR and delivery", Line("FinancialsWindow.xaml", "AR and delivery"));
        Assert.Equal("Recent billings, AR, and delivery movement.", Line("ExecutiveSummaryView.xaml", "delivery movement."));
    }

    // ── Follow-up 3, part of C3, which waits for Ian's yes (bd28be9b, 2382ae79, 4266fe68) ─────────────────────────────
    [Fact]
    public void C3_FeeBandAndConstructionTypeAccuracy_LeaveOutJobsWithLabourBefore2019_AsTheCardDoes()
    {
        HistoricalProjectRow Job(string w, double hours, int early) => new()
        {
            Wbs1 = w, Name = w, Status = "I", Fee = 60_000, EngHrs = hours, EstEngBudget = 60, EstDraftBudget = 40, ConstructionType = "Wood", LaborRowsBeforeTimesheets = early,
        };
        var vm = new HistoricalAnalyticsViewModel();
        vm.SetRows(new List<HistoricalProjectRow> { Job("1", 100, 0), Job("2", 400, 0), Job("3", 100, 2), Job("4", 60, 1) });   // within, over, and two whose hours are short
        Assert.Equal((2, 0.5), (vm.BudgetAccuracySample, vm.BudgetAccuracyPct!.Value));
        var band = Assert.Single(vm.FeeBandRows);
        Assert.Equal((4, 2, 0.5), (band.ProjectCount, band.ClosedProjectCount, band.BudgetAccuracyPct));
        var type = Assert.Single(vm.ConstructionTypeRows);
        Assert.Equal((4, 2, 0.5), (type.ProjectCount, type.ClosedProjectCount, type.BudgetAccuracyPct));

        // The columns say it, and "No rate" beside them no longer says that every other column counts every job.
        const string said = "A job with labour before 1 January 2019 is left out, because its hours from before that date are not in Deltek.";
        var tables = 0;
        foreach (var columns in XDocument.Load(AppFile("PMTools", "HistoricalAnalyticsWindow.xaml")).Descendants().Where(e => e.Name.LocalName == "DataGrid.Columns"))
        {
            string Tip(XElement c) => (string?)c.Attribute("ToolTipService.ToolTip") ?? "";
            var accuracy = columns.Elements().Where(c => c.ToString().Contains("BudgetAccuracyPct") || (((string?)c.Attribute("Binding")) ?? "").Contains("ClosedProjectCount")).ToList();
            var noRate = columns.Elements().SingleOrDefault(c => (((string?)c.Attribute("Binding")) ?? "").Contains("UnratedJobs") && (string?)c.Attribute("Header") == "No rate");
            if (accuracy.Count == 0) { if (noRate is not null) Assert.EndsWith("The other columns count every job.", Tip(noRate)); continue; }   // YoY Trend has no accuracy column
            tables++;
            Assert.Equal(2, accuracy.Count);
            Assert.All(accuracy, c => Assert.Contains(said, Tip(c)));
            Assert.EndsWith("Accuracy and its sample leave them out too; the other columns count every job.", Tip(noRate!));
        }
        Assert.Equal(2, tables);
        Assert.Contains(said, (string)typeof(HistoricalAnalyticsViewModel).GetField("AccuracyTooltip", Any)!.GetValue(null)!);   // the row's details
        // The proof's own side of the two columns, by its own reading of the raw postings (Past.Early).
        var proof = File.ReadAllText(AppFile("Kor.Transmittals.App.Tests", "Financials", "DeltekProof", "Independent.Tables.cs"));
        Assert.Contains("var closed = jobs.Where(x => !x.Early && !x.J.M.Active && ", proof);
    }

    // ── V10: two counts of undated jobs ───────────────────────────────────────────────────────────────────────────────
    [Fact]
    public void V10_UnderAFilter_EachCountOfUndatedJobs_SaysWhichJobsItCovers()
    {
        HistoricalProjectRow Row(int w, DateTime? opened) => new() { Wbs1 = w.ToString(), Name = "Job " + w, Pm = w == 99 ? "Lee" : "Pat", Status = "A", Fee = 100_000, EngHrs = 10, OpenDate = opened };
        var vm = new HistoricalAnalyticsViewModel();
        vm.SetRows(Enumerable.Range(10, 5).Select(i => Row(i, new DateTime(2021, 11, i))).Concat(new[] { Row(97, null), Row(98, null), Row(99, null) }).ToList());
        vm.ViewMode = "YoY Trend";
        vm.SelectedPm = "Lee";
        // One job is shown and it is undated; of all eight, three are.
        Assert.StartsWith("1 of 8 projects shown (1 of the projects shown has no open date and is in no year row) ", vm.FilterCountText);
        Assert.Contains("it is empty on 3 of all 8 client jobs, ", vm.FilterCountText);
        vm.SelectedPm = "Pat";
        Assert.StartsWith("7 of 8 projects shown (2 of the projects shown have no open date and are in no year row) ", vm.FilterCountText);
        Assert.Contains("it is empty on 3 of all 8 client jobs, ", vm.FilterCountText);
    }
}
