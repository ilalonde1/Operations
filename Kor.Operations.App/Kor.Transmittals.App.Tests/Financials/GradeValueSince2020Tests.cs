#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Kor.Operations.Mcp.Tests.Analytics;
using Kor.Operations.PMTools;
using Xunit;

namespace Kor.Operations.App.Tests.Financials;

/// <summary>
/// The grading rule of 23 Dec 2026 (Ian, "switch", #160720): the value of work is fitted on every job since 2020, a job's weight halving
/// for every 24 months of its age; billable time, the role and the 500 hours stay on 24 months.
/// COMPARES, on made-up jobs: the weight at an age, what counts as the age, that only the value moves, who gets no grade, the
/// earlier-ID link in the dated hours, the numbers of one worked case, the rule's number and words, and that the window grades nobody
/// until the dated hours are in. DOES NOT COMPARE: the Deltek reads (LiveGradingMethodStudy and the Deltek proof do, live). A same-class
/// fault it would NOT catch: dated hours that start later than 2020, or that leave people out.
/// </summary>
public sealed class GradeValueSince2020Tests
{
    // One fee band whose typical rate is 100 an hour: AVG bills 100, GOOD 200, POOR 50.
    private static HistoricalProjectRow Job(string wbs1, double perHour, double hours = 1000)
        => new() { Wbs1 = wbs1, Name = "Job " + wbs1, Fee = 200_000, FeeBilled = perHour * hours, EngHrs = hours, Status = "A" };

    private static double OnAJob(string wbs1, double hours) => wbs1.StartsWith("99", StringComparison.Ordinal) ? 0 : hours;

    private static EmployeeProjectHours Recent(string id, string wbs1, double recent, double ever, string? source = null) => new()
    {
        EmployeeId = id, SourceEmployeeId = source ?? id, EmployeeName = "Person " + id, Wbs1 = wbs1, TotalHrs = ever, RecentTotalHrs = recent,
        EngHrs = OnAJob(wbs1, ever), BillableHrs = OnAJob(wbs1, ever), RecentEngHrs = OnAJob(wbs1, recent), RecentBillableHrs = OnAJob(wbs1, recent),
    };

    private static readonly IReadOnlyList<HistoricalProjectRow> Jobs = new[] { Job("AVG", 100), Job("GOOD", 200, 750), Job("POOR", 50, 1500), Job("AVG2", 100) };

    private static Dictionary<string, ContributionEstimate> Fit(params QuarterlyEmployeeHours[] dated)
        => ContributionModel.Fit(Jobs.ToDictionary(j => j.Wbs1), dated, new Dictionary<string, string>(), EmployeePerformanceService.BandMedians(Jobs));

    private static readonly QuarterlyEmployeeHours Now = Dated.Row("Z", "AVG", 2026, 4, 1000);

    /// <summary>One person alone on one job: the estimate is ln(index) x w / (w + 8), so it reads the job's weight back.</summary>
    private static double WeightOf(ContributionEstimate e, double index) { var b = Math.Log(e.Effect) / Math.Log(index); return 8 * b / (1 - b); }

    [Theory]
    [InlineData(2026, 4, 1.0)]
    [InlineData(2024, 4, 0.5)]    // 24 months old: half
    [InlineData(2022, 4, 0.25)]   // 48 months old: a quarter
    [InlineData(2025, 4, 0.7071)]
    public void AJobsWeight_HalvesForEvery24MonthsOfItsAge(int year, int quarter, double share)
    {
        var fit = Fit(Now, Dated.Row("A", "GOOD", year, quarter, 750));
        Assert.Equal(0.75 * share, WeightOf(fit["A"], 2.0), 4);   // 750 of the 1,000 hours that weigh in full
        Assert.Equal((1.0, 1), (fit["A"].Exposure, fit["A"].Projects));   // the evidence is not shrunk by age
    }

    [Fact]
    public void AJobsAge_IsThatOfItsTeamsHours_AndACorrectionHasNone()
    {
        // 300 h now by A and 300 h of 24 months ago by B: the job is 12 months old for both of them.
        var fit = Fit(Now, Dated.Row("A", "GOOD", 2026, 4, 300), Dated.Row("B", "GOOD", 2024, 4, 300), Dated.Row("B", "GOOD", 2020, 1, -0.5), Dated.Row("B", "GOOD", 2026, 4, 0.5));
        Assert.Equal(fit["A"].Effect, fit["B"].Effect, 9);
        // Two people at half each: b = ln2 x w / (w + 16), summed over the two. Age (300 x 24 + 0.5 x 0) / 600.5 months.
        var w = 0.6 * Math.Pow(0.5, 300 * 24 / 600.5 / 24);
        Assert.Equal(Math.Log(2) * w / 2 / (w / 2 + 8), Math.Log(fit["A"].Effect), 9);
    }

    [Fact]
    public void OnlyTheValueMoves_BillableTimeTheRoleAndTheHoursDoNot()
    {
        var hours = new[] { Recent("A", "AVG", 600, 1350), Recent("A", "99999-00", 200, 900), Recent("B", "AVG2", 600, 600) };
        EmployeeSummaryRow A(params QuarterlyEmployeeHours[] old)
            => EmployeePerformanceService.Build(Jobs, hours, Dated.From(hours).Concat(old).ToList(), Array.Empty<string>()).Single(r => r.EmployeeId == "A");
        var (without, with) = (A(), A(Dated.Row("A", "GOOD", 2023, 1, 750)));
        Assert.True(with.ValueIndex > without.ValueIndex);
        Assert.Equal(1.0, without.ValueIndex, 9);
        Assert.Equal((without.BillablePct, without.GradeRole, without.TotalEngHrs, without.RawValueIndex, without.Working.Count), (with.BillablePct, with.GradeRole, with.TotalEngHrs, with.RawValueIndex, with.Working.Count));
        Assert.Equal(0.75, with.BillablePct, 9);
        Assert.Equal(600, with.TotalEngHrs, 9);
    }

    [Fact]
    public void WorkOnlyBeforeTheLast24Months_IsMeasuredButNotGraded()
    {
        var hours = new[] { Recent("OLD", "GOOD", 0, 750), Recent("THIN", "GOOD", 400, 1000), Recent("A", "AVG", 600, 600), Recent("B", "AVG2", 600, 600) };
        var rows = EmployeePerformanceService.Build(Jobs, hours, Dated.From(hours).Append(Dated.Row("OLD", "GOOD", 2023, 1, 750)).Append(Dated.Row("THIN", "GOOD", 2023, 1, 600)).ToList(), Array.Empty<string>())
            .ToDictionary(r => r.EmployeeId);
        Assert.False(rows["OLD"].HasGrade);
        Assert.Equal("No engineering or drafting hours in the period", rows["OLD"].NoGradeReason);
        Assert.False(rows["THIN"].HasGrade);   // 400 h in the period; the 600 h before it do not open the gate
        Assert.Equal("Under 500 production hours in the last 24 months", rows["THIN"].NoGradeReason);
        Assert.True(rows["A"].HasGrade && rows["B"].HasGrade);
    }

    [Fact]
    public void AnEarlierId_CountsWithThePersonInTheDatedHoursToo()
    {
        var hours = new[] { Recent("NEW", "AVG", 600, 600), Recent("NEW", "GOOD", 0, 750, source: "OLD"), Recent("B", "AVG2", 600, 600) };
        var row = EmployeePerformanceService.Build(Jobs, hours, new[] { Dated.Row("NEW", "AVG", 2026, 4, 600), Dated.Row("OLD", "GOOD", 2024, 4, 750), Dated.Row("B", "AVG2", 2026, 4, 600) }, Array.Empty<string>())
            .Single(r => r.EmployeeId == "NEW");
        Assert.Equal(2, row.ValueProjects);
        Assert.True(row.ValueIndex > 1);
    }

    /// <summary>One worked case, four people on four jobs over six years. The numbers were given on 23 Dec 2026 by the grading study's own copy of
    /// the method (LiveGradingMethodStudy, way 4) before that copy was taken out, not by this code.</summary>
    private static readonly QuarterlyEmployeeHours[] WorkedCase =
    {
        Dated.Row("A", "GOOD", 2024, 1, 400), Dated.Row("B", "GOOD", 2024, 3, 350), Dated.Row("B", "POOR", 2020, 2, 900), Dated.Row("C", "POOR", 2021, 1, 600),
        Dated.Row("C", "POOR", 2025, 4, 0, 40), Dated.Row("C", "POOR", 2025, 4, -15), Dated.Row("A", "AVG", 2026, 2, 500), Dated.Row("D", "AVG", 2026, 4, 0, 500), Dated.Row("D", "AVG2", 2026, 3, 0, 30),
    };

    [Theory]
    [InlineData("A", 1.0139822556948, 0.8527545949136, 1.2056927291822, 1.0333333333333)]
    [InlineData("B", 1.0062410794329, 0.8444387880282, 1.1990461881821, 1.0568306010929)]
    [InlineData("C", 0.9956577097025, 0.8347418495168, 1.1875938357036, 0.4098360655738)]
    [InlineData("D", 0.9996132542688, 0.8398906185068, 1.1897104647820, 0.5)]   // AVG2 has 30 hours, under the 50 a job needs
    public void TheWorkedCase_GivesTheStudysNumbers(string id, double effect, double low, double high, double evidence)
    {
        var e = Fit(WorkedCase)[id];
        Assert.Equal((effect, low, high, evidence), (Math.Round(e.Effect, 13), Math.Round(e.Low, 13), Math.Round(e.High, 13), Math.Round(e.Exposure, 13)));
    }

    [Fact]
    public void TheRuleHasItsOwnNumber_SoASavedGradeOfTheOldOneIsNoQuarterOfIt()
    {
        Assert.Equal(4, EmployeePerformanceService.GradeRuleVersion);
        Assert.Equal(new DateTime(2026, 12, 24), EmployeePerformanceService.GradeRuleDate);
        foreach (int? old in new int?[] { null, 1, 2, 3 })
        {
            EmployeeScoreSnapshot Row(int month) => new() { SnapshotDate = new DateTime(2026, month, 1), ProductivityScore = 75, ProductivityGrade = "B", BillableRateScore = 100, EfficiencyScore = 100, RuleVersion = old };
            Assert.Equal(HistoricalAnalyticsViewModel.CollectingData, Assert.Single(HistoricalAnalyticsViewModel.SavedQuarterMetrics(new[] { Row(7), Row(10) })).Value);
        }
        Assert.Contains("2 = the rule of 23 Dec 2026", ThirdReviewPackage6Tests.Source("db", "KorTransmittals", "018_EmployeeScoreRuleVersion.sql"), StringComparison.Ordinal);
    }

    [Fact]
    public void TheWords_SayBothPeriods()
    {
        var rule = EmployeePerformanceService.PeriodRule;
        Assert.Contains("last 24 months", rule, StringComparison.Ordinal);
        Assert.Contains("since 2020", rule, StringComparison.Ordinal);
        Assert.Contains("halves for every 24 months", rule, StringComparison.Ordinal);
        var html = GradeReviewSheet.Html(new EmployeeSummaryRow { EmployeeName = "A", GradeRole = "Engineering", ProductivityScore = 75 }, new DateTime(2026, 12, 23));
        Assert.Contains("Value of work: jobs since 2020", html, StringComparison.Ordinal);
        Assert.DoesNotContain("projects' worth of hours in the last", ThirdReviewPackage6Tests.Source("Kor.Operations.Business", "Analytics", "GradeReasoning.cs"), StringComparison.Ordinal);
        Assert.Contains("since 2020", new HistoricalAnalyticsViewModel().GradesUseEveryJobText, StringComparison.Ordinal);
        Assert.Contains($"last {EmployeePerformanceService.ReviewWindowMonths} months", HistoricalAnalyticsViewModel.EarlierJobsNote, StringComparison.Ordinal);
        Assert.Contains(GradeTrust.Points, p => p.Contains("20 people", StringComparison.Ordinal) && p.Contains("not proven", StringComparison.Ordinal));
    }

    [Fact]
    public async Task TheWindow_GradesAndSavesNobody_UntilTheDatedHoursAreIn()
    {
        var saves = 0;
        var vm = new HistoricalAnalyticsViewModel { GradeSaver = (_, _) => { saves++; return Task.CompletedTask; } };
        var hours = new List<EmployeeProjectHours> { Recent("A", "AVG", 600, 600), Recent("B", "AVG2", 600, 600) };
        void Rows() { vm.BeginLoad(); vm.SetEmployeeHours(hours); vm.SetRows(Jobs.ToList()); }
        Rows();
        await vm.GradeSaves;
        Assert.Empty(vm.EmployeeSummaryRows);
        Assert.Equal(0, saves);
        Assert.Contains("loading", vm.GradePlainTrend, StringComparison.Ordinal);
        vm.SetQuarterlyHours(Dated.From(hours));
        await vm.GradeSaves;
        Assert.Equal(2, vm.EmployeeSummaryRows.Count(r => r.HasGrade));
        Assert.Equal(1, saves);
        // The next load cannot read them: no grades, and it says so; the last load's quarter is not written over.
        Rows();
        await vm.SetQuarterlyHoursFailed();
        await vm.GradeSaves;
        Assert.Empty(vm.EmployeeSummaryRows);
        Assert.Equal(1, saves);
        Assert.Contains("no grades", vm.GradePlainTrend, StringComparison.Ordinal);
        // A read that comes back empty is no better: saving on it would take every saved grade of the quarter away.
        Rows();
        vm.SetQuarterlyHours(new List<QuarterlyEmployeeHours>());
        await vm.GradeSaves;
        Assert.Empty(vm.EmployeeSummaryRows);
        Assert.Equal(1, saves);
        Assert.Contains("no grades", vm.GradePlainTrend, StringComparison.Ordinal);
    }

    /// <summary>The Performance Summary drawn on made-up people, to be looked at (%TEMP%\kor-grade2): waiting for the dated hours, then with grades;
    /// and the headings of a person's details, read, not drawn.</summary>
    [Fact]
    public void TheWindow_DrawsTheWait_ThenTheGradesAndTheirPeriods() => FinancialsWindowRenderTests.WithTheApp(() =>
    {
        var window = new HistoricalAnalyticsWindow(new Kor.Operations.App.Options.DeltekOdbcOptions { Dsn = "kor-test-no-such-dsn", Catalog = "NoSuchCatalog" }, canSeeStaffGrades: true);
        var vm = (HistoricalAnalyticsViewModel)window.DataContext;
        vm.SetIdentityLinks(new Dictionary<string, string>(), "", null, listUnread: true);   // nothing is saved from a test
        void Draw(string name) => PMTools.InspectionsWindowRenderTests.Render(window, new System.Windows.Size(1900, 1500),
            System.IO.Path.Combine(System.IO.Directory.CreateDirectory(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "kor-grade2")).FullName, name + ".png"));
        string Words() => string.Join("|", PMTools.SmallFaultsRow10707Tests.Under((System.Windows.DependencyObject)window.Content).OfType<System.Windows.Controls.TextBlock>()
            .Select(t => new System.Windows.Documents.TextRange(t.ContentStart, t.ContentEnd).Text));
        var hours = new List<EmployeeProjectHours> { Recent("A", "AVG", 600, 600), Recent("B", "AVG2", 600, 600), Recent("B", "GOOD", 0, 750) };
        vm.SetEmployeeHours(hours);
        vm.SetRows(Jobs.ToList());
        vm.ViewMode = "Performance Summary";
        Draw("waiting");
        Assert.Contains("the hours since 2020 are loading", Words(), StringComparison.Ordinal);
        vm.SetQuarterlyHours(Dated.From(hours).Append(Dated.Row("B", "GOOD", 2023, 1, 750)).ToList());
        vm.SetEmployeeSummaryDetail(vm.EmployeeSummaryRows.Single(r => r.EmployeeId == "B")).GetAwaiter().GetResult();
        Draw("graded");
        Assert.Contains("VALUE OF WORK (JOBS SINCE 2020)", vm.DetailMetrics.Select(m => m.Label));
        Assert.Contains("Person B", Words(), StringComparison.Ordinal);
    });
}
