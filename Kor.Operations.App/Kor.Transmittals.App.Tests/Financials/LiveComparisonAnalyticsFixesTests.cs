#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Kor.Operations.PMTools;
using Kor.Operations.Shared;
using Xunit;

namespace Kor.Operations.App.Tests.Financials;

/// <summary>
/// The Analytics faults the live comparison with Deltek found on 22 Dec 2026 (board row 10574, half 1; the pre-2019 peer rule is
/// in <see cref="LiveComparisonPre2019PeersTests"/>).
/// COMPARES: which similar jobs are chosen when fees tie and when a fee is exactly 15% or 30% away (the view model and
/// PeerBudgetEstimator, one rule); what the similar-jobs figures hold when there is no similar job; which rows the Low earning
/// rate trigger marks; and the words of the billing speed, client count, own-work grade and Project Billable % texts.
/// DOES NOT COMPARE: any figure against Deltek (the live proof does), how the window draws the dash, or the Clients screen's words.
/// A same-class fault it would NOT catch: a second copy of the similar-jobs rule written somewhere else and never called here.
/// </summary>
public sealed class LiveComparisonAnalyticsFixesTests
{
    private static HistoricalProjectRow Job(string id, double fee, double eng = 60, double draft = 40, string status = "C", int early = 0, DateTime? open = null, string pm = "Ann", string client = "C1") => new()
    {
        Wbs1 = id, Name = id, Pm = pm, DraftingManager = "", Status = status, Fee = fee, EngHrs = eng, DraftHrs = draft, TotalAllHrs = eng + draft,
        ClientId = client, OpenDate = open, LaborRowsBeforeTimesheets = early, EstEngBudget = eng, EstDraftBudget = draft,
    };

    private static HistoricalAnalyticsViewModel Shown(List<HistoricalProjectRow> rows, string select)
    {
        var vm = new HistoricalAnalyticsViewModel();
        vm.SetRows(rows);
        vm.SelectedRow = rows.Single(r => r.Wbs1 == select);
        return vm;
    }

    private static string Source(params string[] parts)
        => File.ReadAllText(Path.Combine(new[] { XamlStaticResourceOrderTests.GetRepoRoot() }.Concat(parts).ToArray()));

    // ── (1) nine jobs equally close in fee: the eight lowest job numbers, whatever order Deltek gave them in ──
    [Fact]
    public void SimilarJobs_EquallyClose_TakeTheLowerJobNumbers_InAnyRowOrder()
    {
        var peers = Enumerable.Range(1, 9).Select(i => Job("P" + i, 10_100, eng: 60 + i)).ToList();
        foreach (var order in new[] { peers.AsEnumerable().Reverse().ToList(), peers.ToList() })
        {
            var rows = new List<HistoricalProjectRow> { Job("S", 10_000) };
            rows.AddRange(order);
            var vm = Shown(rows, "S");
            Assert.Equal(new[] { "P1", "P2", "P3", "P4", "P5", "P6", "P7", "P8" }, vm.SimilarProjects.Select(r => r.Wbs1).ToArray());
        }
    }

    [Fact]
    public void PeerBudgetEstimator_EquallyClose_TakesTheLowerJobNumbers()
    {
        var peers = Enumerable.Range(1, 9).Reverse().Select(i => new PeerBudgetEstimator.PeerProject { Wbs1 = "P" + i, Fee = 10_100, EngHrs = i * 10, DraftHrs = 1 }).ToList();
        var (eng, _, count) = PeerBudgetEstimator.Estimate(10_000, "", "", "", peers, "S");
        Assert.Equal(8, count);
        Assert.Equal(45, eng, 6);   // P1 to P8: the median of 10..80; with P9 in place of P1 it reads 55
    }

    // ── (2) a fee exactly 15% or 30% away is inside the limit ──
    [Fact]
    public void PeerBudgetEstimator_AFeeExactlyAtALimit_IsInside()
    {
        var wrong = new List<string>();
        for (var fee = 100m; fee <= 20_000m; fee += 100m)
        {
            foreach (var (part, name) in new[] { (0.15m, "15%"), (0.30m, "30%") })
                foreach (var side in new[] { 1m + part, 1m - part })
                {
                    // Three jobs exactly at the limit, and three a little further out that only the wider search would bring in.
                    var peers = Enumerable.Range(1, 3).Select(i => new PeerBudgetEstimator.PeerProject { Wbs1 = "A" + i, Fee = (double)(fee * side), EngHrs = 10, DraftHrs = 1 }).ToList();
                    if (part == 0.15m) peers.AddRange(Enumerable.Range(1, 3).Select(i => new PeerBudgetEstimator.PeerProject { Wbs1 = "B" + i, Fee = (double)(fee * (side > 1 ? 1.25m : 0.75m)), EngHrs = 999, DraftHrs = 1 }));
                    var (eng, _, count) = PeerBudgetEstimator.Estimate((double)fee, "", "", "", peers, "S");
                    if (count != 3 || Math.Abs(eng - 10) > 1e-9) wrong.Add($"{fee} {name} x{side}: {count} peers, {eng} h");
                }
        }
        Assert.True(wrong.Count == 0, $"{wrong.Count} limits dropped a job exactly on them: {string.Join("; ", wrong.Take(6))}");
    }

    [Fact]
    public void SimilarJobs_AFeeExactly15PercentAway_IsInside()
    {
        // 100 x 1.15 is 114.99999999999999 in binary: the three jobs at 115 fell out, and the 30% search brought in six.
        var rows = new List<HistoricalProjectRow> { Job("S", 100) };
        rows.AddRange(Enumerable.Range(1, 3).Select(i => Job("A" + i, 115)));
        rows.AddRange(Enumerable.Range(1, 3).Select(i => Job("B" + i, 125)));
        var vm = Shown(rows, "S");
        Assert.Equal(new[] { "A1", "A2", "A3" }, vm.SimilarProjects.Select(r => r.Wbs1).ToArray());
    }

    [Fact]
    public void SimilarJobs_HaveOneCopyOfTheRule()
    {
        var vm = Source("Kor.Operations.App", "PMTools", "HistoricalAnalyticsViewModel.cs");
        Assert.Contains("PeerBudgetEstimator.Choose(", vm);
        Assert.DoesNotContain("new[] { 0.15, 0.30 }", vm);
        Assert.Contains("new[] { 0.15m, 0.30m }", Source("Kor.Operations.App", "Shared", "PeerBudgetEstimator.cs"));
    }

    // ── (4) a job whose supplier costs are at or above its fee is a low earner; only a job with no rate is left unmarked ──
    [Theory]
    [InlineData(0.0, 100.0, false, 80.0, true)]      // suppliers took the whole fee: a rate of zero
    [InlineData(-59.28, 100.0, false, 80.0, true)]   // and more than the fee
    [InlineData(50.0, 100.0, false, 80.0, true)]
    [InlineData(100.0, 100.0, false, 80.0, false)]   // at the limit is not below it
    [InlineData(0.0, 100.0, true, 80.0, false)]      // labour before 2019: no rate
    [InlineData(0.0, 100.0, false, 0.0, false)]      // no production hours: no rate
    [InlineData(50.0, 0.0, false, 80.0, false)]      // no limit to be under
    public void LowEarningRate_MarksEveryRatedJobUnderTheLimit(double net, double limit, bool hoursIncomplete, double hours, bool marked)
    {
        var got = new LessThanConverter().Convert(new object[] { net, limit, hoursIncomplete, hours }, typeof(bool), "", CultureInfo.InvariantCulture);
        Assert.Equal(marked, (bool)got);
    }

    [Fact]
    public void LowEarningRate_TheWindowAndTheProofReader_GiveTheTriggerTheRateTest()
    {
        var xaml = Source("Kor.Operations.App", "PMTools", "HistoricalAnalyticsWindow.xaml");
        var at = xaml.IndexOf("<MultiBinding Converter=\"{StaticResource LessThan}\">", StringComparison.Ordinal);
        Assert.True(at >= 0);
        var trigger = xaml[at..xaml.IndexOf("</MultiBinding>", at, StringComparison.Ordinal)];
        Assert.Contains("Path=\"HoursIncomplete\"", trigger);
        Assert.Contains("Path=\"TotalEngDraft\"", trigger);
        Assert.Contains("r.HoursIncomplete, r.TotalEngDraft", Source("Kor.Operations.App", "Kor.Transmittals.App.Tests", "Financials", "DeltekProof", "AppFigures.Prove1.cs"));
    }

    // ── (5) no similar job: a dash and the words, not 0 h and $0 ──
    private static double? Figure(double? shown) => shown;
    [Fact]
    public void SimilarJobs_WhenNoneIsFound_HaveNoFigures_AndTheWindowSaysSo()
    {
        var vm = Shown(new List<HistoricalProjectRow> { Job("S", 10_000), Job("far", 90_000) }, "S");
        Assert.Equal(0, vm.PeerCount);
        Assert.False(Figure(vm.PeerMedianEngHrs).HasValue);
        Assert.False(Figure(vm.PeerMedianDraftHrs).HasValue);
        Assert.False(Figure(vm.PeerMedianTotalHrs).HasValue);
        Assert.False(Figure(vm.PeerMedianFeePerHr).HasValue);
        var xaml = Source("Kor.Operations.App", "PMTools", "HistoricalAnalyticsWindow.xaml");
        Assert.Contains("No similar closed project was found", xaml);
        foreach (var figure in new[] { "PeerMedianEngHrs", "PeerMedianDraftHrs", "PeerMedianTotalHrs", "PeerMedianFeePerHr" })
        {
            var line = xaml.Split('\n').Single(l => l.Contains("DataContext." + figure + ","));
            Assert.Contains("TargetNullValue='—'", line);
        }
    }

    [Fact]
    public void SimilarJobs_WhenFound_StillHaveTheirFigures()
    {
        var rows = new List<HistoricalProjectRow> { Job("S", 10_000) };
        rows.AddRange(Enumerable.Range(1, 3).Select(i => Job("A" + i, 10_000 + i)));
        var vm = Shown(rows, "S");
        Assert.Equal(3, vm.PeerCount);
        Assert.Equal(60.0, Figure(vm.PeerMedianEngHrs)!.Value);
        Assert.Equal(100.0, Figure(vm.PeerMedianTotalHrs)!.Value);
    }

    // ── (3) (7) (8) the manager's details say what each figure counts ──
    private static Dictionary<string, string> ManagerTooltips()
    {
        var rows = new List<HistoricalProjectRow>
        {
            Job("1", 10_000, open: new DateTime(2024, 1, 5)), Job("2", 20_000, open: new DateTime(2024, 3, 5)), Job("3", 30_000),
        };
        var vm = new HistoricalAnalyticsViewModel();
        vm.SetRows(rows);
        vm.SetPmSummaryDetail(vm.PmSummaryRows.Single(r => r.Pm == "Ann"));
        return vm.DetailMetrics.Where(m => !m.IsHeader && !m.IsExplanation).ToDictionary(m => m.Label, m => m.Tooltip);
    }

    [Fact]
    public void MonthsToFirstBill_SaysAnInvoiceBeforeTheOpeningMonthIsNotCounted()
    {
        var tip = ManagerTooltips()["Avg Months to First Bill"];
        Assert.Contains("first invoice in or after that month", tip);
        Assert.Contains("dated before the opening month is not counted", tip);
    }

    [Theory]
    [InlineData("Avg Months to First Bill")]
    [InlineData("% Billed Within 6 Months")]
    public void BillingSpeed_SaysHowManyJobsHaveNoOpeningDate(string label)
        => Assert.Contains("1 of these 3 jobs has no opening date in Deltek and is left out of this figure", ManagerTooltips()[label]);

    [Theory]
    [InlineData("Unique Clients")]
    [InlineData("Repeat Clients")]
    [InlineData("Repeat Rate")]
    public void ClientCounts_SayWhichClientTheyUse(string label)
    {
        var tip = ManagerTooltips()[label];
        Assert.Contains("the client on Deltek's project record", tip);
        Assert.Contains("the Clients screen goes by the party last invoiced", tip);
    }

    // ── (9) the own-work grade's text names no line that is not there ──
    [Fact]
    public void OwnWorkGrade_DoesNotSayProjectHealthIsShown()
    {
        var vm = Source("Kor.Operations.App", "PMTools", "HistoricalAnalyticsViewModel.cs");
        Assert.DoesNotContain("Project health is shown", vm);
        Assert.Contains("Project health is not shown or graded here", vm);
    }

    // ── (10) Project Billable % says what it measures and that it is near 100% on almost every job ──
    [Fact]
    public void ProjectBillablePct_SaysItIsNear100OnAlmostEveryJob()
    {
        Assert.True(Kor.Operations.Financials.FinancialMetricDefinitions.TryGet("Hist_BillablePct", out var definition));
        var text = definition.Description;
        Assert.Contains("labor codes 70 (Admin) or 80 (Non-Billable)", text);
        Assert.Contains("at or near 100% on almost every job", text);
        Assert.DoesNotContain("overhead project numbers", text);
    }
}
