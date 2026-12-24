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
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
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
/// tooltip against JobFee; what each undated-job count says it covers; and L3 to L7, 22 Dec: texts drawn whole in the Analytics
/// details, count line and YoY headings and the P&amp;L names, the workbooks' headings and filter texts as read back, the fee every
/// budget text names, and the columns of the breakdown windows.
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
        Assert.Equal(2, Regex.Matches(File.ReadAllText(AppFile("Financials", "FinancialsService.cs")), @"Budget = CalcBudget\(feeBeforeOverage, p\.Org, rates\.(Eng|Draft), u3, rates\.Target, usdToCad\);\s+(draftBudget|budgetSource = BudgetSources\.TargetRate)").Count);   // the code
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

    /// <summary>COMPARES every explanation in the app's XAML and every C# line of the app, the business code and the MCP server that
    /// divides a fee by a target. DOES NOT READ: a formula line in the dictionary (its entry's text above names the fee).</summary>
    [Fact]
    public async Task L6_NoBudgetTextNamesTheTotalFee_AndEachExplanationNamesTheFeeItUses()
    {
        const string basis = "fixed fee plus the work billed by the hour, without anything billed past those two";
        var root = XamlStaticResourceOrderTests.GetRepoRoot();
        var sep = Path.DirectorySeparatorChar;
        var files = new[] { "Kor.Operations.App", "Kor.Operations.Business", "Kor.Operations.Mcp" }.SelectMany(d => Directory.EnumerateFiles(Path.Combine(root, d), "*.*", SearchOption.AllDirectories))
            .Where(f => (f.EndsWith(".cs") || f.EndsWith(".xaml")) && !f.Contains($"{sep}obj{sep}") && !f.Contains($"{sep}bin{sep}") && !f.Contains("Tests")).ToList();
        Assert.True(files.Count > 500, $"only {files.Count} files read");
        var total = files.Where(f => Regex.IsMatch(File.ReadAllText(f), @"total fees?\s*(÷|/|divided by)\s*(the )?target", RegexOptions.IgnoreCase)).Select(f => Path.GetFileName(f)).ToList();
        Assert.True(total.Count == 0, "still the total fee: " + string.Join(", ", total));
        var texts = files.Where(f => f.EndsWith(".xaml")).SelectMany(f => XDocument.Load(f).DescendantNodes().SelectMany(n => n is XText t ? new[] { t.Value } : n is XElement e ? e.Attributes().Select(a => a.Value) : Array.Empty<string>())
            .Select(t => (File: Path.GetFileName(f), Text: t))).Where(t => t.Text.Length > 60 && Regex.IsMatch(t.Text, @"fee\s*(÷|/)\s*(the )?target", RegexOptions.IgnoreCase)).ToList();
        Assert.True(texts.Count >= 9, $"only {texts.Count} explanations found");
        var silent = texts.Where(t => !t.Text.Contains(basis)).Select(t => t.File + ": " + t.Text.Trim()[..60]).ToList();
        Assert.True(silent.Count == 0, $"{silent.Count} of {texts.Count} do not say which fee: " + string.Join("; ", silent));

        foreach (var source in new[] { BudgetSources.TargetRate, BudgetSources.Formula })
            await Task.Run(() => UiThread.Run(async _ =>
            {
                var pm = new PmToolsViewModel(new FinancialsService(new DeltekOdbcOptions { Dsn = "kor-test-no-such-dsn", Catalog = "NoSuchCatalog" }, new FinancialsOptions()), (_, _, _) => Task.FromResult(new FinancialsSnapshot
                {
                    RefreshedAt = DateTimeOffset.Now, UsdToCadRate = 1.36, Headline = new() { Projects = 1 },
                    Rows = new List<FinancialsProjectRow> { new() { Wbs1 = "1", Name = "Job 1", Pm = "Pat", Org = "CAD", Fee = 1000, EngHrs = 1, EngBudget = 5, DraftBudget = 5, BudgetSource = source } },
                }));
                await pm.ReloadAsync(false);
                Assert.Contains(basis, pm.BudgetMethodTooltip);
                Assert.Contains(basis, pm.ProjectRows[0].BudgetTooltip);
            }));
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
        Assert.Contains("The opening date is empty on 3 of all 8 client jobs, ", vm.FilterCountText);
        vm.SelectedPm = "Pat";
        Assert.StartsWith("7 of 8 projects shown (2 of the projects shown have no open date and are in no year row) ", vm.FilterCountText);
        Assert.Contains("The opening date is empty on 3 of all 8 client jobs, ", vm.FilterCountText);
    }

    // ── 22 Dec, seen on the screens (row 10464) ─────────────────────────────────────────────────────────────────────────
    private static IEnumerable<T> Drawn<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var c = VisualTreeHelper.GetChild(root, i);
            if (c is UIElement { Visibility: not Visibility.Visible }) continue;
            if (c is T t) yield return t;
            foreach (var g in Drawn<T>(c)) yield return g;
        }
    }

    /// <summary>What is wrong with how a text is drawn inside <paramref name="within"/>: nothing drawn, or cut; empty when it is whole.</summary>
    private static string Cut(TextBlock t, FrameworkElement within)
    {
        if (t.ActualWidth < 1) return $"'{t.Text}' is not drawn";
        var one = new FormattedText(t.Text, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(t.FontFamily, t.FontStyle, t.FontWeight, t.FontStretch), t.FontSize, Brushes.Black, 1.0);
        if (t.TextWrapping != TextWrapping.NoWrap) one.MaxTextWidth = t.ActualWidth + 2;   // the longest line fits its own width
        var right = t.TranslatePoint(new Point(0, 0), within).X + Math.Min(t.ActualWidth, LayoutInformation.GetLayoutClip(t)?.Bounds.Width ?? t.ActualWidth);
        return one.Width > t.ActualWidth + 3 || one.Height > t.ActualHeight + 1.5 || right > within.ActualWidth + 1.5 || LayoutInformation.GetLayoutClip(t) is not null
            ? $"'{t.Text}' is cut" : "";
    }

    private static string Png(string name) => Path.Combine(Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "kor-fin-looks")).FullName, name + ".png");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void L3_TheEstimateErrorLine_ShowsItsNameAndAllOfItsText(bool drafting) => WithAnalytics((window, _, _, _) =>
    {
        var vm = (HistoricalAnalyticsViewModel)window.DataContext;
        vm.SetPmSummaryDetail(new PmPerformanceSummaryRow
        {
            Pm = "Pat", ProjectCount = 61, MeanAbsEngError = 1322, EstimatedEngJobs = 128, EngErrorPct = 2.53, AvgEngDelta = -311,
            MeanAbsDraftError = 1322, EstimatedDraftJobs = 128, DraftErrorPct = 2.53, AvgDraftDelta = -293, ScoredOnDrafting = drafting,
        }, drafting ? "DM" : "PM");
        ((FrameworkElement)window.FindName("SummaryDetailContent")).Visibility = Visibility.Visible;
        InspectionsWindowRenderTests.Render(window, new Size(1900, 1032), Png("detail-" + (drafting ? "dm" : "pm")));
        var faults = new List<string>();
        var panel = (FrameworkElement)window.FindName("SummaryDetailContent");
        foreach (var line in vm.DetailMetrics.Where(m => !m.IsHeader && !m.IsExplanation))
        {
            var texts = Drawn<TextBlock>(panel).Where(t => ReferenceEquals(t.DataContext, line)).ToList();
            Assert.Equal(new[] { line.Label, line.Value }, texts.Select(t => t.Text));
            faults.AddRange(texts.Select(t => Cut(t, panel)).Where(f => f.Length > 0));
        }
        Assert.Contains(vm.DetailMetrics, m => m.Label == (drafting ? "Draft Estimate Error" : "Eng Estimate Error") && m.Value == "253% of the hours estimated (1,322 hrs a job over 128 jobs)");
        Assert.True(faults.Count == 0, string.Join("; ", faults));
    });

    /// <summary>A heading's contrast as Excel draws it: the cell's own colours, else the table style's (TableStyleLight9: white on blue).</summary>
    private static double HeadingContrast(IXLCell cell, bool inTable)
    {
        static double Lum(System.Drawing.Color c)
        {
            static double L(byte v) { var s = v / 255.0; return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4); }
            return 0.2126 * L(c.R) + 0.7152 * L(c.G) + 0.0722 * L(c.B);
        }
        static System.Drawing.Color Of(XLColor c, System.Drawing.Color otherwise) => c.ColorType == XLColorType.Color && c.Color.A != 0 ? c.Color : otherwise;
        // Excel lets the table style colour a font that is the Normal style's own black.
        var font = Lum(inTable && cell.Style.Font.FontColor.Equals(cell.Worksheet.Workbook.Style.Font.FontColor) ? System.Drawing.Color.White : Of(cell.Style.Font.FontColor, inTable ? System.Drawing.Color.White : System.Drawing.Color.Black));
        var fill = Lum(cell.Style.Fill.PatternType == XLFillPatternValues.None ? (inTable ? System.Drawing.Color.FromArgb(0x4F, 0x81, 0xBD) : System.Drawing.Color.White) : Of(cell.Style.Fill.BackgroundColor, System.Drawing.Color.White));
        return (Math.Max(font, fill) + 0.05) / (Math.Min(font, fill) + 0.05);
    }

    [Theory]
    [InlineData("Billed")]
    [InlineData("GL")]
    [InlineData("Overview engineering")]
    [InlineData("Overview drafting")]
    [InlineData("PM Capacity")]
    public void L4_EveryWorkbooksHeadings_CanBeRead(string book)
    {
        var job = new FinancialsProjectRow { Wbs1 = "31001-01", Name = "Job", Org = "CAD", Fee = 1000, EngBudget = 10, DraftBudget = 10 };
        var headings = ReadBack(p =>
        {
            if (book is "Billed" or "GL") PnlPresenterParts.ExportToExcel(p, OneLine(), book, new[] { ("From", "2026-10-01") });
            else if (book == "PM Capacity") PmToolsExportService.ExportUtilization(p, "Engineering", true, new List<UtilizationRow> { UtilizationRow.FromProject(job) }, null, 1.36, "Basis.");
            else FinancialsWindow.WriteUtilizationWorkbook(p, book.EndsWith("engineering") ? new[] { UtilizationRow.FromProject(job) } : null, book.EndsWith("engineering") ? null : new[] { DraftUtilizationRow.FromProject(job) }, 1.36, "Basis.");
        }, ws =>
        {
            var table = ws.Tables.SingleOrDefault();
            var row = table?.HeadersRow().RowNumber() ?? 3;
            return ws.Row(row).CellsUsed().Select(c => (Text: c.GetString(), Contrast: HeadingContrast(c, table is not null), Room: c.WorksheetColumn().Width - c.GetString().Length)).ToList();
        });
        Assert.True(headings.Count >= 11, $"only {headings.Count} headings read");
        var faint = headings.Where(h => h.Contrast < 4.5).Select(h => $"{h.Text} {h.Contrast:0.0}:1").ToList();
        Assert.True(faint.Count == 0, $"{faint.Count} of {headings.Count} headings of the {book} workbook cannot be read: {string.Join(", ", faint)}");
        if (book is "Billed" or "GL")   // room for the heading and its filter button
            Assert.True(headings.All(h => h.Room >= 3), string.Join(", ", headings.Where(h => h.Room < 3).Select(h => $"{h.Text}: {h.Room:0.0} spare")));
    }

    private static PnlPresenterParts.ExportSnapshot OneLine() => new()
    {
        PeriodHeaders = new[] { "Oct-26", "Nov-26" },
        Rows = new[] { new PnlPresenterParts.ExportRow { Section = "Indirect Expenses", LineItem = "Rent", RowKind = "Detail", PeriodValues = new[] { 1m, 2m }, PeriodBlank = new[] { false, false } } },
    };

    /// <summary>A text longer than its column is cut by the filled cell on its right, unless it wraps and its row is high enough.</summary>
    [Fact]
    public void L4_ThePnlWorkbooksFilterTexts_AreWhole()
    {
        var filters = new[] { ("Statement", "Income Statement Grouped Expenses, as laid out in Deltek"), ("From", "2026-10-01"), ("To", "2027-02-28"), ("Org", "All (CAD, USA, BCC)"), ("Signs", "Revenue positive, expenses negative"),
            ("Currency", "CAD (USA converted at 1.36 CAD per USD)"), ("Not whole months", "Dec 2026 is not finished: its figures run to 22 Dec 2026 and will change.") };
        var cut = ReadBack(p => PnlPresenterParts.ExportToExcel(p, OneLine(), "GL", filters), ws => filters.SelectMany((f, i) => new[] { (Col: 2 * i + 1, Text: f.Item1), (Col: 2 * i + 2, Text: f.Item2) }).Where(x =>
        {
            var cell = ws.Cell(2, x.Col);
            Assert.Equal(x.Text, cell.GetString());
            var width = (int)ws.Column(x.Col).Width - 1;
            if (x.Text.Length <= width || ws.Cell(2, x.Col + 1).IsEmpty()) return false;
            var (lines, at) = (1, 0);
            foreach (var word in x.Text.Split(' ')) { if (at > 0 && at + 1 + word.Length > width) { lines++; at = 0; } at += word.Length + (at > 0 ? 1 : 0); }
            return !cell.Style.Alignment.WrapText || ws.Row(2).Height < 15 * lines;
        }).Select(x => x.Text).ToList());
        Assert.True(cut.Count == 0, "cut: " + string.Join("; ", cut));
    }

    [Theory]
    [InlineData(1900)]
    [InlineData(1280)]
    public void L5_TheUndatedJobsLine_IsWhole(int width) => WithAnalytics((window, _, _, _) =>
    {
        HistoricalProjectRow Row(int w, DateTime? opened) => new() { Wbs1 = w.ToString(), Name = "Job " + w, Pm = "Pat", Status = "A", Fee = 100_000, EngHrs = 10, OpenDate = opened };
        var vm = (HistoricalAnalyticsViewModel)window.DataContext;
        vm.SetRows(Enumerable.Range(10, 5).Select(i => Row(i, new DateTime(2021, 11, i))).Concat(new[] { Row(97, null), Row(98, null), Row(8, new DateTime(2019, 3, 1)) }).ToList());
        vm.ViewMode = "YoY Trend";
        InspectionsWindowRenderTests.Render(window, new Size(width, 1032), Png("yoy-" + width));
        var root = (FrameworkElement)window.Content;
        var line = Drawn<TextBlock>(root).Single(t => t.Text == vm.FilterCountText);
        Assert.True(line.Text.Length > 300, "the line is short, so this proves nothing: " + line.Text);
        Assert.Equal("", Cut(line, root));
        var heads = Drawn<DataGridColumnHeader>((DependencyObject)window.FindName("YoYGrid")).Where(h => h.Column is not null).ToList();
        Assert.True(heads.Count >= 12, $"only {heads.Count} YoY headings drawn");
        var cut = heads.SelectMany(h => Drawn<TextBlock>(h).Select(t => Cut(t, h))).Where(f => f.Length > 0).ToList();
        Assert.True(cut.Count == 0, string.Join("; ", cut));
    });

    [Fact]
    public void L5_TheGlScreensNames_AndMonthHeadings_AreWhole() => FinancialsWindowRenderTests.WithTheApp(() =>
    {
        var months = new[] { "Jan-26 (202601)", "Dec-26 (202612)" };
        var table = new DataTable();
        foreach (var c in new[] { "Section", "LineItem", "RowKind" }) table.Columns.Add(c, typeof(string));
        foreach (var c in new[] { "SectionSort", "LineSort" }) table.Columns.Add(c, typeof(int));
        table.Columns.Add("IsAllZero", typeof(bool));
        foreach (var c in months.Concat(new[] { "Current", "Prior", "MoM", "MoMPct", "YTD", "TTM", "PctOfRevenue" })) table.Columns.Add(c, typeof(decimal));
        var names = new[] { GlProfitLossService.NetWithoutOwnDividend, GlProfitLossService.NetWithOwnDividend, "Rent" };
        foreach (var n in names) table.Rows.Add("Summary", n, "GrandTotal", 0, 0, false, 1m, 2m, 3m, 4m, 5m, 6m, 7m, 8m, 9m);
        var grid = new DataGrid { AutoGenerateColumns = false, CanUserAddRows = false, FontSize = 12, RowStyle = new Style(typeof(DataGridRow)) { Setters = { new Setter(Control.FontWeightProperty, FontWeights.Bold), new Setter(FrameworkElement.MinHeightProperty, 26.0) } },
            ColumnHeaderStyle = new Style(typeof(DataGridColumnHeader)) { Setters = { new Setter(Control.PaddingProperty, new Thickness(8, 0, 8, 0)), new Setter(Control.FontWeightProperty, FontWeights.SemiBold) } } };
        var window = new Window { Content = grid };
        // The GL screen's heading: the text, then the info icon.
        PnlPresenterParts.BindGrid(grid, table, months, false, (text, _) => new StackPanel { Orientation = Orientation.Horizontal, Children = { new TextBlock { Text = text }, new Border { Width = 16, Height = 16, Margin = new Thickness(6, 0, 0, 0), Background = Brushes.Gray } } });
        InspectionsWindowRenderTests.Render(window, new Size(1300, 400), Png("pnl-names"));
        var cells = Drawn<DataGridCell>(grid).Where(c => c.Column.DisplayIndex == 0).ToList();
        Assert.Equal(names, cells.Select(c => Drawn<TextBlock>(c).Single().Text));
        // Five months still fit a 1900 window without scrolling (the grid is 1778 wide there): at 140 a month, % Rev was cut.
        Assert.True(grid.Columns.Sum(c => c.MinWidth) + 3 * grid.Columns[1].MinWidth <= 1778, "five months do not fit a 1900 window");
        var cut = cells.Select(c => Cut(Drawn<TextBlock>(c).Single(), c)).Where(f => f.Length > 0).ToList();
        foreach (var h in Drawn<DataGridColumnHeader>(grid).Where(h => h.Column is not null))
        {
            var icon = Drawn<Border>(h).Single(b => b.Background == Brushes.Gray);
            if (icon.TranslatePoint(new Point(16, 0), h).X > h.ActualWidth) cut.Add($"the icon of '{Drawn<TextBlock>(h).First().Text}' is cut");
        }
        Assert.True(cut.Count == 0, string.Join("; ", cut));
    });

    [Fact]
    public void L7_TheBreakdownWindows_ShowNoInternalColumn() => FinancialsWindowRenderTests.WithTheApp(() =>
    {
        var dt = new DataTable();
        foreach (var (name, type) in new[] { ("LineItem", typeof(string)), ("LineGroupCode", typeof(short)), ("Dec", typeof(decimal)), ("Jan", typeof(decimal)) }) dt.Columns.Add(name, type);
        var row = dt.Rows.Add("Rent", (short)2, 1234m, DBNull.Value);
        var (names, periods) = (new[] { "Dec", "Jan" }, new[] { 202612, 202701 });
        string[] Headings(System.Collections.IEnumerable rows)
        {
            var grid = GlProfitLossView.DrilldownGrid(rows);
            var host = new Window { Content = grid };
            grid.Measure(new Size(900, 500));
            grid.Arrange(new Rect(0, 0, 900, 500));
            grid.UpdateLayout();
            GC.KeepAlive(host);
            return grid.Columns.Where(c => c.Visibility == Visibility.Visible).Select(c => c.Header?.ToString() ?? "").ToArray();
        }
        Assert.Equal(new[] { "Period", "Amount" }, Headings(GlProfitLossView.BilledPeriodRows(row, "7010", names, periods)));
        Assert.Equal(new[] { "Period", "Amount" }, Headings(GlProfitLossView.PostedPeriodRows(row, names, periods)));
        // The window's two other generated grids: the lines of a total, and the ledger rows of a posted cell.
        var line = typeof(GlProfitLossView).GetNestedType("PnLContributorRow", Any)!;
        var lines = Array.CreateInstance(line, 1);
        lines.SetValue(Activator.CreateInstance(line, "Rent", 1m, null, null, null, null), 0);
        Assert.Equal(new[] { "Line Item", "Current", "Prior", "YTD", "TTM", "% Rev" }, Headings(lines));
        var ledger = Headings(new[] { new GlProfitLossService.LedgerTransactionDrilldownRow("AP", 202612, null, "1", "X", "7010.00", "AP", "Rent", 1m, 1) });
        Assert.DoesNotContain("PostSeq", ledger);
        Assert.Contains("Posted", ledger);
    });

    // ── the rest of the code review, 22 Dec (row 10464) ─────────────────────────────────────────────────────────────────
    [Fact]
    public void R10_AJobUnderTwoDrafters_IsCountedOnce_InTheWorkbooksRateNote()
    {
        var early = PmProjectRow.FromProject(new FinancialsProjectRow { Wbs1 = "20001-01", Name = "Old", Org = "CAD", Fee = 1000, EarlierLaborRows = 1 }, 1.36);
        var other = PmProjectRow.FromProject(new FinancialsProjectRow { Wbs1 = "30001-01", Name = "New", Org = "CAD", Fee = 1000 }, 1.36);
        var groups = new[] { new PmGroupViewModel("Ann", new[] { early, other }), new PmGroupViewModel("Bob", new[] { early }) };
        foreach (var write in new Action<string>[]
        {
            p => PmToolsExportService.ExportPmGroups(p, groups, PmToolsExportService.Basis(false, 2, 1.36), byDrafter: true),
            p => PmToolsExportService.ExportMeeting(p, "22 Dec", groups, new Dictionary<string, Kor.Operations.App.PMTools.WorkloadMeetingProjectRow>(), null, PmToolsExportService.Basis(false, 2, 1.36)),
        })
        {
            var line = ReadBack(write, ws => ws.Cell(2, 1).GetString());
            Assert.StartsWith("All active jobs: 2.", line);
            Assert.EndsWith("Left out here: 1 of 2 jobs.", line);
        }
    }

    [Fact]
    public void R12_TheMedianRate_IsNamedOnlyForTheTablesThatHaveIt()
    {
        var doc = XDocument.Load(AppFile("PMTools", "HistoricalAnalyticsWindow.xaml"));
        bool Has(string grid) => doc.Descendants().Single(e => e.Attributes().Any(a => a.Name.LocalName == "Name" && a.Value == grid)).Descendants().Any(c => (string?)c.Attribute("Header") == "Med $/Hr");
        Assert.Equal((true, true, false), (Has("FeeBandGrid"), Has("ConstTypeGrid"), Has("YoYGrid")));
        var text = FinancialMetricDefinitions.TryGetTooltipText("Hist_FeePerHr")!;
        Assert.Contains("for the $/Hr and Net$/Hr of Fee Bands, Construction Type and YoY Trend, and for the Med $/Hr of the first two", text);
        Assert.DoesNotContain("Med $/Hr of Fee Bands, Construction Type and YoY Trend", text);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void R14_TheSecondNetRowsDrill_AddsUpToTheRow_InDollarsAndInPercentOfRevenue(bool allOrgs)
    {
        var dt = new DataTable();
        foreach (var (name, type) in new[] { ("Section", typeof(string)), ("LineItem", typeof(string)), ("RowKind", typeof(string)), ("LineGroupCode", typeof(short)), (GlProfitLossService.TotalBucketColumn, typeof(string)), ("Current", typeof(decimal)), ("PctOfRevenue", typeof(decimal)) })
            dt.Columns.Add(name, type);
        // A month with a dividend of 200,000: inside the CAD org's revenue, outside the revenue of all orgs.
        var (revenue, net) = allOrgs ? (300_000m, 10_000m) : (500_000m, 210_000m);
        var (name2, net2, revenue2) = allOrgs ? (GlProfitLossService.NetWithOwnDividend, 210_000m, 500_000m) : (GlProfitLossService.NetWithoutOwnDividend, 10_000m, 300_000m);
        void Add(string line, string kind, object code, string bucket, decimal amount, decimal of) => dt.Rows.Add("S", line, kind, code, bucket, amount, amount / of);
        Add("Fees", "Detail", (short)1, "Income", 300_000m, revenue);
        if (!allOrgs) Add("Dividend Income", "Detail", (short)2, "Income", 200_000m, revenue);
        Add("Rent", "Detail", (short)3, "Expense", -290_000m, revenue);
        Add("Dividend from KOR's own US company", "Detail", (short)-4500, "", 200_000m, revenue);
        Add("Total Revenue", "GrandTotal", DBNull.Value, "", revenue, revenue);
        Add("Net Income", "GrandTotal", DBNull.Value, "", net, revenue);
        Add(name2, "GrandTotal", DBNull.Value, "", net2, revenue2);

        var presenter = System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(GlProfitLossPresenter));
        typeof(GlProfitLossPresenter).GetField("_lastResult", Any)!.SetValue(presenter, new GlProfitLossService.BuildResult(dt, new[] { 202605 }, new[] { "Current" }, Array.Empty<decimal>(), Array.Empty<decimal>(), Array.Empty<decimal>(), Array.Empty<string>(), 202605));
        var view = System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(GlProfitLossView));
        typeof(GlProfitLossView).GetField("_postedDrillPresenter", Any)!.SetValue(view, presenter);
        var rows = ((System.Collections.IEnumerable)typeof(GlProfitLossView).GetMethod("ContributorRows", Any)!.Invoke(view, new object?[] { "GrandTotal", name2, "Summary", null })!).Cast<object>().ToList();
        object? Get(object r, string p) => r.GetType().GetProperty(p)!.GetValue(r);
        Assert.Equal(net2, rows.Sum(r => (decimal)Get(r, "CurrentRaw")!));
        var percents = rows.Sum(r => decimal.Parse(((string)Get(r, "PercentOfRevenue")!).TrimEnd('%', ' ')));
        Assert.True(Math.Abs(percents - 100 * net2 / revenue2) <= 0.2m, $"the drill's % of revenue adds up to {percents}, the row says {100 * net2 / revenue2:0.0}");
        Assert.Contains("on its own basis: Total Revenue with, or without, that dividend", FinancialMetricDefinitions.TryGetTooltipText("GlPnL_PctOfRevenue"));
    }

    [Fact]
    public void R16_TheCopiedText_NamesTheTileAsTheScreenDoes()
        => Assert.StartsWith("KPI: Projects Over Budget (engineering hours)", new MetricDetailVm(MetricKind.Kpi, "Projects Over Budget", "3", "", "").ToClipboardText());
}
