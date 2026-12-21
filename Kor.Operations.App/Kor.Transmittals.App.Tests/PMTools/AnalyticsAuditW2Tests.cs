#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Kor.Operations.App.Tests;
using Kor.Operations.PMTools;
using Xunit;

namespace Kor.Operations.App.Tests.PMTools;

/// <summary>
/// Codex Financials audit (20 Dec), worker fin-w2: Analytics &amp; Insights findings fixed on branch fin-audit-w2.
/// COVERS: the view model's project cost (D19), and the source text of the SQL that reads cost rates (D19).
/// DOES NOT COVER: the SQL run against Deltek (no fake for the ODBC services), the XAML bindings, or the window.
/// A same-class fault it would NOT catch: a rate read for every ID but keyed under a different ID than the hours.
/// </summary>
public sealed class AnalyticsAuditW2Tests
{
    private static string Source(params string[] parts)
        => File.ReadAllText(Path.Combine(new[] { XamlStaticResourceOrderTests.GetRepoRoot() }.Concat(parts).ToArray()));

    /// <summary>The text of one method: from its signature to the next "public " member at the same indent.</summary>
    private static string Method(string source, string signature)
    {
        var start = source.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, $"{signature} not found");
        var next = source.IndexOf("\n    public ", start + signature.Length, StringComparison.Ordinal);
        return next < 0 ? source[start..] : source[start..next];
    }

    // ── D19: a former employee's hours cost nothing ─────────────────────────────────────────────

    [Fact]
    public void D19_CostRatesAreReadForEveryId_NotOnlyCurrentStaff()
    {
        var src = Source("Kor.Operations.Business", "Analytics", "EmployeeAnalyticsService.cs");
        var sql = Method(src, "public List<EmployeeRate> LoadEmployeeRatesSync");

        // The hours query reads every ID's time (D30); the rates must cover the same IDs, or a leaver's hours cost 0.
        Assert.DoesNotMatch(new Regex(@"WHERE\s+UPPER\(COALESCE\(ec\.Status", RegexOptions.IgnoreCase), sql);
        // One rate row per ID, so two company rows cannot give an ID two rates.
        Assert.Matches(new Regex(@"GROUP BY\s+e\.Employee", RegexOptions.IgnoreCase), sql);
    }

    private static HistoricalProjectRow Job(string wbs1) => new()
    {
        Wbs1 = wbs1, Name = wbs1, Status = "C", OpenDate = new DateTime(2025, 3, 1), Fee = 10_000, EngHrs = 100, FeeBilled = 10_000,
    };

    private static EmployeeProjectHours Hours(string emp, string wbs1, double billable) => new()
    {
        EmployeeId = emp, SourceEmployeeId = emp, EmployeeName = emp, Wbs1 = wbs1, EngHrs = billable, BillableHrs = billable, TotalHrs = billable,
    };

    [Fact]
    public void D19_HoursWithNoCostRate_AreCountedAndFlagged_NotSilentlyCostedAtZero()
    {
        var vm = new HistoricalAnalyticsViewModel();
        vm.SetEmployeeHours(new List<EmployeeProjectHours> { Hours("E1", "25001", 100), Hours("LEAVER", "25001", 40) });
        vm.SetEmployeeRates(new List<EmployeeRate> { new() { EmployeeId = "E1", CostRate = 50, EffectiveCostRate = 50 } });
        vm.SetRows(new List<HistoricalProjectRow> { Job("25001") });

        var row = vm.Rows.Single(r => r.Wbs1 == "25001");
        Assert.Equal(5_000, row.TotalCost, 3);
        Assert.Equal(40, row.UnratedHrs, 3);
        Assert.True(row.IsCostIncomplete);
    }

    [Fact]
    public void D19_AFormerEmployeeWithARate_IsCosted()
    {
        var vm = new HistoricalAnalyticsViewModel();
        vm.SetEmployeeHours(new List<EmployeeProjectHours> { Hours("LEAVER", "25001", 100) });
        vm.SetEmployeeRates(new List<EmployeeRate> { new() { EmployeeId = "LEAVER", CostRate = 50, EffectiveCostRate = 50 } });
        vm.SetRows(new List<HistoricalProjectRow> { Job("25001") });

        var row = vm.Rows.Single(r => r.Wbs1 == "25001");
        Assert.Equal(5_000, row.TotalCost, 3);
        Assert.False(row.IsCostIncomplete);
    }

    // ── D20: the PM / DM detail's % Billed left out issued-but-unposted invoices the grid counts ──

    [Theory]
    [InlineData("PM")]
    [InlineData("DM")]
    public void D20_DetailPercentBilled_MatchesTheGrid_WithUnpostedInvoices(string role)
    {
        var row = new PmPerformanceSummaryRow { Pm = "Alice", ProjectCount = 1, TotalFee = 100, TotalFeeBilled = 40, TotalUnpostedFeeBilled = 20 };
        var vm = new HistoricalAnalyticsViewModel();

        vm.SetPmSummaryDetail(row, role);

        var billed = vm.DetailMetrics.Single(m => m.Label == "% Billed");
        Assert.Equal(row.WeightedPctBilledWithUnposted.ToString("P0"), billed.Value);   // the grid's "Billed" column (60%)
    }

    // ── D21: billing velocity ───────────────────────────────────────────────────────────────────

    private static readonly DateTime Jan1 = new(2025, 1, 1);

    private static HistoricalProjectRow PmJob(string pm, double fee, (string Period, double Revenue)[]? timeline = null,
        double eng = 10, double estEng = 0, double draft = 0, double estDraft = 0, double ar = 0, double arCurrent = 0, double ar90 = 0) => new()
    {
        Wbs1 = Guid.NewGuid().ToString("N"), Pm = pm, DraftingManager = pm, Status = "C", Fee = fee, OpenDate = Jan1,
        EngHrs = eng, EstEngBudget = estEng, DraftHrs = draft, EstDraftBudget = estDraft, ArTotal = ar, ArCurrent = arCurrent, Ar90Plus = ar90,
        RevenueTimeline = timeline is null ? null : timeline.Select(t => new PeriodRevenue(t.Period, t.Revenue, t.Revenue)).ToList(),
    };

    [Fact]
    public void D21_SixMonthsIsSixMonths_CreditsNet_AndAnUnbilledJobsFeeCounts()
    {
        var rows = PmPerformanceService.Build(new[]
        {
            PmJob("A", 100, new[] { ("202501", 50.0), ("202502", -10.0), ("202507", 60.0) }),   // July is month 7: outside
            PmJob("A", 100),                                                                     // nothing billed yet
        });

        var a = rows.Single();
        Assert.Equal(0.20, a.PctBilledWithin6Months, 6);     // (50 - 10) of 200
        Assert.Equal(0.0, a.AvgMonthsToFirstBill);           // billed in the opening month: 0 months, not "none"
    }

    [Fact]
    public void D21_NoBillAtAll_IsNotZeroMonths()
    {
        var rows = PmPerformanceService.Build(new[] { PmJob("A", 100) });
        Assert.Null(rows.Single().AvgMonthsToFirstBill);
    }

    // ── D22: PM / DM score parts ────────────────────────────────────────────────────────────────

    [Fact]
    public void D22_TiedFeePerHour_ScoresTheSame_AtTheMidpoint()
    {
        var rows = new List<PmPerformanceSummaryRow>
        {
            new() { Pm = "A", TotalFee = 1_000, TotalEngHrs = 10 },
            new() { Pm = "B", TotalFee = 1_000, TotalEngHrs = 10 },
        };

        PerformanceScoring.ScorePmDmGroups(rows);

        Assert.Equal(50.0, rows[0].RevenueEfficiencyScore, 6);
        Assert.Equal(50.0, rows[1].RevenueEfficiencyScore, 6);
    }

    [Fact]
    public void D22_ADraftOnlyJob_CountsInTheDraftingDelta()
    {
        var draftOnly = PmJob("A", 1_000, eng: 0, estEng: 0, draft: 80, estDraft: 50);

        var a = PmPerformanceService.Build(new[] { draftOnly }).Single();

        Assert.Equal(-30.0, a.AvgDraftDelta, 6);
    }

    [Fact]
    public void D22_AnUnbudgetedJob_IsNotCountedHealthy()
    {
        var over = PmJob("A", 1_000, eng: 200, estEng: 100);
        var unbudgeted = PmJob("A", 0, eng: 500, estEng: 0);

        var a = PmPerformanceService.Build(new[] { over, unbudgeted }).Single();

        Assert.Equal(0.0, a.DeliveryHealthScore, 6);   // 0 of 1 budgeted job within budget (was 1 of 2 = 50)
    }

    // ── D23: AR management stays within 0-100 and credits do not hide an aged debt ──────────────

    [Fact]
    public void D23_AnAgedCredit_DoesNotPushTheScoreAbove100()
    {
        var job = PmJob("A", 1_000, ar: 100, arCurrent: 200, ar90: -100);

        var a = PmPerformanceService.Build(new[] { job }).Single();

        Assert.InRange(a.ArManagementScore, 0, 100);
        Assert.Equal(100.0, a.ArManagementScore, 6);
    }

    [Fact]
    public void D23_NetCreditAR_WithAnAgedDebt_IsNotAnAutomatic100()
    {
        var credit = PmJob("A", 1_000, ar: -80, arCurrent: -80);
        var aged = PmJob("A", 1_000, ar: 30, ar90: 30);

        var a = PmPerformanceService.Build(new[] { credit, aged }).Single();

        Assert.Equal(0.0, a.ArManagementScore, 6);     // the only debt is 90+ days old
        Assert.True(a.HasArExposure);
    }

    [Fact]
    public void D23_NoOpenAR_IsMarkedAsNoExposure()
    {
        var a = PmPerformanceService.Build(new[] { PmJob("A", 1_000) }).Single();
        Assert.False(a.HasArExposure);
    }
}
