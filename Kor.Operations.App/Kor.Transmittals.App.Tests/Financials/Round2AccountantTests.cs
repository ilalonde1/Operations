#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Kor.Operations.Financials;
using Kor.Operations.PMTools;
using Xunit;

namespace Kor.Operations.App.Tests.Financials;

/// <summary>
/// Round 2, accountant (row 10464, 21 Dec 2026): findings A1, A2 and A4 to A15, each as its own test (A3 is in
/// Round2AccountantA3Tests). Ian: "I want this to be unimpeachable data. It HAS to be."
/// COMPARES, on fixed rows: the split of the active jobs (A4); a client's tenure start, last activity, cold flag and
/// repeat flag (A5, A12); team-days at a given headcount (A6); the /ask at-risk rule against the Overview's own, on the
/// same numbers (A7); the idle part of the backlog (A10); hours left and hours over (A11); availability from the hire date
/// and the trend arrow (A13); the top collection risk (A14). AS SOURCE TEXT: the words of A1, A2, A8, A9 and A15, the
/// screen's bindings, and the SQL of the three activity reads.
/// DOES NOT COMPARE: any figure read from Deltek (DeltekProofLiveTests does, with its own calculation from the raw
/// tables), the rendered screen, or a reply of the MCP server. A same-class fault it would NOT catch: a new text that
/// states one of these claims again in other words.
/// </summary>
public sealed class Round2AccountantTests
{
    private static readonly string Root = XamlStaticResourceOrderTests.GetRepoRoot();
    private static string Source(params string[] parts) => File.ReadAllText(Path.Combine(new[] { Root }.Concat(parts).ToArray()));
    private static string Definition(string key)
    {
        Assert.True(FinancialMetricDefinitions.TryGet(key, out var d), key);
        return d.Description + "\n" + d.Formula;
    }

    // ── A1 ──
    [Fact]
    public void A1_NetIncome_IsSaidToBeBeforePartnerDrawsAndProfitShare()
    {
        var definition = Definition("Exec_GlNetIncome");
        Assert.Contains("BEFORE partner draws and profit share", definition);
        Assert.Contains("equity", definition);
        Assert.Contains("BEFORE partner draws and profit share", Source("Kor.Operations.App", "Financials", "ExecutiveSummaryService.cs"));
        foreach (var file in new[] { new[] { "Kor.Operations.App", "Financials", "ExecutiveSummaryService.cs" }, new[] { "Kor.Operations.App", "Financials", "MetricDefinitions", "Definitions.Executive.cs" }, new[] { "Kor.Operations.Mcp", "Ai", "AskService.cs" } })
            Assert.DoesNotContain("principal compensation", Source(file), StringComparison.OrdinalIgnoreCase);
    }

    // ── A2 ──
    [Fact]
    public void A2_Dso_IsReceivablesOverBilling_NotTheTimeToCollect()
    {
        const string words = "It is not the average time taken to collect an invoice";
        Assert.Contains(words, Definition("Exec_Dso"));
        var tile = Source("Kor.Operations.App", "Financials", "ExecutiveSummaryService.cs");
        Assert.Contains(words, tile);
        Assert.DoesNotContain("Average days an invoice sits", tile);
        Assert.DoesNotContain("sits in AR before being collected", Definition("Exec_Dso"));
    }

    // ── A4 ──
    [Theory]
    [InlineData("~WDEF~", "R", ActiveJobKind.Won)]
    [InlineData("InPursuit", "R", ActiveJobKind.InPursuit)]
    [InlineData("", "P", ActiveJobKind.Promotional)]
    [InlineData("", "H", ActiveJobKind.Overhead)]
    [InlineData("LOST", "R", ActiveJobKind.Other)]
    [InlineData("", "", ActiveJobKind.Other)]
    public void A4_AnActiveJobIsWonAPursuitPromotionalOrOverhead(string stage, string chargeType, ActiveJobKind kind)
        => Assert.Equal(kind, ActiveJobKinds.Of(stage, chargeType));

    [Fact]
    public void A4_TheProjectCountKeepsEveryActiveJob_AndGivesTheSplit()
    {
        var rows = new List<FinancialsProjectRow>
        {
            new() { Stage = "~WDEF~", ChargeType = "R" }, new() { Stage = "~WDEF~", ChargeType = "R" },
            new() { Stage = "InPursuit", ChargeType = "R" }, new() { ChargeType = "P" }, new() { ChargeType = "H" },
        };
        var h = FinancialsHeadlineCalculator.Compute(rows, 1.0);
        Assert.Equal(5, h.Projects);
        Assert.Equal((2, 1, 1, 1, 0), (h.WonProjects, h.InPursuitProjects, h.PromotionalProjects, h.OverheadProjects, h.OtherProjects));
        Assert.Equal("2 won, 1 in pursuit, 1 promotional, 1 overhead", h.ProjectsSplitText);
        var xaml = Source("Kor.Operations.App", "Financials", "FinancialsWindow.xaml");
        Assert.Contains("Text=\"Projects, active in Deltek\"", xaml);
        Assert.Contains("{Binding Headline.ProjectsSplitText}", xaml);
        Assert.Contains("pr.Stage,", Source("Kor.Operations.App", "Financials", "FinancialsService.cs"));
    }

    // ── A5, A12 ──
    private static readonly DateTime Today = new(2026, 12, 21);
    private static (ClientProjectRow Project, string ClientId, string ClientName, double Fx) Job(string client, string wbs1, double billed,
        DateTime? open = null, DateTime? firstInvoice = null, DateTime? lastWork = null, bool active = false, double fee = 0)
        => (new ClientProjectRow { Wbs1 = wbs1, Name = wbs1, IsActive = active, Status = active ? "A" : "I", Fee = fee, FeeBilled = billed, OpenDate = open, FirstInvoiceDate = firstInvoice, LastWorkDate = lastWork }, client, client, 1.0);

    private static ClientRollupRow Client(params (ClientProjectRow, string, string, double)[] jobs)
        => Assert.Single(FinancialsService.RollUpClients(jobs, Array.Empty<ArInvoiceOutstandingRow>(), null, Today));

    [Fact]
    public void A5_TenureStartsAtTheFirstInvoiceOrTheFirstProjectOpened_WhicheverIsEarlier()
    {
        // Billed since August 2007; the earliest open date in Deltek is July 2023.
        var earlier = Client(Job("A", "1", 500, open: new DateTime(2023, 7, 1), firstInvoice: new DateTime(2007, 8, 31)));
        Assert.Equal(new DateTime(2007, 8, 31), earlier.FirstProjectDate);
        // No open date at all (415 billed clients showed a dash).
        var undated = Client(Job("B", "2", 500, firstInvoice: new DateTime(2015, 3, 31)));
        Assert.Equal(new DateTime(2015, 3, 31), undated.FirstProjectDate);
        // The project opened before its first invoice: the open date stands.
        var opened = Client(Job("C", "3", 500, open: new DateTime(2010, 1, 1), firstInvoice: new DateTime(2011, 6, 30)));
        Assert.Equal(new DateTime(2010, 1, 1), opened.FirstProjectDate);
        Assert.Contains("first invoice or first project opened, whichever is earlier", ClientRollupRow.TenureRule);
        Assert.Contains("{x:Static fin:ClientRollupRow.TenureRule}", Source("Kor.Operations.App", "Financials", "FinancialsWindow.xaml"));
    }

    [Fact]
    public void A5_ColdIsNoTimeAndNoInvoiceInTwelveMonths_ForEveryBilledClient()
    {
        // An active status alone kept a client warm; this one last had work two years ago.
        var activeButIdle = Client(Job("A", "1", 500, lastWork: Today.AddYears(-2), active: true));
        Assert.True(activeButIdle.IsCold);
        Assert.Equal(Today.AddYears(-2), activeButIdle.LastActivityDate);
        // No date at all used to hide a client (391 of them): billed and nothing since is cold.
        Assert.True(Client(Job("B", "2", 500)).IsCold);
        Assert.Equal("\u2014", Client(Job("B", "2", 500, active: true)).LastActivityDisplay);   // neither a timesheet line nor an invoice date: a dash, never today
        // Time or an invoice within 12 months: not cold, whatever the status (45 of the 372 "cold" clients).
        Assert.False(Client(Job("C", "3", 500, lastWork: Today.AddMonths(-3))).IsCold);
        // Never billed: not a client KOR can call cold.
        Assert.False(Client(Job("D", "4", 0, fee: 1_000)).IsCold);
        // One warm job among several keeps the client warm.
        Assert.False(Client(Job("E", "5", 500, lastWork: Today.AddYears(-5)), Job("E", "6", 100, lastWork: Today.AddDays(-10))).IsCold);
        Assert.Contains("no time booked and no invoice", ClientRollupRow.ColdRule);
    }

    [Fact]
    public void A12_ARepeatClientHasMoreThanOneJobWithAFeeOrABilling()
    {
        var onePlusPursuits = Client(Job("A", "1", 500), Job("A", "2", 0), Job("A", "3", 0));
        Assert.Equal(3, onePlusPursuits.ProjectCount);
        Assert.Equal(1, onePlusPursuits.ValuedProjectCount);
        Assert.False(onePlusPursuits.IsRepeatClient);
        Assert.True(Client(Job("B", "4", 500), Job("B", "5", 0, fee: 2_000)).IsRepeatClient);

        var vm = FinancialsR3OverviewTests.NewVm(out _);
        vm.ClientRows.Add(onePlusPursuits);
        vm.ClientRows.Add(Client(Job("B", "4", 500), Job("B", "5", 0, fee: 2_000)));
        vm.ClientRows.Add(new ClientRollupRow { ClientId = "C", ProjectCount = 2, WorthlessProjectCount = 2, Outstanding = 50 });   // records only
        Assert.Equal(3, vm.ClientsTotalCount);
        Assert.Equal(2, vm.ClientsWithValuedJobCount);
        Assert.Equal(0.5, vm.ClientsRepeatPercent, 6);   // 2 of 3 (67%) by the count of records
    }

    // ── A6, A11 ──
    [Fact]
    public void A6_TeamDaysDivideByTheHeadcountGiven_AndShowIt()
    {
        var rows = new List<FinancialsProjectRow> { new() { EngBudget = 1_575 } };
        var h = FinancialsHeadlineCalculator.Compute(rows, 1.0, productionHeadcount: 21);
        Assert.Equal(10, h.TeamDaysRemaining, 6);       // 1,575 / 7.5 / 21; 6 at the fixed 35
        Assert.Equal(21, h.ProductionHeadcount);
        Assert.Contains("21 people with production time in the last 12 weeks", h.TeamDaysNote);
        var unread = FinancialsHeadlineCalculator.Compute(rows, 1.0);
        Assert.Equal("\u2014", unread.TeamDaysText);    // no invented headcount
        Assert.Null(typeof(AnalyticsThresholds).GetField("TeamSize"));
        var sql = JobActivitySet.ProductionHeadcountSql("Cat", Today);
        Assert.Contains("LaborCode IN (10, 20, 30)", sql);
        Assert.Contains("DATEADD(day, -84, CAST('20261221' AS date))", sql);
        Assert.Contains("<> 'R'", sql);
        Assert.Contains("{Binding Headline.TeamDaysNote}", Source("Kor.Operations.App", "Financials", "FinancialsWindow.xaml"));
        Assert.DoesNotContain("35 staff", Definition("TeamDaysRemaining"));
    }

    [Fact]
    public void A11_HoursLeftAndHoursOverAreTwoFigures()
    {
        var rows = new List<FinancialsProjectRow>
        {
            new() { EngBudget = 100, DraftBudget = 50, EngHrs = 40, DraftHrs = 10 },   // 100 left
            new() { EngBudget = 100, EngHrs = 130, DraftHrs = 30 },                    // 60 over
            new() { EngHrs = 25 },                                                     // no budget: in neither figure
            new() { EngBudget = 10, EngHrs = 10 },                                     // neither
        };
        var h = FinancialsHeadlineCalculator.Compute(rows, 1.0);
        Assert.Equal(100, h.HoursLeft, 6);
        Assert.Equal(60, h.HoursOver, 6);
        Assert.Equal((1, 1, 1), (h.JobsWithHoursLeft, h.JobsOverHours, h.JobsWithNoBudget));
        Assert.Contains("1 job has no budget and is in neither", h.HoursLeftOverNote);
        Assert.Equal(15, h.HoursRemaining, 6);          // the old net: it also took off the 25 h of the job with no budget
        Assert.Equal(100 / 7.5 / 4, FinancialsHeadlineCalculator.Compute(rows, 1.0, 4).TeamDaysRemaining, 6);   // round 3, C5: hours left only; it was (100 - 60)
        var xaml = Source("Kor.Operations.App", "Financials", "FinancialsWindow.xaml");
        Assert.Contains("{Binding Headline.HoursLeftText}", xaml);
        Assert.Contains("{Binding Headline.HoursOverText}", xaml);
        Assert.DoesNotContain("{Binding Headline.HoursRemaining,", xaml);
    }

    // ── A7 ──
    [Fact]
    public void A7_TheAskRule_IsTheOverviewsRule_OnTheSameNumbers()
    {
        var differences = new List<string>();
        foreach (var budget in new[] { 0.0, 100, 400 })
        foreach (var hours in new[] { 0.0, 50, 100, 115, 116, 150, 151, 400 })
        foreach (var fee in new[] { 0.0, 10_000 })
        foreach (var billed in new[] { 0.0, 1_000, 5_000, 10_000 })
        {
            var overview = DeliveryConfidenceCalculator.Compute(new FinancialsProjectRow { Fee = fee, FeeBilled = billed, EngHrs = hours, EngBudget = budget * 0.6, DraftBudget = budget * 0.4 }).Status;
            // A job billed past its fee has that billing as its total fee on both sides (JobFee).
            var total = Math.Max(fee, billed);
            var ask = DeliveryGapRule.LevelOf(DeliveryGapRule.Gap(hours, budget, billed, total));
            var expected = overview is "Critical" or "At Risk" ? overview : null;
            if (ask != expected) differences.Add($"budget {budget} hours {hours} fee {fee} billed {billed}: Overview {overview}, /ask {ask ?? "none"}");
        }
        Assert.True(differences.Count == 0, string.Join("\n", differences));
    }

    /// <summary>H2: the badge calls the rule now, so the comparison above is the rule with itself; the levels are written out here.
    /// Budget 400 hours, fee 10,000.</summary>
    [Theory]
    [InlineData(50, 0, null)]            // 12.5% used, 0% billed
    [InlineData(100, 1_000, null)]       // gap 15.0%: not above it
    [InlineData(100.5, 1_000, "At Risk")]
    [InlineData(200, 0, "At Risk")]      // gap 50.0%: not above it
    [InlineData(200.5, 0, "Critical")]
    [InlineData(400, 10_000, null)]
    [InlineData(400, 5_000, "At Risk")]
    [InlineData(400, 1_000, "Critical")]
    [InlineData(600, 10_000, "At Risk")] // hours half over the budget, fee all billed: gap 50.0%
    public void H2_TheLevelsThemselves_OnTheRuleAndOnTheBadge(double hours, double billed, string? level)
    {
        Assert.Equal(level, DeliveryGapRule.LevelOf(DeliveryGapRule.Gap(hours, 400, billed, 10_000)));
        var badge = DeliveryConfidenceCalculator.Compute(new FinancialsProjectRow { Fee = 10_000, FeeBilled = billed, EngHrs = hours, EngBudget = 240, DraftBudget = 160 }).Status;
        Assert.Equal(level, badge is "Critical" or "At Risk" ? badge : null);
        Assert.Null(DeliveryGapRule.Gap(hours, 0, billed, 10_000));       // no hours budget: not rated
        Assert.Equal(hours / 1e-9, DeliveryGapRule.Gap(hours, 1e-9, billed, 0));   // a tiny budget divides as it is, and no fee bills nothing
    }

    [Fact]
    public void A7_TheAskList_IsActiveJobsOnly_WidestGapFirst()
    {
        static HistoricalProjectRow J(string id, string status, double hours, double billed) => new()
        {
            Wbs1 = id, Name = id, Status = status, Fee = 10_000, FeeBilled = billed, EngHrs = hours, EstEngBudget = 60, EstDraftBudget = 40,
        };
        var rated = DeliveryGapRule.AtRiskOrCritical(new[]
        {
            J("closed-and-over", "I", 400, 0), J("critical", "A", 100, 1_000), J("at-risk", "A", 50, 3_000), J("fine", "A", 50, 5_000),
            new HistoricalProjectRow { Wbs1 = "no-budget", Status = "A", EngHrs = 500 },
        });
        Assert.Equal(new[] { "critical:Critical", "at-risk:At Risk" }, rated.Select(x => x.Row.Wbs1 + ":" + x.Level));
        var tool = Source("Kor.Operations.Mcp", "Tools", "AtRiskProjectsTool.cs");
        Assert.Contains("DeliveryGapRule.AtRiskOrCritical(rows)", tool);
        Assert.Contains("ProjectStatus.IsActive(r.Status)", tool);
        Assert.Contains("DeliveryGapRule.AtRiskOrCritical(rows)", Source("Kor.Operations.Mcp.Smoke", "Calibrators", "AtRiskProjectsCalibrator.cs"));
        Assert.DoesNotContain("EngHrs > EstEngBudget * 1.35", Source("Kor.Operations.Mcp", "Ai", "AskService.cs").Split('\n').First(l => l.Contains("  - get_at_risk_projects")));
    }

    // ── A8 ──
    [Fact]
    public void A8_TheExposureTool_NamesItsScope_AndClaimsNoMatchWithTheTile()
    {
        var tool = Source("Kor.Operations.Mcp", "Tools", "CollectionExposureTool.cs");
        Assert.DoesNotContain("match the WPF Executive Summary tile by construction", tool);
        Assert.DoesNotContain("by construction. \"", tool);
        Assert.Contains("active or closed", tool);
        Assert.Contains("scope = \"firm-wide", tool);
        Assert.Contains("NOT the Executive Summary's collection exposure", tool);
        var ask = Source("Kor.Operations.Mcp", "Ai", "AskService.cs");
        Assert.DoesNotContain("match the WPF Executive tile by construction. \"Billed90\"", ask);
        Assert.Contains("It is NOT the Executive Summary's collection exposure", ask);
    }

    // ── A9 ──
    [Fact]
    public void A9_FeeUnbilled_IsNotCalledWorkDone()
    {
        Assert.DoesNotContain("work has been done but not yet invoiced", Definition("PercentFeeUnbilled"));
        Assert.Contains("whether or not the work has been done", Definition("PercentFeeUnbilled"));
        Assert.DoesNotContain("Work won but not yet invoiced", Definition("Backlog"));
        Assert.DoesNotContain("Work won but not yet invoiced", Source("Kor.Operations.App", "Financials", "FinancialsWindow.xaml"));
    }

    // ── A10 ──
    [Fact]
    public void A10_TheRunwaySaysHowMuchOfTheBacklogIsOnIdleJobs()
    {
        var rows = new List<FinancialsProjectRow>
        {
            new() { Fee = 1_000, FeeBilled = 400, LastActivity = Today.AddDays(-20) },             // moving: 600
            new() { Fee = 2_000, FeeBilled = 500, LastActivity = Today.AddMonths(-7) },            // idle: 1,500
            new() { Fee = 900 },                                                                    // never any time or invoice: 900
            new() { Fee = 100, FeeBilled = 300, LastActivity = Today.AddYears(-3) },               // idle and over-billed: 0
            new() { Fee = 1_000, Org = "USA", UsdToCadRate = 1.5, LastActivity = Today.AddYears(-1) },   // idle, USD: 1,500
        };
        Assert.Equal(3_900, FinancialsViewModel.IdleBacklog(rows, 1.5, Today), 6);
        Assert.False(JobActivitySet.IsIdle(Today.AddMonths(-6), Today));
        Assert.True(JobActivitySet.IsIdle(Today.AddMonths(-6).AddDays(-1), Today));
        Assert.True(JobActivitySet.IsIdle(null, Today));
        var note = FinancialsViewModel.IdleBacklogNote(5_570_000, 13_820_000);
        Assert.Contains("40", note);
        Assert.Contains("is on jobs with no time or invoice in the last 6 months", note);
        Assert.Contains("TransDate < DATEADD(day, 1, CAST('20261221' AS date))", JobActivitySet.TimeDatesSql("Cat", Today));
        Assert.Contains("<> 0", JobActivitySet.TimeDatesSql("Cat", Today));
        Assert.Contains(BillingSql.IsInvoice(), JobActivitySet.InvoiceDatesSql("Cat"));
        Assert.Contains("no time and no invoice in the last 6 months", Definition("Forecast_MonthsOfRunway"));
    }

    [Fact]
    public void A10_LastActivityIsTheLaterOfTheLastInvoiceAndTheLastTimeEntry()
    {
        var a = new DateTime(2026, 1, 1);
        var b = new DateTime(2026, 6, 1);
        Assert.Equal(b, new JobActivity(null, a, b).Last);
        Assert.Equal(b, new JobActivity(null, b, a).Last);
        Assert.Equal(a, new JobActivity(null, a, null).Last);
        Assert.Equal(a, new JobActivity(null, null, a).Last);
        Assert.Null(new JobActivity(a, null, null).Last);
    }

    // ── A13 ──
    private static StaffUtilizationRow Staff(StaffUtilizationPeriod period, double hours, DateTime? hired, double weekHrs = 37.5, double fourWk = 150, double leave = 0)
        => StaffUtilizationRow.Build(period, Today, "E0062", "Example", weekHrs: weekHrs, fourWkHrs: fourWk, periodRegHrs: hours, periodOvtHrs: 0,
            billableHrs: hours, leaveHrs: leave, projectCount: 1, periodLaborCost: 0, periodOvtCost: 0, hasEntries: true, hireDate: hired);

    [Fact]
    public void A13_AvailabilityStartsAtTheHireDate()
    {
        var year = StaffUtilizationPeriod.Options(Today).Single(p => p.Days == 364);
        var hired = Today.AddDays(1 - 140);   // 20 weeks ago, to the day
        var full = 37.5 * 20;
        var row = Staff(year, full, hired);
        Assert.Equal(20, row.WeeksAvailable, 6);
        Assert.Equal(1.0, row.UtilizationPct!.Value, 6);     // 38% and "Low" when the 32 weeks before the hire counted
        Assert.Equal("High", row.Status);
        Assert.Equal(37.5, row.PeriodAvg, 6);
        // Hired before the period, or no hire date in Deltek: the whole period, as before.
        Assert.Equal(52, Staff(year, full, Today.AddYears(-5)).WeeksAvailable, 6);
        Assert.Equal(52, Staff(year, full, null).WeeksAvailable, 6);
        Assert.Equal(full / (37.5 * 52), Staff(year, full, null).UtilizationPct!.Value, 6);
        Assert.Contains("MIN(HireDate) AS HireDate", StaffUtilizationWindow.UtilizationSql("Cat", "1.36"));
        Assert.Contains("from the person's hire date", Definition("StaffUtil_UtilizationPct"));
    }

    [Fact]
    public void A13_NoArrowWhenTheLastSevenDaysHoldNoTime_OrThePersonIsNew()
    {
        var twelve = StaffUtilizationPeriod.Weeks12;
        // Four weeks at 30 h against a 12-week average of 37.5 h: a fall, when the last week is in.
        Assert.Equal("\u2193", Staff(twelve, 450, null, weekHrs: 30, fourWk: 120).Trend);
        // The same hours with nothing in the last 7 days (the timesheet is not in): no arrow.
        Assert.Equal("\u2014", Staff(twelve, 450, null, weekHrs: 0, fourWk: 120).Trend);
        // Hired three weeks ago: the 4-week pace has nothing to be compared with.
        Assert.Equal("\u2014", Staff(twelve, 112.5, Today.AddDays(1 - 21), fourWk: 112.5).Trend);
        Assert.Contains("nothing logged in the last 7 days", Definition("StaffUtil_Trend"));
    }

    // ── A14 ──
    [Fact]
    public void A14_TheTopCollectionRisk_IsTheMostOver90Days_ThenTheMostOwing()
    {
        static ArProjectOutstandingRow Ar(string wbs1, double total, double over90) => new(wbs1, wbs1, "", total, 0, 0, 0, over90, null);
        var projects = new[] { Ar("31084-01", 48_212, 0), Ar("31157-01", 92_400, 70_980), Ar("closed", 500_000, 500_000), Ar("credit", -900, 0) };
        var scope = new[] { new TrendPayerAmountRow("31084-01", "Small recent biller", 48_212), new TrendPayerAmountRow("31157-01", "Old debt", 92_400), new TrendPayerAmountRow("credit", "Credit", -900) };
        var top = CollectionRisk.Top(projects, scope);
        Assert.Equal(("Old debt", 70_980d, 92_400d), top!.Value);
        // Nothing over 90 days: the most owing.
        var none = CollectionRisk.Top(new[] { Ar("a", 10, 0), Ar("b", 30, 0) }, new[] { new TrendPayerAmountRow("a", "A", 10), new TrendPayerAmountRow("b", "B", 30) });
        Assert.Equal("B", none!.Value.Name);
        Assert.Null(CollectionRisk.Top(projects, Array.Empty<TrendPayerAmountRow>()));
        Assert.Contains("over 90 days old, {3:C0} owing)", Source("Kor.Operations.App", "Financials", "ExecutiveSummaryService.cs"));
    }

    // ── A15 ──
    [Fact]
    public void A15_NoTextClaimsAThreeMonthPostingLag_APrSummarySourceForTheForecast_Or2020()
    {
        var files = new[]
        {
            new[] { "Kor.Operations.Mcp", "Tools", "CollectionExposureTool.cs" }, new[] { "Kor.Operations.Mcp", "Tools", "EarnedVsInvoicedTool.cs" },
            new[] { "Kor.Operations.Mcp", "Tools", "GlPnLTool.cs" }, new[] { "Kor.Operations.Mcp", "Tools", "CashTool.cs" }, new[] { "Kor.Operations.Mcp", "Ai", "AskService.cs" },
            new[] { "Kor.Operations.App", "Financials", "MetricDefinitions", "Definitions.Executive.cs" }, new[] { "Kor.Operations.App", "Financials", "MetricDefinitions", "Definitions.BilledPnL.cs" },
            new[] { "Kor.Operations.App", "Financials", "ExecutiveSummaryService.cs" }, new[] { "Kor.Operations.App", "Financials", "FinancialsWindow.xaml" },
        };
        var claims = new[] { "~3-month", "~3 month lag", "~3 months of posting", "3 months of posting lag", "posting lag would", "months behind real-time", "60-90 day billing lag" };
        var found = (from f in files let text = Source(f) from c in claims where text.Contains(c, StringComparison.OrdinalIgnoreCase) select string.Join("/", f) + ": " + c).ToList();
        Assert.True(found.Count == 0, string.Join("\n", found));

        var xaml = Source("Kor.Operations.App", "Financials", "FinancialsWindow.xaml");
        Assert.DoesNotContain("fee billed from PRSummaryMain", xaml);
        Assert.DoesNotContain("historical months from PRSummaryMain", xaml);
        Assert.DoesNotContain("sourced from PRSummaryMain", xaml);
        Assert.Contains("24 months of invoices (from Deltek, client jobs", xaml);

        Assert.DoesNotContain("start in 2020", Source("Kor.Operations.App", "PMTools", "HistoricalAnalyticsViewModel.cs"));
        Assert.DoesNotContain("start in 2020", Source("Kor.Operations.App", "PMTools", "HistoricalAnalyticsWindow.xaml"));
        Assert.Contains("time records start on 1 January 2019", Source("Kor.Operations.App", "PMTools", "HistoricalAnalyticsViewModel.cs"));

        var ask = Source("Kor.Operations.Mcp", "Ai", "AskService.cs");
        Assert.DoesNotContain("the firm's total overhead burden", ask);
        Assert.Contains("Do NOT call the gap between Labor Margin and GL Net Income \"overhead\"", ask);
        Assert.DoesNotContain("firm overhead burden", Source("Kor.Operations.App", "Financials", "FinancialMetricDefinitions.cs"));
    }
}
