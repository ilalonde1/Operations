#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Kor.Operations.Financials;
using Kor.Operations.PMTools;
using Xunit;

namespace Kor.Operations.App.Tests.Financials;

/// <summary>
/// Round 2, the sceptical partner's findings (row 10464), on fixed rows and on source text.
/// COMPARES: P9 the jobs a person's written reasons compare with "typical" (only those that pass the typical rate's own
/// test) and that the test is the one BandMedians applies; P1 a job's Duration from its first and last work dates, never
/// from Deltek's open and close dates; P2 the dash for "% used" on a job with no budget; P14 the trend arrow when billing
/// is a credit; P6 the trend sentence to one decimal.
/// DOES NOT COMPARE: any figure read from Deltek (the first and last dates come from a query this file only reads as
/// text), the Excel exports' cells, or what the XAML draws beyond the binding it names.
/// A same-class fault it would NOT catch: a job whose only timesheet rows are rejected ones, which the query leaves out,
/// so its Duration is a dash although Deltek holds rows for it.
/// </summary>
public sealed class Round2PartnerTests
{
    private static readonly string Root = FindRoot();

    private static string FindRoot()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !Directory.Exists(Path.Combine(d.FullName, "Kor.Operations.Business"))) d = d.Parent;
        return d?.FullName ?? throw new InvalidOperationException("repo root not found");
    }

    private static string Src(params string[] parts) => File.ReadAllText(Path.Combine(new[] { Root }.Concat(parts).ToArray()));

    // ── P9 ──
    private static HistoricalProjectRow Job(string id, double billed, double hours, int earlyRows = 0) => new()
    {
        Wbs1 = id, Name = id, Pm = "A", Status = "C", Fee = billed, FeeBilled = billed, EngHrs = hours, LaborRowsBeforeTimesheets = earlyRows,
    };

    [Fact]
    public void P9_TheTypicalPoolTest_IsTheOneTheMedianUses()
    {
        var big = Job("1", 10_000, 100);      // 100 $/h, in
        var small = Job("2", 9_000, 10);      // 900 $/h on 10 hours: out
        var unbilled = Job("3", 0, 80);       // out
        var early = Job("4", 10_000, 60, 2);  // labour before 2019: out
        Assert.True(EmployeePerformanceService.InTypicalPool(big));
        Assert.False(EmployeePerformanceService.InTypicalPool(small));
        Assert.False(EmployeePerformanceService.InTypicalPool(unbilled));
        Assert.False(EmployeePerformanceService.InTypicalPool(early));
        var all = new[] { big, small, unbilled, early };
        var medians = EmployeePerformanceService.BandMedians(all);
        Assert.Equal(100, medians[EmployeePerformanceService.FeeBandOf(big)]);   // the median of the pool alone
    }

    private static EmployeeSummaryRow Person(params GradeWorkingLine[] lines) => new()
    {
        EmployeeName = "Test Person", GradeRole = "Engineering", HasGrade = true, BillableRateScore = 105, EfficiencyScore = 105,
        Band = "Above typical", ProductivityScore = 85, ValueExposure = 40, Working = lines,
    };

    [Fact]
    public void P9_AJobOutsideTheTypicalPool_IsNotComparedWithTypical()
    {
        const string small = "$0 – $25K", mid = "$25K – $50K";
        // 400 hours on small jobs of under 50 hours each, at 2x "typical": the comparison the partner refused.
        var outside = Enumerable.Range(1, 8).Select(i => new GradeWorkingLine($"3000{i}-01", $"Small {i}", "C", 50, 300, 15_000, small, 150, 2.0, false, InTypicalPool: false));
        var inside = new[]
        {
            new GradeWorkingLine("31001-01", "Mid 1", "C", 200, 150, 30_000, mid, 150, 1.0),
            new GradeWorkingLine("31002-01", "Mid 2", "C", 200, 150, 30_000, mid, 150, 1.0),
        };
        var r = Person(outside.Concat(inside).ToArray());
        var text = GradeReasoning.Write(r, 0.9, 1.0) + "\n" + GradeReasoning.WriteActions(r, 0.9);
        Assert.DoesNotContain(small, text);
        Assert.DoesNotContain("worth sharing", text);
        Assert.DoesNotContain("best job", text);

        // The same lines inside the pool are still named, so the reason is not simply gone.
        var r2 = Person(outside.Select(w => w with { InTypicalPool = true }).Concat(inside).ToArray());
        var text2 = GradeReasoning.Write(r2, 0.9, 1.0);
        Assert.Contains(small + " jobs went well", text2);
        Assert.Contains("on jobs with 50 or more production hours", text2);
    }

    [Fact]
    public void P9_TheGradeBuildsTheFlagFromTheJob_AndTheScoreDoesNotReadIt()
    {
        var svc = Src("Kor.Operations.Business", "Analytics", "EmployeePerformanceService.cs");
        Assert.Contains("p.HoursIncomplete, InTypicalPool(p));", svc);
        Assert.Equal(2, svc.Split("InTypicalPool(").Length - 1);   // its definition and the working line: no score reads it
        Assert.DoesNotContain("InTypicalPool", Src("Kor.Operations.Business", "Analytics", "ContributionModel.cs"));
    }

    // ── P1 ──
    [Fact]
    public void P1_Duration_RunsFromTheFirstToTheLastWorkDate_NotDelteksOpenAndClose()
    {
        // 31030-01: Deltek's close date equals its open date; hours from Sep 2022 to Feb 2025.
        var open = new DateTime(2022, 9, 1);
        var job = new HistoricalProjectRow { Wbs1 = "31030-01", OpenDate = open, CloseDate = open, Fee = 290_000,
            FirstWorkDate = new DateTime(2022, 9, 6), LastWorkDate = new DateTime(2025, 2, 28) };
        Assert.Equal("30 mo", job.DurationDisplay);
        Assert.Equal(290_000 / job.DurationMonths!.Value, job.FeePerMonth, 6);

        var none = new HistoricalProjectRow { Wbs1 = "X", OpenDate = open, CloseDate = open, Fee = 1_000 };
        Assert.Null(none.DurationMonths);
        Assert.Equal("\u2014", none.DurationDisplay);
        Assert.Equal(0, none.FeePerMonth);

        var oneDay = new HistoricalProjectRow { Wbs1 = "Y", Fee = 1_000, FirstWorkDate = open, LastWorkDate = open };
        Assert.Equal("<1 mo", oneDay.DurationDisplay);   // real work on one day is not "0 mo"
        Assert.Equal(1_000, oneDay.FeePerMonth);         // under a month counts as one month

        Assert.Equal(open, HistoricalProjectRow.Earliest(null, open));
        Assert.Equal(open, HistoricalProjectRow.Earliest(open.AddDays(3), open));
        Assert.Equal(open.AddDays(3), HistoricalProjectRow.Latest(open.AddDays(3), open));
        Assert.Null(HistoricalProjectRow.Latest(null, null));
    }

    [Fact]
    public void P1_TheQueryReadsTimesheetAndInvoiceDates_AndTheWordsSayWhatItIs()
    {
        var sql = Src("Kor.Operations.Business", "Analytics", "ProjectAnalyticsService.cs");
        Assert.Contains("THEN TransDate END) AS FirstTime,", sql);   // round 3, C4: of the lines that hold hours (pinned whole in Round3RulesTests)
        Assert.Contains("THEN TransDate END) AS LastTime", sql);
        Assert.Contains("SELECT WBS1, MIN(TransDate) AS FirstInv, MAX(TransDate) AS LastInv", sql);
        Assert.Contains("WHERE {BillingSql.IsInvoice()}", sql);
        Assert.Contains("FirstWorkDate = HistoricalProjectRow.Earliest(GetDate(r, 42), GetDate(r, 44))", sql);
        Assert.Contains("LastWorkDate = HistoricalProjectRow.Latest(GetDate(r, 43), GetDate(r, 45))", sql);
        // 42 to 45 are the four columns after LaborRowsBeforeTimesheets (41), in this order.
        Assert.Contains("AS LaborRowsBeforeTimesheets,\n    labor.FirstTime, labor.LastTime, invDates.FirstInv, invDates.LastInv", sql.Replace("\r\n", "\n"));

        var xaml = Src("Kor.Operations.App", "PMTools", "HistoricalAnalyticsWindow.xaml");
        Assert.DoesNotContain("Open to Close date", xaml);
        Assert.Contains("first to its last timesheet or invoice date", xaml);
        Assert.DoesNotContain("project open to close", Src("Kor.Operations.App", "PMTools", "HistoricalAnalyticsHelpWindow.xaml"));
    }

    // ── P2 ──
    [Fact]
    public void P2_NoBudget_ShowsADash_NotZeroPercent()
    {
        var noBudget = new FinancialsProjectRow { Wbs1 = "01195-05", EngHrs = 27, DraftHrs = 4 };
        var eng = UtilizationRow.FromProject(noBudget);
        var draft = DraftUtilizationRow.FromProject(noBudget);
        Assert.False(eng.HasBudget);
        Assert.Equal("\u2014", eng.PercentEngUsedText);
        Assert.Equal("\u2014", draft.PercentDraftUsedText);

        var budgeted = UtilizationRow.FromProject(new FinancialsProjectRow { Wbs1 = "1", EngHrs = 50, EngBudget = 200 });
        Assert.Equal(0.25.ToString("P1", CultureInfo.CurrentCulture), budgeted.PercentEngUsedText);
        // A budgeted job with no hours yet is a real 0.0%.
        Assert.Equal(0.0.ToString("P1", CultureInfo.CurrentCulture), UtilizationRow.FromProject(new FinancialsProjectRow { Wbs1 = "2", EngBudget = 200 }).PercentEngUsedText);
    }

    [Fact]
    public void P2_BothCapacityGrids_OnBothScreens_BindTheText_AndTheDictionarySaysWhy()
    {
        foreach (var file in new[] { new[] { "Kor.Operations.App", "Financials", "FinancialsWindow.xaml" }, new[] { "Kor.Operations.App", "PMTools", "PmCapacityWindow.xaml" } })
        {
            var xaml = Src(file);
            Assert.DoesNotContain("Binding PercentEngUsed,", xaml);
            Assert.DoesNotContain("Binding PercentDraftUsed,", xaml);
            Assert.Contains("Binding=\"{Binding PercentEngUsedText}\" SortMemberPath=\"PercentEngUsed\"", xaml);
            Assert.Contains("Binding=\"{Binding PercentDraftUsedText}\" SortMemberPath=\"PercentDraftUsed\"", xaml);
        }
        var defs = FinancialMetricDefinitions.Definitions;
        Assert.DoesNotContain("(no fee)", defs["PmTools_DeliveryRisk"].Description);
        Assert.Contains("A dash when the job has no engineering budget", defs["PmTools_EngPercent"].Description);
        Assert.Contains("A dash when the job has no drafting budget", defs["PmTools_DraftPercent"].Description);
    }

    // ── P14 ──
    private static string Arrow(params double[] sixMonths)
    {
        var m = new double[12];
        Array.Copy(sixMonths, m, 6);
        return PartnerFinancialsFlatRow.Header("P", 1, m, 0, 5, 6).TrendArrow;
    }

    [Fact]
    public void P14_ACreditIsANumber_NothingToACreditIsDown_AndBackIsUp()
    {
        Assert.Equal("Down", Arrow(0, 0, 0, 0, 0, -900));          // nothing to a credit
        Assert.Equal("Up", Arrow(0, -900, 0, 0, 0, 0));            // a credit to nothing
        Assert.Equal("Down", Arrow(0, -300, 0, 0, -900, 0));       // to a larger credit
        Assert.Equal("Up", Arrow(0, -900, 0, 0, -300, 0));         // to a smaller credit
        Assert.Equal("Up", Arrow(-300, 0, 0, 300, 0, 0));          // a credit to billing
        // Unchanged for ordinary billing.
        Assert.Equal("->", Arrow(100, 100, 100, 100, 100, 100));
        Assert.Equal("->", Arrow(100, 100, 100, 104, 100, 100));
        Assert.Equal("Up", Arrow(100, 100, 100, 120, 100, 100));
        Assert.Equal("Down", Arrow(100, 100, 100, 80, 100, 100));
        Assert.Equal("Up", Arrow(0, 0, 0, 100, 0, 0));
        Assert.Equal("Down", Arrow(100, 0, 0, 0, 0, 0));
        Assert.Equal("->", Arrow(0, 0, 0, 0, 0, 0));
        Assert.Contains("from nothing to a credit is Down, from a credit to nothing is Up, a larger credit is Down and a smaller one is Up",
            FinancialMetricDefinitions.Definitions["BM_TrendArrow"].Description);
    }

    // ── P6 ──
    [Fact]
    public void P6_TheTrendSentence_ShowsTheChangeAndTheBandToOneDecimal()
    {
        // Live: "A change of -3 points is bigger than the normal wobble (±3)". The rule is strict; the rounding hid it.
        var r = new EmployeeSummaryRow { GradeRole = "Engineering", BillableEarlierVsTypical = 101.4, BillableRecentVsTypical = 98.1, TrendBand = 2.9, BillableTrend = "Slipping" };
        Assert.Contains("A change of -3.3 points is bigger than the normal wobble (±2.9), so it is Slipping.", r.BillableTrendExplained);
        var s = new EmployeeSummaryRow { GradeRole = "Engineering", BillableEarlierVsTypical = 100, BillableRecentVsTypical = 102.6, TrendBand = 2.9, BillableTrend = "Steady" };
        Assert.Contains("A change of 2.6 points is within the normal wobble (±2.9), so it is Steady.", s.BillableTrendExplained);
        Assert.Contains("Math.Abs(change) <= band ? Steady", Src("Kor.Operations.Business", "Analytics", "EmployeeTrend.cs"));   // strictly bigger, or Steady
        Assert.Contains("the normal wobble (±{band:0.0} points)", Src("Kor.Operations.App", "PMTools", "HistoricalAnalyticsViewModel.cs"));
    }

    // ── The words (P3, P4, P5, P8, P10, P11, P12, P13) ──
    private static string Def(string key) => FinancialMetricDefinitions.Definitions[key].Description;

    [Fact]
    public void P3_TheMultiplierSaysWhatItIs_AndNothingAboutProfitOrCoveringLabour()
    {
        var d = Def("ProjectMultiplier");
        Assert.Contains("Billed fee over direct labour cost", d);
        Assert.Contains("Overhead and supplier costs still come out of what was billed", d);
        foreach (var gone in new[] { "covering the labor", "no real profit", "losing money", "treading water", "leaves profit", "third dollar" })
            Assert.DoesNotContain(gone, d);
        Assert.DoesNotContain("leaving the third as actual profit", Def("Exec_NetProfit"));
        Assert.DoesNotContain("leaving ~1/3 of NSR as actual profit", Src("Kor.Operations.Mcp", "Ai", "AskService.cs"));
    }

    [Fact]
    public void P4_TheMeetingRatesTip_SaysTheDefaultIsFeeOverTheTargetRate()
    {
        var xaml = Src("Kor.Operations.App", "PMTools", "WorkloadMeetingWindow.xaml");
        Assert.DoesNotContain("Budget estimation uses peer-based matching", xaml);
        Assert.Contains("The default: Budget = Fee ÷ Target $/hr", xaml);
        Assert.Contains("used only when it is chosen under Budget assumptions", xaml);
    }

    [Fact]
    public void P5_P13_P8_TheAnalyticsWords()
    {
        var vm = Src("Kor.Operations.App", "PMTools", "HistoricalAnalyticsViewModel.cs");
        Assert.DoesNotContain("first bill posted in Deltek", vm);
        Assert.DoesNotContain("posted billing only", vm);
        Assert.Contains("Every invoice counts, whether or not Deltek has posted its month", vm);
        Assert.DoesNotContain("how much their jobs earn per hour", vm);           // P13
        Assert.Contains("their estimated effect on what their jobs bill per hour for their size", vm);
        Assert.DoesNotContain("\"PERFORMANCE GRADE", vm);                          // P8
        Assert.DoesNotContain("$\"GRADE: ", vm);
        Assert.Contains("JOBS MANAGED GRADE: {row.PerformanceGrade}", vm);
        Assert.Contains("OWN WORK GRADE: {row.ProductivityScore:N0}", vm);
        Assert.Contains("Header=\"Own Work Grade\" Binding=\"{Binding ProductivityGrade}\"", Src("Kor.Operations.App", "PMTools", "HistoricalAnalyticsWindow.xaml"));
    }

    [Fact]
    public void P8_TheGradePagesClaims_AreSaidOfTheOwnWorkGrade_AndTheOtherGradeIsNamed()
    {
        var all = string.Join("\n", GradeTrust.Points.Concat(GradeTrust.ShortPoints));
        Assert.DoesNotContain("It is the same rule for everyone.", all);
        Assert.Contains("On this grade it is the same rule for everyone.", all);
        Assert.Contains("Anything that failed these tests is left out of it", all);
        Assert.Contains(GradeTrust.Points, p => p.Contains("60% of the jobs managed grade rests on hours against the estimate"));
        Assert.Contains(GradeTrust.ShortPoints, p => p.Contains("jobs managed grade") && p.Contains("does rest on hours against the estimate"));
        Assert.Contains("own work grade", GradeTrust.MeasuredOn);
        // 30% delivery + 30% estimation is what the rule holds.
        var scoring = Src("Kor.Operations.Business", "Analytics", "PerformanceScoring.cs");
        Assert.Contains("Math.Clamp(row.DeliveryHealthScore, 0, 100) * 0.30 +", scoring);
        Assert.Contains("Math.Clamp(row.EstimationAccuracyScore, 0, 100) * 0.30 +", scoring);
        foreach (var tool in new[] { "PmPerformanceTool.cs", "DmPerformanceTool.cs" })
            Assert.Contains("This is the JOBS MANAGED grade", Src("Kor.Operations.Mcp", "Tools", tool));
        Assert.Contains("OWN WORK grade", Src("Kor.Operations.Mcp", "Tools", "EmployeePerformanceTool.cs"));
        Assert.Contains("TWO GRADES, NAMED APART", Src("Kor.Operations.Mcp", "Ai", "AskService.cs"));
    }

    [Fact]
    public void P10_TheBadDebtNote_IsOnThePnl_ItsExport_TheTile_TheDictionary_AndTheTools()
    {
        var note = FinancialCaveats.BadDebtNote;
        Assert.Equal("Bad debt: KOR books its allowance for doubtful accounts once a year, in a December journal entry (account 7930, Bad Debt Expense, against account 1205), so the months of a year in progress carry none and their Net Income is before it. " +
                     "The last entry as read on 21 December 2026, December 2025: $251,734 plus US$194,166. Account 6930, also named Bad Debt Expense, holds smaller entries in other months.", note);
        Assert.Contains("{x:Static finb:FinancialCaveats.BadDebtNote}", Src("Kor.Operations.App", "Financials", "GlProfitLossView.xaml"));
        Assert.Contains("new List<string> { FinancialCaveats.BadDebtNote, ", Src("Kor.Operations.App", "Financials", "PnlPresenterParts.cs"));
        // The tile's drill-in says it in its definition (below), and no longer a second time in its caption (row 10707).
        Assert.DoesNotContain("+ FinancialCaveats.BadDebtNote", Src("Kor.Operations.App", "Financials", "ExecutiveSummaryService.cs"));
        Assert.Contains(note, Def("GlPnL_NetIncomePeriod"));
        Assert.Contains(note, Def("Exec_GlNetIncome"));
        foreach (var tool in new[] { "GlPnLTool.cs", "BilledPnLTool.cs" })
            Assert.Contains("badDebtNote = FinancialCaveats.BadDebtNote", Src("Kor.Operations.Mcp", "Tools", tool));
    }

    [Fact]
    public void P11_ReceivablesIncludeGst_IsSaidOnArDsoAndTheRatio()
    {
        Assert.Contains(FinancialCaveats.ArIncludesGst, Def("Exec_ArOutstanding"));
        Assert.Contains(FinancialCaveats.ArIncludesGst, Def("Exec_Dso"));
        var exec = Src("Kor.Operations.App", "Financials", "ExecutiveSummaryService.cs");
        Assert.Contains("The balances include the GST on the invoices; billings do not.", exec);
        Assert.Contains("AR includes GST and billed does not, so this reads higher by the tax.", exec);
        Assert.Contains("Header=\"AR/Invoiced\" Binding=\"{Binding ArVsBilledText}\" Width=\"105\" ToolTipService.ToolTip=\"{x:Static finb:FinancialCaveats.ArIncludesGst}\"", Src("Kor.Operations.App", "Financials", "MetricDetailWindow.xaml"));
        Assert.Contains("AR INCLUDES GST", Src("Kor.Operations.Mcp", "Ai", "AskService.cs"));
        // Q8 (round 3): and on the Clients page's receivables tooltips, the short form of the same sentence.
        foreach (var tip in new[] { ArWording.HeadlineTip, ArWording.ClientColumnTip, ArWording.ClientTip, ArWording.AgedTip, ArWording.ProjectColumnTip })
            Assert.EndsWith("The balances include the GST on the invoices; billings do not.", tip);
        // Why it is so, in code: billings read the five revenue accounts, which leaves the tax line out.
        Assert.Equal("'4001', '4003', '4210', '4220', '4240'", BillingSql.InvoiceAccountList);
    }

    [Fact]
    public void P12_UtilizationMeansTheBillableShare_AndTheStaffFigureHasItsOwnName()
    {
        Assert.Equal("Hours vs Target %", FinancialMetricDefinitions.Definitions["StaffUtil_UtilizationPct"].DisplayName);
        Assert.Contains("It is NOT utilization", Def("StaffUtil_UtilizationPct"));
        Assert.Equal("Hours vs Target Status", FinancialMetricDefinitions.Definitions["StaffUtil_Status"].DisplayName);
        Assert.Contains("Billable charged hours divided by total charged hours", Def("Exec_Utilization30"));
        var xaml = Src("Kor.Operations.App", "PMTools", "StaffUtilizationWindow.xaml");
        Assert.DoesNotContain("Text=\"Utilization %\"", xaml);
        Assert.DoesNotContain("Text=\"Utilization:\"", xaml);
        Assert.Contains("Text=\"Hours vs Target %\"", xaml);
        Assert.Contains("Binding=\"{Binding UtilizationPct, StringFormat={}{0:P0}, TargetNullValue=—}\"", xaml);   // labels only: the figure is not touched
        Assert.DoesNotContain("Avg utilization {2}", Src("Kor.Operations.App", "PMTools", "StaffUtilizationWindow.AiContext.cs"));
        Assert.DoesNotContain("NOT its Utilization % column", Src("Kor.Operations.Mcp", "Ai", "AskService.cs"));
    }
}
