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
    /// <summary>Second review 21 Dec (D29/D35): grades built without a readable approved-ID list are not saved. Checks the
    /// decision; that the save asks it was read in code (UpdateEmployeeSummary).</summary>
    [Fact]
    public void Grades_AreNotSaved_WhenTheApprovedIdListCouldNotBeRead()
    {
        var none = new Dictionary<string, string>();
        var vm = new HistoricalAnalyticsViewModel();
        vm.SetIdentityLinks(none, "No earlier Deltek IDs are approved to combine.", null);
        Assert.True(vm.GradesMayBeSaved);
        vm.SetIdentityLinks(none, "could not be read", null, listUnread: true);
        Assert.False(vm.GradesMayBeSaved);
    }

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

    // ── D22 round 2 (row 10464, fin-r2g): the eng-or-drafting choice is made once, by the builder, and the detail reads it
    //    off the row (it used to re-decide from the role text, so a DM row opened under any other label showed eng) ──

    [Fact]
    public void D22_TheDetail_ShowsTheErrorTheRowWasRankedOn_WhateverTheRoleLabel()
    {
        // One drafting manager, drafting estimated 100 and spent 140 (error 40); engineering estimated 100, spent 110.
        var job = PmJob("Dana", 1_000, eng: 110, estEng: 100, draft: 140, estDraft: 100);
        var dm = DmPerformanceService.Build(new[] { job }).Single();
        var vm = new HistoricalAnalyticsViewModel();

        vm.SetPmSummaryDetail(dm, "DM");

        var labels = vm.DetailMetrics.Select(m => m.Label).ToList();
        Assert.True(labels.Contains("Draft Estimate Error"),
            $"a drafting manager's row (ranked on drafting) shows: {string.Join(", ", labels.Where(l => l.Contains("Error", StringComparison.Ordinal)))}");
        Assert.Equal("40% of the hours estimated (40 hrs a job over 1 job)", vm.DetailMetrics.Single(m => m.Label == "Draft Estimate Error").Value);   // P7: the percent that is ranked, the hours beside it
    }

    // ── D22 round 2 (row 10464, fin-r2g): the detail shows the error Estimation Accuracy ranks, beside the signed delta ──

    [Theory]
    [InlineData("Project Manager", "Eng Estimate Error", "25% of the hours estimated (50 hrs a job over 2 jobs)")]
    [InlineData("Drafting Manager", "Draft Estimate Error", "10% of the hours estimated (30 hrs a job over 3 jobs)")]
    public void D22_TheDetail_ShowsTheRankedMeanAbsoluteError_WithItsJobCount(string role, string label, string expected)
    {
        // +50 / -50 on two jobs: the signed mean delta is 0, the ranked error 50 (and 30 over 3 drafting jobs).
        var row = new PmPerformanceSummaryRow
        {
            Pm = "Alice", ProjectCount = 3, AvgEngDelta = 0, MeanAbsEngError = 50, EstimatedEngJobs = 2,
            AvgDraftDelta = 0, MeanAbsDraftError = 30, EstimatedDraftJobs = 3,
            EngErrorPct = 0.25, DraftErrorPct = 0.10,   // P7: what is ranked
            ScoredOnDrafting = role.Contains("Drafting", StringComparison.Ordinal),   // as BuildBy sets it for a DM row
        };
        var vm = new HistoricalAnalyticsViewModel();

        vm.SetPmSummaryDetail(row, role);

        var labels = vm.DetailMetrics.Select(m => m.Label).ToList();
        var error = vm.DetailMetrics.SingleOrDefault(m => m.Label == label);
        Assert.True(error is not null, $"{role}: the detail has no '{label}' (shows: {string.Join(", ", labels)})");
        Assert.Equal(expected, error!.Value);
        // Beside the signed delta it is ranked against, not in place of it.
        var delta = role.Contains("Drafting", StringComparison.Ordinal) ? "Avg Draft Delta" : "Avg Eng Delta";
        Assert.Equal(labels.IndexOf(delta) + 1, labels.IndexOf(label));
        Assert.DoesNotContain("Delta", vm.DetailMetrics.Single(m => m.Label == "Estimation Accuracy").Tooltip, StringComparison.Ordinal);
    }

    // ── D21: billing velocity ───────────────────────────────────────────────────────────────────

    private static readonly DateTime Jan1 = new(2025, 1, 1);

    private static HistoricalProjectRow PmJob(string pm, double fee, (string Period, double Revenue)[]? timeline = null,
        double eng = 10, double estEng = 0, double draft = 0, double estDraft = 0, double ar = 0, double arCurrent = 0, double ar90 = 0) => new()
    {
        Wbs1 = Guid.NewGuid().ToString("N"), Pm = pm, DraftingManager = pm, Status = "C", Fee = fee, OpenDate = Jan1,
        EngHrs = eng, EstEngBudget = estEng, DraftHrs = draft, EstDraftBudget = estDraft, ArTotal = ar, ArCurrent = arCurrent, Ar90Plus = ar90,
        ArOpenDebit = Math.Max(0, arCurrent) + Math.Max(0, ar90), ArAgedDebit = Math.Max(0, ar90),   // one invoice per bucket
        RevenueTimeline = timeline is null ? null : timeline.Select(t => new PeriodRevenue(t.Period, t.Revenue)).ToList(),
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

    /// <summary>Two managers tied above a third. With rows that have nothing billed nobody is ranked and all keep the default
    /// 50, so the old form of this test passed whatever the tie rule did (code review 21 Dec).</summary>
    [Fact]
    public void D22_TiedBilledPerHour_ScoresTheSame_AtTheMidpoint()
    {
        var rows = new List<PmPerformanceSummaryRow>
        {
            new() { Pm = "A", TotalFee = 1_000, TotalFeeBilled = 1_000, TotalEngHrs = 10 },
            new() { Pm = "B", TotalFee = 2_000, TotalFeeBilled = 1_000, TotalEngHrs = 10 },
            new() { Pm = "C", TotalFee = 9_000, TotalFeeBilled = 500, TotalEngHrs = 10 },
        };

        PerformanceScoring.ScorePmDmGroups(rows);

        Assert.Equal(new[] { 75.0, 75.0, 0.0 }, rows.Select(r => r.RevenueEfficiencyScore));   // (1 below + half of 1 tied) of 2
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

    // D22 (Ian 21 Dec, #157839): drafting managers are scored on drafting hours. A DM whose drafting runs over budget
    // is not healthy because the engineering on the same job was on budget, and the DM's estimation accuracy ranks the
    // drafting delta. The PM view stays on engineering hours.
    [Fact]
    public void D22_DraftingManagers_AreScoredOnDraftingHours()
    {
        // A: engineering on budget, drafting 2x over. B: engineering 2x over, drafting 10% over (within budget).
        var a = PmJob("A", 1_000, eng: 110, estEng: 100, draft: 200, estDraft: 100);
        var b = PmJob("B", 1_000, eng: 200, estEng: 100, draft: 110, estDraft: 100);

        var dm = DmPerformanceService.Build(new[] { a, b }).ToDictionary(r => r.Pm);
        var pm = PmPerformanceService.Build(new[] { a, b }).ToDictionary(r => r.Pm);

        Assert.Equal(0.0, dm["A"].DeliveryHealthScore, 6);     // drafting over budget
        Assert.Equal(100.0, dm["B"].DeliveryHealthScore, 6);
        Assert.True(dm["B"].EstimationAccuracyScore > dm["A"].EstimationAccuracyScore, "DM estimation ranks the drafting delta");
        Assert.Equal(100.0, pm["A"].DeliveryHealthScore, 6);   // the PM view is unchanged: engineering hours
        Assert.Equal(0.0, pm["B"].DeliveryHealthScore, 6);
    }

    // D22 round 2 (row 10464): estimation ranks the mean ABSOLUTE per-job error. A: +50 and -50 hours (signed mean 0,
    // it used to be unranked as if perfect). B: both jobs exact (it used to be unranked too). C: 10 under on both.
    [Fact]
    public void D22_OppositeJobErrorsDoNotCancel_AndAPerfectEstimateRanksBest()
    {
        var rows = PmPerformanceService.Build(new[]
        {
            PmJob("A", 1_000, eng: 50, estEng: 100), PmJob("A", 1_000, eng: 150, estEng: 100),
            PmJob("B", 1_000, eng: 100, estEng: 100), PmJob("B", 1_000, eng: 100, estEng: 100),
            PmJob("C", 1_000, eng: 90, estEng: 100), PmJob("C", 1_000, eng: 90, estEng: 100),
            PmJob("D", 1_000, eng: 90, estEng: 0),   // no estimate: not ranked
        }).ToDictionary(r => r.Pm);

        Assert.Equal(50.0, rows["A"].MeanAbsEngError, 6);
        Assert.Equal(2, rows["A"].EstimatedEngJobs);
        Assert.Equal(0, rows["D"].EstimatedEngJobs);
        Assert.Equal(100.0, rows["B"].EstimationAccuracyScore, 6);
        Assert.Equal(50.0, rows["C"].EstimationAccuracyScore, 6);
        Assert.Equal(0.0, rows["A"].EstimationAccuracyScore, 6);
        Assert.Equal(50.0, rows["D"].EstimationAccuracyScore, 6);

        // Drafting managers: the same rule on drafting hours.
        var dm = DmPerformanceService.Build(new[]
        {
            PmJob("E", 1_000, draft: 40, estDraft: 50), PmJob("E", 1_000, draft: 60, estDraft: 50),
            PmJob("F", 1_000, draft: 50, estDraft: 50),
        }).ToDictionary(r => r.Pm);
        Assert.Equal(10.0, dm["E"].MeanAbsDraftError, 6);
        Assert.Equal(100.0, dm["F"].EstimationAccuracyScore, 6);
        Assert.Equal(0.0, dm["E"].EstimationAccuracyScore, 6);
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

    // ── D24: estimate accuracy is actual against the estimate; an empty sample is not 0% ───────────

    private static HistoricalProjectRow Closed(string wbs1, double estimate, double actual) => new()
    {
        Wbs1 = wbs1, Name = wbs1, Status = "C", OpenDate = Jan1, Fee = 10_000, EngHrs = actual, EstEngBudget = estimate,
    };

    [Fact]
    public void D24_TypicalError_IsActualAgainstTheEstimate_AndTheTextSaysSo()
    {
        var vm = new HistoricalAnalyticsViewModel();
        vm.SetRows(new List<HistoricalProjectRow> { Closed("25001", estimate: 100, actual: 60) });

        Assert.Equal(1.0, vm.BudgetAccuracyPct);           // 60 is within 50%-150% of the estimate
        Assert.Equal(0.40, vm.MedianAbsError!.Value, 6);          // 40% OF THE ESTIMATE
        Assert.Equal(1, vm.BudgetAccuracySample);

        var xaml = Source("Kor.Operations.App", "PMTools", "HistoricalAnalyticsWindow.xaml");
        var help = Source("Kor.Operations.App", "PMTools", "HistoricalAnalyticsHelpWindow.xaml");
        foreach (var text in new[] { xaml, help })
        {
            Assert.DoesNotContain("within ±50% of actual", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("estimates differ from actual hours", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("estimates are off by", text, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void D24_NoComparableJob_IsUnavailable_NotZeroPercent()
    {
        var vm = new HistoricalAnalyticsViewModel();
        vm.SetRows(new List<HistoricalProjectRow> { Closed("25001", estimate: 0, actual: 60) });

        Assert.Null(vm.BudgetAccuracyPct);
        Assert.Equal(0, vm.BudgetAccuracySample);
    }

    // ── D25: losses stay in the net median, unknowns are counted, the median says its sample ──────

    private static HistoricalProjectRow Typed(string wbs1, string type, double fee, double eng, double sub = 0, DateTime? open = null) => new()
    {
        Wbs1 = wbs1, Name = wbs1, Status = "C", OpenDate = open, Fee = fee, EngHrs = eng, SubCost = sub, ConstructionType = type,
    };

    [Fact]
    public void D25_ALossMakingJob_StaysInTheNetFeePerHourMedian()
    {
        var vm = new HistoricalAnalyticsViewModel();
        vm.SetRows(new List<HistoricalProjectRow>
        {
            Typed("1", "Concrete", fee: 10_000, eng: 100, open: Jan1),               // net 100/h
            Typed("2", "Concrete", fee: 20_000, eng: 100, open: Jan1),               // net 200/h
            Typed("3", "Concrete", fee: 10_000, eng: 100, sub: 15_000, open: Jan1),  // net -50/h: a loss
        });

        Assert.Equal(100.0, vm.AvgNetFeePerHr, 6);   // median of -50, 100, 200 (was 150: the loss was dropped)
        Assert.Equal(3, vm.FeePerHrSample);           // the fee/hr median says how many jobs it is the median of
    }

    [Fact]
    public void D25_JobsWithNoTypeOrNoYear_AreCounted_NotSilentlyLeftOut()
    {
        var vm = new HistoricalAnalyticsViewModel();
        vm.SetRows(new List<HistoricalProjectRow>
        {
            Typed("1", "Concrete", fee: 10_000, eng: 100, open: Jan1),
            Typed("2", "",         fee: 10_000, eng: 100, open: Jan1),
            Typed("3", "Wood",     fee: 10_000, eng: 100, open: null),
        });

        Assert.Equal(3, vm.ConstructionTypeRows.Sum(r => r.ProjectCount));          // every shown job is in a type row
        Assert.Contains(vm.ConstructionTypeRows, r => r.ConstructionType == "(No type)");

        vm.ViewMode = "YoY Trend";
        Assert.Equal(2, vm.YearTrendRows.Sum(r => r.ProjectCount));
        Assert.Contains("1 of the projects shown has no open date", vm.FilterCountText);                    // and the third is accounted for
    }

    // ── D26: the filter bar says its default, and "Year before" is the calendar year before ───────

    private static HistoricalAnalyticsViewModel YearsLoaded(params int[] years)
    {
        var vm = new HistoricalAnalyticsViewModel();
        vm.SetRows(years.Select((y, i) => Typed($"{y}{i}", "Concrete", fee: 10_000, eng: 100, open: new DateTime(y, 3, 1))).ToList());
        return vm;
    }

    [Fact]
    public void D26_YearBefore_IsTheCalendarYearBeforeTheLatest_EvenWithAGap()
    {
        var vm = YearsLoaded(2026, 2023);
        vm.ApplyQuickPick("lastyear");
        Assert.Contains("Year: 2025", vm.ActiveFilterChips.Select(c => c.Text));   // was 2023, the next year on record
        Assert.Empty(vm.Rows);
    }

    [Fact]
    public void D26_TheDefaultDataFilter_IsSaid_AfterClearAll()
    {
        var vm = YearsLoaded(2026, 2025);
        vm.ApplyQuickPick("closed");
        vm.ClearAllFilters();
        Assert.Contains("hours and a fee", vm.DefaultFilterNote);
        vm.ApplyQuickPick("everything");
        Assert.Equal("", vm.DefaultFilterNote);
    }

    // ── D27: the AI context gives the typical error as a share, and says whose fee/hr distribution it is ─

    [Fact]
    public void D27_AiContext_TypicalErrorIsAPercentOfEstimate_AndTheCohortIsNamed()
    {
        var vm = new HistoricalAnalyticsViewModel();
        vm.SetRows(new List<HistoricalProjectRow> { Closed("25001", estimate: 100, actual: 75) });

        var projects = AnalyticsAiService.BuildContext(vm);
        Assert.Contains($"{0.25:P0} of estimate", projects);
        Assert.DoesNotContain("0 hrs", projects);
        Assert.Contains("Fee/Hr Distribution (projects", projects);

        vm.ViewMode = HistoricalAnalyticsViewModel.PerformanceSummaryView;
        var people = AnalyticsAiService.BuildContext(vm);
        Assert.Contains("Fee/Hr Distribution (people", people);
    }

    // ── D36 (second half): a saved-quarter read that fails or cannot run says so in the detail ──────

    [Fact]
    public async System.Threading.Tasks.Task D36_ASnapshotReadThatCannotRun_SaysSo_InsteadOfDroppingTheTrend()
    {
        // In the test host there is no KorTransmittals connection (AppServices not configured or empty), which is the
        // path a failed or impossible read takes in the app.
        var vm = new HistoricalAnalyticsViewModel();
        await vm.SetEmployeeSummaryDetail(new EmployeeSummaryRow { EmployeeId = "E1", EmployeeName = "Alice" });

        var trend = vm.DetailMetrics.SingleOrDefault(m => m.Label == "Saved quarterly grades");
        Assert.NotNull(trend);
        Assert.Contains("not", trend!.Value, StringComparison.OrdinalIgnoreCase);
    }

    // ── D39: the score's working shows its real inputs, weights and the index floor ─────────────

    [Fact]
    public async System.Threading.Tasks.Task D39_TheEquationUsesTheUnroundedParts_AndTheWeightsAreStated()
    {
        var vm = new HistoricalAnalyticsViewModel();
        await vm.SetEmployeeSummaryDetail(new EmployeeSummaryRow
        {
            EmployeeId = "E1", EmployeeName = "Alice", GradeRole = "Engineering", HasGrade = true,
            BillableRateScore = 100.49, EfficiencyScore = 100.51,
        });

        var how = vm.DetailMetrics.Single(m => m.Label == "How the Score Is Made");
        var raw = PerformanceScoring.UnclampedFromParts(100.49, 100.51);                  // 76.004
        Assert.Contains(raw.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture), how.Value);
        Assert.Contains("100.5", how.Value);                                              // 100.49 and 100.51 are not shown as 100 and 101
        Assert.DoesNotContain("about 1 point", how.Tooltip);
        Assert.Contains("0.8 point", how.Tooltip);
        Assert.Contains("1.2 points", how.Tooltip);
        // The points, not the 40 and 60 shares, in the equation and the legend too (the spread, 24 Dec).
        Assert.StartsWith("75 + 0.8×(", how.Value, StringComparison.Ordinal);
        Assert.Contains("+ 1.2×(", how.Value, StringComparison.Ordinal);
        Assert.Contains($"75 + {0.8:0.0} × (% above", vm.GradeLegendMeasures, StringComparison.Ordinal);
        Assert.Contains($"{1.2:0.0} × (% above", vm.GradeLegendMeasures, StringComparison.Ordinal);
    }

    [Fact]
    public void D39_TheWorkingLine_NamesTheFloorTheValueEstimateUses()
    {
        var src = Source("Kor.Operations.App", "PMTools", "HistoricalAnalyticsViewModel.cs");
        Assert.Contains("ContributionModel.IndexFloor", src);
        var fit = Source("Kor.Operations.Business", "Analytics", "ContributionModel.cs");
        Assert.Contains("Math.Clamp(EmployeePerformanceService.ProjectIndex(t.P, bandMedians)!.Value, IndexFloor,", fit);
    }

    // ── D103: no production hours is a dash, not 0% / 0% ────────────────────────────────────────

    [Fact]
    public void D103_ATypeWithFeesButNoProductionHours_ShowsADashForTheSplit()
    {
        var vm = new HistoricalAnalyticsViewModel();
        vm.ApplyQuickPick("everything");
        vm.SetRows(new List<HistoricalProjectRow> { Typed("1", "Steel", fee: 10_000, eng: 0, open: Jan1) });
        vm.ApplyQuickPick("everything");

        vm.SetConstructionTypeDetail(vm.ConstructionTypeRows.Single(r => r.ConstructionType == "Steel"));

        var split = vm.DetailMetrics.Single(m => m.Label == "Eng / Draft Split");
        Assert.StartsWith("—", split.Value);
        Assert.Equal("— (no production hours)", HistoricalAnalyticsViewModel.SplitText(0, 0));
        Assert.Equal($"{0.6:P0} / {0.4:P0}", HistoricalAnalyticsViewModel.SplitText(0.6, 0.4));
    }

    [Fact]
    public void D103_GridCells_ForAGroupWithNoProductionHours_AreADash_InEveryGrid()
    {
        // Round 2: the detail line was fixed by W2; the grid CELLS (fee band, type, year) still showed 0% and 0%.
        var vm = new HistoricalAnalyticsViewModel();
        vm.ApplyQuickPick("everything");
        vm.SetRows(new List<HistoricalProjectRow>
        {
            Typed("1", "Steel", fee: 10_000, eng: 0, open: new DateTime(2024, 3, 1)),
            Typed("2", "Concrete", fee: 2_000_000, eng: 100, open: new DateTime(2025, 3, 1)),
        });
        vm.ApplyQuickPick("everything");

        var steel = vm.ConstructionTypeRows.Single(r => r.ConstructionType == "Steel");
        var concrete = vm.ConstructionTypeRows.Single(r => r.ConstructionType == "Concrete");
        Assert.False(steel.HasProduction);
        Assert.Null(steel.EngPctCell);
        Assert.Null(steel.DraftPctCell);
        Assert.True(concrete.HasProduction);
        Assert.Equal(concrete.WeightedEngPct, concrete.EngPctCell);

        var year2024 = vm.YearTrendRows.Single(r => r.Year == 2024);
        Assert.False(year2024.HasProduction);
        Assert.Null(year2024.EngPctCell);
        Assert.Equal(vm.YearTrendRows.Single(r => r.Year == 2025).WeightedDraftPct, vm.YearTrendRows.Single(r => r.Year == 2025).DraftPctCell);

        Assert.Contains(vm.FeeBandRows, r => r.ProjectCount > 0 && !r.HasProduction && r.EngPctCell is null && r.DraftPctCell is null);
        Assert.Contains(vm.FeeBandRows, r => r.HasProduction && r.EngPctCell == r.WeightedEngPct);

        // The three grids show the cell values with a dash for none, and sort on the share itself.
        var xaml = Source("Kor.Operations.App", "PMTools", "HistoricalAnalyticsWindow.xaml");
        Assert.DoesNotMatch(new Regex(@"Binding=""\{Binding Weighted(Eng|Draft)Pct\b"), xaml);
        Assert.Equal(3, Regex.Matches(xaml, @"Binding=""\{Binding EngPctCell, StringFormat='\\\{0:P0\\\}', TargetNullValue='—'\}"" SortMemberPath=""WeightedEngPct""").Count);
        Assert.Equal(3, Regex.Matches(xaml, @"Binding=""\{Binding DraftPctCell, StringFormat='\\\{0:P0\\\}', TargetNullValue='—'\}"" SortMemberPath=""WeightedDraftPct""").Count);
    }

    // ── D23 (round 2): the MCP tool and /ask prompt describe the AR and delivery parts as PmPerformanceService computes ─

    [Fact]
    public void D23_ToolAndPromptText_DescribeTheScoreAsTheServiceComputesIt()
    {
        var pmTool = Source("Kor.Operations.Mcp", "Tools", "PmPerformanceTool.cs");
        var dmTool = Source("Kor.Operations.Mcp", "Tools", "DmPerformanceTool.cs");
        var ask = Source("Kor.Operations.Mcp", "Ai", "AskService.cs");
        foreach (var text in new[] { pmTool, dmTool, ask })
        {
            Assert.DoesNotMatch(new Regex(@"Ar90Plus ?/ ?ArTotal"), text);   // D23: aged debit over open debit
            Assert.DoesNotMatch(new Regex(@"% of projects (NOT|not) over budget"), text);   // D22: budgeted jobs only
            Assert.DoesNotContain("not over it", text);                    // the 1.35 factor is said
            Assert.DoesNotMatch(new Regex(@"\|Avg(Eng|Draft)Delta\|"), text);   // D22 round 2: the mean ABSOLUTE error is ranked
            Assert.Contains("debit over 90 days old / open debit", text);
            Assert.Contains("counted from the due date where there is one, else the invoice date", text);   // 3-21 (third review); after the formula, not inside it (review 6818)
        }
        Assert.Contains("over-budget factor {Kor.Operations.Financials.AnalyticsThresholds.OverBudgetFactor", pmTool);
        Assert.Contains("over-budget factor {Kor.Operations.Financials.AnalyticsThresholds.OverBudgetFactor", dmTool);
        Assert.Contains("inverted percentile of engErrorPct", pmTool);   // P7
        Assert.Contains("inverted percentile of draftErrorPct", dmTool);
        Assert.Contains("no budgeted job = 50", pmTool);
        Assert.Contains("no budgeted project = 50", ask);
        // A const prompt cannot read the constant, so it says the number: this fails if the constant moves without it.
        Assert.Equal(1.35, Kor.Operations.Financials.AnalyticsThresholds.OverBudgetFactor);
        Assert.Contains("EstEngBudget * OverBudgetFactor, 1.35 today", ask);
        // be5d58ad: drafting managers are scored on drafting hours, so their line no longer says "same definitions".
        Assert.DoesNotContain("component definitions as PM Performance", ask);
        Assert.Contains("ranks draftErrorPct", ask);
        Assert.Contains("percentile rank of engErrorPct", ask);
    }

    // ── D105: Help names every view and puts no number on them ──────────────────────────────────

    [Fact]
    public void D105_HelpDescribesEveryViewCard_AndCountsNone()
    {
        var help = Source("Kor.Operations.App", "PMTools", "HistoricalAnalyticsHelpWindow.xaml");
        var start = help.IndexOf("<!-- VIEW MODES -->", StringComparison.Ordinal);
        Assert.True(start >= 0);
        var section = help[start..];

        Assert.DoesNotMatch(new Regex(@"THE (TWO|THREE|FOUR|FIVE|SIX|SEVEN|EIGHT|\d+) VIEW", RegexOptions.IgnoreCase), help);
        var vm = new HistoricalAnalyticsViewModel();
        foreach (var card in vm.ViewCards)
            Assert.Contains($"<Run FontWeight=\"SemiBold\">{card.Name}</Run>", section);
    }

    // ── D96 (round 2): Help gives the peer match PeerBudgetEstimator runs, and the formula as the default ───

    [Fact]
    public void D96_HelpGivesThePeerFeeBandTheEstimatorUses_AndTheFormulaAsDefault()
    {
        var help = Source("Kor.Operations.App", "PMTools", "HistoricalAnalyticsHelpWindow.xaml");
        var estimator = Source("Kor.Operations.App", "Shared", "PeerBudgetEstimator.cs");
        Assert.Contains("new[] { 0.15m, 0.30m }", estimator);   // the bands the help names below (decimal since row 10574: a fee exactly on a limit is inside it)
        Assert.Contains(".Take(8)", estimator);

        Assert.DoesNotContain("±50%", help);   // the estimator never used ±50%
        Assert.Contains("±15%", help);
        Assert.Contains("±30%", help);
        Assert.Contains("8 closest", help);
        // D18 (Ian 21 Dec): the target-rate formula is the default; peers only in peer mode.
        Assert.DoesNotContain("primary method", help);
        Assert.DoesNotContain("last resort", help);
    }

    // ── D97: the live readouts' minimum-sample check fails on an empty cohort ─────────────────────

    [Fact]
    public void D97_AnEmptyCohort_FailsTheLiveReadout_ANonEmptyOnePasses()
    {
        var ex = Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => LiveReport.RequireSample("graded people", 0, 2));
        Assert.Contains("graded people: 0", ex.Message);
        LiveReport.RequireSample("graded people", 2, 2);
    }

    [Fact]
    public void D97_EveryLiveReadout_HasASampleCheck_AndIsMarkedAReport()
    {
        var src = Source("Kor.Operations.App", "Kor.Transmittals.App.Tests", "PMTools", "HistoricalEmployeeSummaryLiveTests.cs");
        // Round 2 (D97): every live fact is a [LiveFinancialsFact], reported skipped without the variable.
        Assert.DoesNotContain("[Fact]", src);
        var facts = Regex.Matches(src, @"\[LiveFinancialsFact(\([^)]*\))?\]\s*(\[Trait\(""Kind"", ""Report""\)\][^\n]*\n\s*)?public async System\.Threading\.Tasks\.Task (\w+)\(\)");
        Assert.Equal(13, facts.Count);
        var reports = facts.Where(m => m.Groups[2].Success).Select(m => m.Groups[3].Value).ToList();
        Assert.Equal(10, reports.Count);
        foreach (var name in reports)
        {
            var body = Method(src, $"public async System.Threading.Tasks.Task {name}()");
            Assert.Contains("LiveReport.RequireSample(", body);
        }
    }

    [Fact]
    public void D23_NoOpenAR_IsMarkedAsNoExposure()
    {
        var a = PmPerformanceService.Build(new[] { PmJob("A", 1_000) }).Single();
        Assert.False(a.HasArExposure);
    }
}
