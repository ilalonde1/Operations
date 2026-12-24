#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Kor.Operations.Financials;
using Kor.Operations.Mcp.Tools;
using Kor.Operations.PMTools;
using Xunit;

namespace Kor.Operations.App.Tests.Financials;

/// <summary>
/// The office code review of 21 Dec 2026 (row 10464): figures and words of the Financials work that read wrong. COVERS,
/// offline: which jobs a firm-wide billing series holds, the refusal of a statement with no sections, the one labour rule of
/// a job's profit (as SQL text), and the words named in the review. What a fix added is reached by reflection, so this file
/// also builds on the code before it. DOES NOT COVER: the amounts Deltek returns (DeltekProofLiveTests does), or how WPF
/// draws any of it. A same-class fault it would NOT catch: a new screen with its own labour SQL under another method name.
/// </summary>
public sealed class CodeReviewFiguresTests
{
    private const BindingFlags Any = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    private static string Source(params string[] path)
        => File.ReadAllText(Path.Combine(path.Prepend(XamlStaticResourceOrderTests.GetRepoRoot()).ToArray()));

    private static MethodInfo Method(Type type, string name)
        => type.GetMethod(name, Any) ?? throw new Xunit.Sdk.XunitException($"{type.Name} has no {name}");

    private static string Body(string source, string from, string to)
    {
        var start = source.IndexOf(from, StringComparison.Ordinal);
        Assert.True(start >= 0, "not found: " + from);
        var end = source.IndexOf(to, start + from.Length, StringComparison.Ordinal);
        Assert.True(end > start, "not found: " + to);
        return source[start..end];
    }

    // ---- 1: get_revenue_timeline ----

    [Fact]
    public void TheFirmsBillingByMonth_HoldsClientJobsOnly()
    {
        static HistoricalProjectRow Job(string wbs1, double billed) => new() { Wbs1 = wbs1, RevenueTimeline = new List<PeriodRevenue> { new("202605", billed) } };
        var rows = new List<HistoricalProjectRow> { Job("31113-02", 300_000), Job("60067-01", 13_600), Job("XICRV-CA", 200_380), Job("9OHVA-00", 5), Job("99999-00", 7), new() { Wbs1 = "31000-01" } };
        var months = (IReadOnlyList<(string Period, double Billed, int Projects)>)Method(typeof(ProjectAnalyticsService), "ClientBillingByPeriod").Invoke(null, new object[] { rows })!;
        Assert.Equal(("202605", 313_600.0, 2), Assert.Single(months));
        foreach (var user in new[] { new[] { "Kor.Operations.Mcp", "Tools", "RevenueTimelineTool.cs" }, new[] { "Kor.Operations.Mcp.Smoke", "Calibrators", "RevenueTimelineCalibrator.cs" } })
            Assert.Contains("ClientBillingByPeriod(", Source(user), StringComparison.Ordinal);
    }

    // ---- 6: a statement with no sections ----

    [Fact]
    public void AStatementWithNoSections_IsRefused_NotTotalledAsZero()
    {
        var none = Record.Exception(() => GlProfitLossService.SumShownSections(
            Array.Empty<(short, short)>(), new[] { ((short)56, (short?)1) }, new Dictionary<short, decimal> { [56] = 1_000m }, new HashSet<short> { 4 }, new HashSet<short> { 5 }));
        Assert.IsType<InvalidOperationException>(none);
        Assert.Contains("section", none.Message, StringComparison.Ordinal);
    }

    // ---- 17: one labour rule ----

    [Fact]
    public void AJobsLabour_IsOneRule_OnTheOverviewTheClientsAndAnalytics()
    {
        var sql = (string)Method(typeof(JobCostSql), "DirectLaborPerWbs1").Invoke(null, new object?[] { "CAT", new DateTime(2026, 12, 21) })!;   // the PC's date, a day behind the server's that evening
        Assert.Contains("LaborCode IN (10, 20, 30, 40, 50, 60)", sql, StringComparison.Ordinal);
        Assert.Contains("COALESCE(LineItemApprovalStatus,'') <> 'R'", sql, StringComparison.Ordinal);
        Assert.Contains("TransDate < DATEADD(day, 1, CAST('20261221' AS date))", sql, StringComparison.Ordinal);   // round 3, C2: the date passed in
        Assert.Contains("Period < 201901", sql, StringComparison.Ordinal);      // the labour before the timesheets, and no later posting
        Assert.Contains("RegAmt", sql, StringComparison.Ordinal);
        // Both sides of the UNION return two columns: the earlier-labour read has a third (LaborRows), and with it SQL Server
        // refused the whole Clients read on live Deltek (round 3). No offline run executes this SQL, so the text is pinned here.
        Assert.Contains("SELECT e.WBS1, e.LaborCost", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("UNION ALL\n    SELECT WBS1, SUM(COALESCE(LaborCost, 0)) AS LaborCost,", sql.ReplaceLineEndings("\n"), StringComparison.Ordinal);

        var app = Source("Kor.Operations.App", "Financials", "FinancialsService.cs");
        var clients = Body(app, "FROM [{catalog}].dbo.PR pr\nLEFT JOIN".ReplaceLineEndings(app.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n"), "var projects = new List<(ClientProjectRow");
        Assert.Contains("JobCostSql.DirectLaborPerWbs1(", clients, StringComparison.Ordinal);
        Assert.DoesNotContain("SUM(COALESCE(LaborCost", clients, StringComparison.Ordinal);
        Assert.Contains("JobCostSql.NotAfterToday(DateTime.Today)", Body(app, "LoadCostByLaborSync(\r\n".ReplaceLineEndings(app.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n"), "GROUP BY WBS1, LaborCode"), StringComparison.Ordinal);
        Assert.Contains("JobCostSql.NotAfterToday(DateTime.Today)", Source("Kor.Operations.Business", "Analytics", "ProjectAnalyticsService.cs"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Client_Multiplier")]
    [InlineData("Client_Profit")]
    public void TheClientFigures_SayTheOverviewsLabour(string key)
    {
        Assert.True(FinancialMetricDefinitions.TryGet(key, out var d));
        Assert.DoesNotContain("PRSummaryMain", d!.Description + d.Formula, StringComparison.Ordinal);
        Assert.DoesNotContain("can differ", d.Description, StringComparison.Ordinal);
        Assert.Contains("10 to 60", d.Description, StringComparison.Ordinal);
        Assert.Contains("2019", d.Description, StringComparison.Ordinal);
    }

    // ---- 18, 19, 20 and 13: words ----

    [Fact]
    public void TheMultiplierText_CountsTheLabourBefore2019()
    {
        Assert.True(FinancialMetricDefinitions.TryGet("ProjectMultiplier", out var d));
        Assert.Contains("EarlierLaborCost", d!.Formula, StringComparison.Ordinal);
        Assert.Contains("2019", d.Description, StringComparison.Ordinal);
    }

    [Fact]
    public void TheHelp_NamesTheColumnAsTheGridDoes_AndSaysWhatNothingBilledScores()
    {
        var help = Source("Kor.Operations.App", "PMTools", "HistoricalAnalyticsHelpWindow.xaml");
        Assert.Contains("Text=\"$/Hr, Fee/Hr\"", help, StringComparison.Ordinal);
        Assert.Contains("{Binding HelpPmScore, Mode=OneWay}", help, StringComparison.Ordinal);
        Assert.Contains("nothing billed", new Kor.Operations.PMTools.HistoricalAnalyticsViewModel().HelpPmScore, StringComparison.Ordinal);
    }

    /// <summary>A field a tool's text names must be one it returns: the ranked and the shown rate of both manager tools.</summary>
    [Theory]
    [InlineData("PmPerformanceTool.cs")]
    [InlineData("DmPerformanceTool.cs")]
    public void TheManagerTools_ReturnTheFeePerHourTheyName(string tool)
    {
        var src = Source("Kor.Operations.Mcp", "Tools", tool);
        Assert.Contains("avgFeePerHr is shown", src, StringComparison.Ordinal);
        Assert.Matches(@"\bavgFeePerHr = r\.HasRate \? r\.AvgFeePerHr : \(double\?\)null,", src);   // null with nothing to divide by (3-22, third review)
        Assert.Contains("nothing billed", src, StringComparison.Ordinal);
    }

    [Fact]
    public void TheProjectTool_GivesOnePercentBilled_EveryInvoice()
    {
        var src = Source("Kor.Operations.Mcp", "Tools", "ProjectDetailTool.cs");
        Assert.Matches(@"\bpercentBilled = row\.PercentBilledWithUnposted,", src);
        Assert.Single(Regex.Matches(src, @"\bpercentBilled\w* = row\."));
    }

    [Theory]
    [InlineData(0, "says nothing about invoices over 90 days old")]
    [InlineData(3, "may be incomplete")]
    public void AFailedAgeingRead_SaysWhatTheRunStillHolds(int alreadyListed, string says)
    {
        var rule = System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Kor.Operations.Mcp.Alerts.Rules.Cash.ArAgingRule));
        var m = Method(rule.GetType(), "CouldNotRead");
        var args = new object[] { new InvalidOperationException("x"), new DateTime(2026, 12, 21), alreadyListed };
        var body = ((Kor.Operations.Mcp.Alerts.RichAlert)m.Invoke(rule, args.Take(m.GetParameters().Length).ToArray())!).Body;
        Assert.Contains(says, body, StringComparison.Ordinal);
        Assert.Equal(alreadyListed == 0, body.Contains("nothing about", StringComparison.Ordinal));
    }
}
