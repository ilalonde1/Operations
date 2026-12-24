#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Kor.Operations.App.Tests;
using Kor.Operations.Mcp.Tests.Analytics;
using Kor.Operations.PMTools;
using Xunit;

namespace Kor.Operations.App.Tests.PMTools;

/// <summary>
/// Codex second review of 21 Dec (row 10464, fin-r3k): the Analytics services and the server's PM / DM / employee tools.
/// COMPARES: who is graded, invoice netting in the AR part, first-bill months, the fee credited against net-negative
/// jobs, the name shown and a year with no time records, on fixed rows; and, as source text, the date bounds of the
/// time queries, the invoice grouping of the AR query, and what the two manager tools load and leave out.
/// DOES NOT COMPARE: any SQL run against Deltek, or a tool's reply. A same-class fault it would NOT catch: a new time
/// query added without the date bound.
/// </summary>
public sealed class AnalyticsSecondReviewTests
{
    private static string Source(params string[] parts)
        => File.ReadAllText(Path.Combine(new[] { XamlStaticResourceOrderTests.GetRepoRoot() }.Concat(parts).ToArray()));

    private static string MethodText(string source, string signature)
    {
        var start = source.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, $"{signature} not found");
        var next = source.IndexOf("\n    public ", start + signature.Length, StringComparison.Ordinal);
        return next < 0 ? source[start..] : source[start..next];
    }


    private static EmployeeProjectHours Hours(string id, string source, string wbs1, double eng, string? name = null) => new()
    {
        EmployeeId = id, SourceEmployeeId = source, EmployeeName = name ?? source, Wbs1 = wbs1,
        EngHrs = eng, TotalHrs = eng, BillableHrs = eng, RecentEngHrs = eng, RecentTotalHrs = eng, RecentBillableHrs = eng,
    };

    private static HistoricalProjectRow Job(string wbs1, double prod = 1_000) => new()
    {
        Wbs1 = wbs1, Name = wbs1, Pm = "A", Status = "C", OpenDate = new DateTime(2025, 1, 1), Fee = 100_000, FeeBilled = 100_000, EngHrs = prod,
    };

    [Fact]
    public void ALinkedPersonWhoHasLeft_IsNotGraded()
    {
        var rows = new[] { (Hours("NEW", "OLD", "1", 600), false), (Hours("NEW", "NEW", "1", 600), false) };
        Assert.DoesNotContain(EmployeeAnalyticsService.MarkGradable(rows, activeIds: new[] { "OTHER" }), r => r.IsGradable);
    }

    /// <summary>Row 10464: the old ID left active in Deltek kept a person who has left in the grades; only the current ID counts.</summary>
    [Fact]
    public void ALinkedPersonWhoHasLeft_IsNotGraded_EvenWhenTheOldIdIsStillActive()
    {
        var rows = new[] { (Hours("NEW", "OLD", "1", 600), true), (Hours("NEW", "NEW", "1", 600), false), (Hours("STAFF", "STAFF", "1", 600), true) };
        var marked = EmployeeAnalyticsService.MarkGradable(rows, activeIds: new[] { "OLD", "STAFF" });
        Assert.Equal(new[] { false, false, true }, marked.Select(r => r.IsGradable));
    }

    [Fact]
    public void ACurrentPersonWithNoTimeYetOnTheNewId_IsGradedOnTheLinkedHours()
    {
        var rows = new[] { (Hours("NEW", "OLD", "1", 600), false), (Hours("LEAVER", "LEAVER", "1", 600), false) };
        var marked = EmployeeAnalyticsService.MarkGradable(rows, activeIds: new[] { "NEW" });
        Assert.True(marked[0].IsGradable);
        Assert.False(marked[1].IsGradable);
    }

    private static readonly Regex NotAfterToday = new(@"TransDate < DATEADD\(day, 1, \{JobCostSql\.Today\(DateTime\.Today\)\}\)|\{JobCostSql\.NotAfterToday\(DateTime\.Today\)\}");   // round 3, C2: the PC's date through the builder; the shared text is read by CodeReviewFiguresTests

    [Fact]
    public void JobHours_LeaveOutTimeDatedAfterToday()
        => Assert.Matches(NotAfterToday, MethodText(Source("Kor.Operations.Business", "Analytics", "ProjectAnalyticsService.cs"), "public List<HistoricalProjectRow> LoadProjectRowsSync"));

    [Fact]
    public void QuarterlyHours_LeaveOutTimeDatedAfterToday()
        => Assert.Matches(NotAfterToday, MethodText(Source("Kor.Operations.Business", "Analytics", "EmployeeAnalyticsService.cs"), "public List<QuarterlyEmployeeHours> LoadQuarterlyEmployeeHoursSync"));

    [Fact]
    public void TwelveWeeks_IsEightyFourDaysToToday_WithOneCompanyRowPerId()
    {
        var sql = MethodText(Source("Kor.Operations.Business", "Analytics", "EmployeeAnalyticsService.cs"), "public List<EmployeeWeeklyHours> LoadEmployeeWeeklyUtilizationSync");
        Assert.Matches(NotAfterToday, sql);
        Assert.Contains("t.TransDate >= DATEADD(day, 1, DATEADD(week, -12, {JobCostSql.Today(DateTime.Today)}))", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("LEFT JOIN [{_catalog}].dbo.EMCompany ec", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void ArScore_CountsWhatIsOwed_InvoiceByInvoice()
    {
        // One job with an invoice of +100 and one of -100, both more than 90 days past due: nothing on balance, 100 owed.
        var job = new HistoricalProjectRow { Wbs1 = "1", Pm = "A", Fee = 1_000, EngHrs = 10, ArTotal = 0, Ar90Plus = 0, ArOpenDebit = 100, ArAgedDebit = 100 };
        var a = PmPerformanceService.Build(new[] { job }).Single();
        Assert.True(a.HasArExposure);
        Assert.Equal(0.0, a.ArManagementScore, 6);
    }

    [Fact]
    public void ArQuery_NetsEachInvoiceBeforeCountingWhatIsOwed()
    {
        var sql = Source("Kor.Operations.Business", "Analytics", "ProjectAnalyticsService.cs");
        Assert.Matches(new Regex(@"GROUP BY WBS1, Invoice\b"), sql);
        Assert.Matches(new Regex(@"WHEN inv\.Balance > 0\.004 AND inv\.DaysPastDue > 90"), sql);
    }

    [Fact]
    public void ABillBeforeTheJobOpened_DoesNotHideItsFirstBill()
    {
        var job = Job("1");
        job.RevenueTimeline = new List<PeriodRevenue> { new("202411", 50), new("202503", 100) };
        Assert.Equal(2.0, PmPerformanceService.Build(new[] { job }).Single().AvgMonthsToFirstBill);
    }

    [Fact]
    public void AJobWithNetNegativeHours_ReducesTheFeeCredited_AsItReducesTheHours()
    {
        var projects = new List<HistoricalProjectRow> { Job("1"), Job("2") };   // each bills $100 an hour
        var hours = new List<EmployeeProjectHours> { Hours("A", "A", "1", 600), Hours("A", "A", "2", -100) };
        var row = Assert.Single(Dated.Build(projects, hours, new List<string>()));
        Assert.Equal(500, row.TotalEngHrs, 6);
        Assert.Equal(50_000, row.AttributedFee, 6);
        Assert.Equal(100, row.FeePerHr, 6);
        Assert.Equal(1, row.ProjectCount);
    }

    [Fact]
    public void ALinkedPerson_ShowsTheNameOnTheirCurrentId()
    {
        var hours = new List<EmployeeProjectHours> { Hours("NEW", "OLD", "1", 300, "Old Name"), Hours("NEW", "NEW", "1", 300, "New Name") };
        Assert.Equal("New Name", Assert.Single(Dated.Build(new[] { Job("1") }, hours, new List<string>())).EmployeeName);
    }

    /// <summary>Ian 21 Dec (#157883): "keep the whole-job rate". Pins the scores of a fixed team whose jobs have more
    /// lifetime hours than recent ones, so a change of the rate's period (or any other) moves them.</summary>
    [Fact]
    public void Scores_UseTheJobsWholeLifeRate_AndHaveNotMoved()
    {
        static HistoricalProjectRow J(string id, double billed, double lifetime) => new() { Wbs1 = id, Name = id, Fee = 200_000, FeeBilled = billed, EngHrs = lifetime };
        static EmployeeProjectHours H(string id, string job, double recent, double lifetime) => new()
        {
            EmployeeId = id, SourceEmployeeId = id, EmployeeName = id, Wbs1 = job, EngHrs = lifetime, TotalHrs = lifetime, BillableHrs = lifetime,
            RecentEngHrs = recent, RecentTotalHrs = recent * 1.25, RecentBillableHrs = id == "B" ? recent * 0.9 : recent,
        };
        var projects = new[] { J("1", 300_000, 3_000), J("2", 200_000, 1_000), J("3", 60_000, 1_500), J("4", 90_000, 600) };
        var hours = new[]
        {
            H("A", "1", 400, 2_000), H("A", "2", 400, 400), H("B", "1", 300, 1_000), H("B", "3", 600, 900),
            H("C", "2", 600, 600), H("C", "4", 500, 600), H("C", "3", 100, 600),
        };
        var rows = Dated.Build(projects, hours, new List<string>()).OrderBy(r => r.EmployeeId);
        var actual = string.Join(" | ", rows.Select(r => FormattableString.Invariant($"{r.EmployeeId} {r.ProductivityScore:0} {r.BillableRateScore:0.0000} {r.EfficiencyScore:0.0000}")));
        // Finding 8 (row 10464): job 1 is billed 300,000 on a fee of 200,000, so its fee band is now the one of 300,000 (A was
        // 100.0000, B 65 / 90.7375, C 76 / 101.7662).
        Assert.True(actual == "A 76 100.0000 100.7698 | B 57 90.0000 91.9392 | C 75 100.0000 100.0000", actual);
    }

    /// <summary>Ian 23 Dec (#160720): the legend, the review sheet and the server's text say the periods in one set of words.</summary>
    [Fact]
    public void ThePeriodRule_IsSaidInTheSameWords_EverywhereAGradeIsExplained()
    {
        var rule = EmployeePerformanceService.PeriodRule;
        Assert.Contains($"last {EmployeePerformanceService.ReviewWindowMonths} months", rule, StringComparison.Ordinal);
        Assert.Contains($"halves for every {ContributionModel.HalfLifeMonths:0} months", rule, StringComparison.Ordinal);
        Assert.Contains("whole life", rule, StringComparison.Ordinal);
        var vm = new HistoricalAnalyticsViewModel();
        Assert.Contains(rule, vm.GradeLegendMeasures, StringComparison.Ordinal);
        Assert.Contains(rule, vm.GradePlainMeasures, StringComparison.Ordinal);
        Assert.DoesNotContain("months", vm.GradeLegendMeasuresHead, StringComparison.Ordinal);
        Assert.Contains(System.Net.WebUtility.HtmlEncode(rule),
            GradeReviewSheet.Html(new EmployeeSummaryRow { EmployeeName = "A", GradeRole = "Engineering", ProductivityScore = 75 }, new DateTime(2026, 12, 21)), StringComparison.Ordinal);
        // The tool's description and methodology hold the constant itself; the /ask prompt is one literal, so it repeats the words.
        var tool = Source("Kor.Operations.Mcp", "Tools", "EmployeePerformanceTool.cs");
        Assert.Equal(2, Regex.Matches(tool, @"EmployeePerformanceService\.PeriodRule").Count);
        Assert.Contains(rule, Source("Kor.Operations.Mcp", "Ai", "AskService.cs"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("PmPerformanceTool.cs")]
    [InlineData("DmPerformanceTool.cs")]
    public void ManagerTools_RankTheJobsTheScreenShows_WithTheirBillingMonths(string file)
    {
        var src = Source("Kor.Operations.Mcp", "Tools", file);
        Assert.Contains("LoadRevenueTimelineSync", src, StringComparison.Ordinal);
        Assert.Contains("AttachRevenueTimelines", src, StringComparison.Ordinal);
        Assert.Contains("HasHoursAndFee", src, StringComparison.Ordinal);
        Assert.Contains("totalFeeBilledWithUnposted", src, StringComparison.Ordinal);
    }
}
