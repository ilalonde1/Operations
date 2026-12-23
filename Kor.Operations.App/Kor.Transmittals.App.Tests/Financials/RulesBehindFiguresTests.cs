#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Kor.Operations.Financials;
using Kor.Operations.PMTools;
using Xunit;

namespace Kor.Operations.App.Tests.Financials;

/// <summary>
/// Board row 10572 (22 Dec 2026), the rules behind figures: items 2, 6, 9 and 10.
/// COMPARES: (2) that the overhead rate carries one sentence saying it is an assumption not yet confirmed by accounting, with
/// the rate the books imply and what moves, in the four definitions of a job's and a client's profit and margin, in the
/// Analytics Cost and Margin tooltips, in every MCP tool that returns a job margin or its overhead (two), that the sentence
/// names 1.65 only as the rate "unless set otherwise", that each of the four definitions carries the supplier cost sentence
/// beside it, and that the rate itself is still 1.65;
/// (6) a new hire's weeks available on a period that holds the hire date, counted in working days, on the screen's rule and on
/// the live proof's own rule, when "New hire" is said, and the period average shown as a dash when the hire date leaves no
/// week for the hours: on the grid's binding, the detail window's summary and the built Ask AI text, whose status mix is
/// also checked to count the new hire;
/// (9) the client count line while the list is searched, and the mark on the Total Clients note; (10) the Overview's Draft%
/// and Eng% on a job with no budget, and that the grid binds those texts and still sorts on the figures.
/// DOES NOT COMPARE: a live Deltek read; how any of it is drawn; public holidays, which neither the 37.5 hour week nor this
/// rule knows; a period that does not hold the hire date (the year to date still divides calendar days by 7 for everyone);
/// hours booked before a hire date that falls inside the period; the Overview's own Profit and Margin columns, whose
/// tooltips are the two project definitions checked here.
/// A same-class fault it would NOT catch: another percent that divides by a budget of zero and shows 0%, on a grid this file
/// does not name; another figure that rests on the overhead rate on a screen with no tooltip, or one whose tooltip is written
/// in XAML and not taken from the dictionary (the PM and DM lists' and the workbooks' profit were not walked).
/// </summary>
public sealed class RulesBehindFiguresTests
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly string Root = XamlStaticResourceOrderTests.GetRepoRoot();

    private static string Src(params string[] parts) => File.ReadAllText(Path.Combine(new[] { Root }.Concat(parts).ToArray()));
    private static string Def(string key) => FinancialMetricDefinitions.Definitions[key].Description;

    private static string Caveat(string name)
    {
        var f = typeof(FinancialCaveats).GetField(name, Any);
        Assert.True(f is not null, $"FinancialCaveats.{name} is not on this code");
        return (string)f!.GetValue(null)!;
    }

    private static object? Prop(object target, string name)
    {
        var p = target.GetType().GetProperty(name, Any);
        Assert.True(p is not null, $"{target.GetType().Name}.{name} is not on this code");
        return p!.GetValue(target);
    }

    // ── 2: the overhead rate is an assumption, and the rate has not changed ───────────────────────────────
    [Fact]
    public void Item2_TheOverheadRate_IsMarkedAsAnAssumption_WhereAProfitRestsOnIt_AndIsStill165()
    {
        var a = Caveat("AssumeOverheadRate");
        Assert.StartsWith("Assumption, ", a);
        Assert.Contains(FinancialCaveats.NotConfirmed, a);
        Assert.Contains("1.65", a);
        Assert.Contains("about 1.10", a);
        Assert.Contains("1,183,450", a);   // 0.55 x 2,151,727.62, the direct labour cost of 12 months in the kept comparison of 21 December
        Assert.Contains("as read on 21 December 2026", a);
        Assert.DoesNotContain("today", a);
        Assert.DoesNotContain("Daler", a);   // no staff member is named in a note
        Assert.Equal(1_183_450, Math.Round(0.55 * 2_151_727.62));

        // The rate is a setting: the sentence names 1.65 as the rate unless set otherwise, and the short form names no rate of ours.
        Assert.Contains("(1.65 times its labour cost unless set otherwise)", a);
        Assert.Contains("At 1.10 in place of 1.65", a);
        Assert.Contains("the working was not kept", a);   // "about 1.10" is one reviewer's line, with nothing behind it on file
        Assert.DoesNotContain("1.65", Caveat("AssumeOverheadRateShort"));
        Assert.DoesNotContain("third", Caveat("AssumeOverheadRateShort"));

        foreach (var key in new[] { "ProjectProfit", "ProjectMargin", "Client_Profit", "Client_Margin" })   // Client_Margin is Client_Profit's share of the client's billing
        {
            Assert.Contains(a, Def(key));
            Assert.Contains(FinancialCaveats.AssumeSupplierCostOnJobs + "\n\n" + a, Def(key));   // each rests on supplier costs too, and says both
        }
        // The Analytics Margin column: its tooltip is the words it had, plus the short mark.
        Assert.Equal("Every invoice to date less labour, supplier costs and overhead: the Overview's Profit, by the same rule (the Overview's Margin is this as a percent of what was billed). CAD. A loss displays in red. " + Caveat("AssumeOverheadRateShort"),
            (string)typeof(HistoricalAnalyticsViewModel).GetField("MarginColumnTip", Any)?.GetValue(null)!);
        Assert.Contains("<Setter Property=\"ToolTip\" Value=\"{x:Static local:HistoricalAnalyticsViewModel.MarginColumnTip}\"/>", Src("Kor.Operations.App", "PMTools", "HistoricalAnalyticsWindow.xaml"));
        // The class, checked whole: a tool whose answer holds a job margin or its overhead carries the sentence (2 tools on 22 Dec).
        var tools = Directory.EnumerateFiles(Path.Combine(Root, "Kor.Operations.Mcp", "Tools"), "*.cs").Where(f => new[] { "marginPct =", "AllocatedOverhead" }.Any(x => File.ReadAllText(f).Contains(x, StringComparison.Ordinal))).Select(f => Path.GetFileName(f)!).OrderBy(f => f, StringComparer.Ordinal).ToList();
        Assert.Equal(new[] { "AtRiskProjectsTool.cs", "ProjectDetailTool.cs" }, tools);
        foreach (var tool in tools)
            Assert.Contains("FinancialCaveats.AssumeOverheadRate", Src("Kor.Operations.Mcp", "Tools", tool));

        // The Analytics cost tooltip names the rate, so it says the rate is an assumption.
        var note = new HistoricalProjectRow { LaborCost = 100, OverheadRate = 1.65 }.CostNote;
        Assert.Contains("(labour x 1.65)", note);
        Assert.Contains(Caveat("AssumeOverheadRateShort"), note);
        Assert.Contains(FinancialCaveats.NotConfirmed, Caveat("AssumeOverheadRateShort"));

        // No figure moves: the rate is what it was, in the code, the app's settings and the MCP server's.
        Assert.Equal(1.65, FinancialsOverheadRate.Default);
        Assert.Contains("<add key=\"Financials.PnL.OverheadRate\" value=\"1.65\" />", Src("Kor.Operations.App", "App.config"));
        Assert.Contains("\"PnLOverheadRate\": \"1.65\"", Src("Kor.Operations.Mcp", "appsettings.json"));
        Assert.Equal(-265, new HistoricalProjectRow { LaborCost = 100 }.Margin, 6);   // nothing billed, less 100 of labour, less 1.65 x 100
    }

    // ── 6: a new hire's availability is counted in working days ──────────────────────────────────────────
    private static StaffUtilizationRow Staff(StaffUtilizationPeriod period, DateTime asOf, double hours, DateTime? hired)
        => StaffUtilizationRow.Build(period, asOf, "E9999", "Example", weekHrs: 37.5, fourWkHrs: hours, periodRegHrs: hours, periodOvtHrs: 0,
            billableHrs: hours, leaveHrs: 0, projectCount: 1, periodLaborCost: 0, periodOvtCost: 0, hasEntries: true, hireDate: hired);

    [Fact]
    public void Item6_ANewHire_OnTheSecondFriday_HasTwoWeeksAvailable_Not117Percent()
    {
        var monday = new DateTime(2026, 12, 7);
        var secondFriday = new DateTime(2026, 12, 18);
        Assert.Equal(DayOfWeek.Monday, monday.DayOfWeek);
        var row = Staff(StaffUtilizationPeriod.Weeks12, secondFriday, 75, monday);   // ten days of 7.5 hours
        Assert.Equal(2.0, row.WeeksAvailable, 6);                // was 12 calendar days / 7 = 1.714
        Assert.Equal(1.0, row.UtilizationPct!.Value, 6);         // was 75 / 64.3 = 117%
        Assert.Equal(37.5, row.PeriodAvg, 6);                    // was 43.75
        // The Sunday after: still two weeks. A hire on a Wednesday, read that Friday: three days of five.
        Assert.Equal(2.0, Staff(StaffUtilizationPeriod.Weeks12, secondFriday.AddDays(2), 75, monday).WeeksAvailable, 6);
        Assert.Equal(0.6, Staff(StaffUtilizationPeriod.Weeks12, new DateTime(2026, 12, 11), 22.5, new DateTime(2026, 12, 9)).WeeksAvailable, 6);
        // Hired before the period, or with no hire date: the whole period, as before.
        Assert.Equal(12.0, Staff(StaffUtilizationPeriod.Weeks12, secondFriday, 450, new DateTime(2020, 1, 6)).WeeksAvailable, 6);
        Assert.Equal(12.0, Staff(StaffUtilizationPeriod.Weeks12, secondFriday, 450, null).WeeksAvailable, 6);
        // Whole weeks from the hire date give the same figure as before (20 weeks, to the day).
        Assert.Equal(20.0, Staff(StaffUtilizationPeriod.Options(secondFriday).Single(p => p.Days == 364), secondFriday, 750, secondFriday.AddDays(1 - 140)).WeeksAvailable, 6);

        Assert.Contains("working days", Def("StaffUtil_UtilizationPct"));
        Assert.Contains("working days", Def("StaffUtil_TwelveWkAvg"));

        // "New hire" is fewer than 5 working days since the hire date: on the Thursday of the first week, not on its Friday.
        Assert.Equal("New hire", Staff(StaffUtilizationPeriod.Weeks12, new DateTime(2026, 12, 10), 30, monday).Status);
        var firstFriday = Staff(StaffUtilizationPeriod.Weeks12, new DateTime(2026, 12, 11), 37.5, monday);
        Assert.Equal(1.0, firstFriday.WeeksAvailable, 6);
        Assert.Equal("High", firstFriday.Status);
        foreach (var key in new[] { "StaffUtil_UtilizationPct", "StaffUtil_Status" })
        {
            Assert.Contains("fewer than 5 working days since the hire date", Def(key));
            Assert.DoesNotContain("within the last week", Def(key));
        }
    }

    [Fact]
    public void Item6_TheLiveProofsOwnRule_CountsTheSameWeeks()
    {
        var independent = typeof(RulesBehindFiguresTests).Assembly.GetTypes().Single(t => t.FullName == "Kor.Operations.App.Tests.Financials.DeltekProof.Independent");
        var weeks = independent.GetMethod("StaffWeeks", Any);
        Assert.True(weeks is not null, "Independent.StaffWeeks is not on this code");
        double Own(DateTime today, int days, DateTime? hired) => (double)weeks!.Invoke(null, new object?[] { today, days, hired })!;
        foreach (var (today, days, hired) in new (DateTime, int, DateTime?)[]
                 {
                     (new DateTime(2026, 12, 18), 84, new DateTime(2026, 12, 7)), (new DateTime(2026, 12, 20), 84, new DateTime(2026, 12, 7)),
                     (new DateTime(2026, 12, 11), 84, new DateTime(2026, 12, 9)), (new DateTime(2026, 12, 22), 364, new DateTime(2026, 8, 3)),
                     (new DateTime(2026, 12, 22), 84, null), (new DateTime(2026, 12, 22), 84, new DateTime(2019, 1, 1)), (new DateTime(2026, 12, 22), 84, new DateTime(2027, 1, 4)),
                 })
        {
            var period = StaffUtilizationPeriod.Options(today).Single(p => p.Days == days);
            Assert.Equal(StaffUtilizationRow.WeeksEmployed(period, today, hired), Own(today, days, hired), 9);
        }
        Assert.Equal(2.0, Own(new DateTime(2026, 12, 18), 84, new DateTime(2026, 12, 7)), 9);
    }

    [Fact]
    public void Item6_HoursBeforeTheHireDate_ShowADashForTheAverage_NotZero()
    {
        var asOf = new DateTime(2026, 12, 18);
        var row = Staff(StaffUtilizationPeriod.Weeks12, asOf, 300, new DateTime(2027, 1, 4));   // the hire date is after every hour
        Assert.Equal(0, row.WeeksAvailable, 6);
        Assert.Equal(300, row.PeriodHrs, 6);
        Assert.Equal("—", (string)Prop(row, "PeriodAvgText")!);
        Assert.Equal("Avg: — hrs/wk", StaffHoursDetailWindow.BuildSummary(row).Split("   ·   ").Single(p => p.StartsWith("Avg:", StringComparison.Ordinal)));
        // A person with weeks available reads as before, and so does one with no hours at all.
        Assert.Equal("37.5", (string)Prop(Staff(StaffUtilizationPeriod.Weeks12, asOf, 450, null), "PeriodAvgText")!);
        Assert.Equal("0.0", (string)Prop(Staff(StaffUtilizationPeriod.Weeks12, asOf, 0, new DateTime(2027, 1, 4)), "PeriodAvgText")!);

        var xaml = Src("Kor.Operations.App", "PMTools", "StaffUtilizationWindow.xaml");
        Assert.Contains("<DataGridTextColumn Binding=\"{Binding PeriodAvgText}\" SortMemberPath=\"PeriodAvg\" Width=\"100\">", xaml);
        Assert.Contains("A dash: Deltek's hire date is after these hours", Def("StaffUtil_TwelveWkAvg"));
        // The Ask AI text is given the average as the grid shows it (it sent "avg 0.0 hrs/wk" for such a person).
        // Checked on the text itself: that person's line, and a person with weeks beside them. The status mix counts the new hire.
        var text = StaffUtilizationWindow.BuildContextText(new[] { row, Staff(StaffUtilizationPeriod.Weeks12, asOf, 450, null) }, loadedCount: 2);
        Assert.Equal("New hire", row.Status);
        Assert.Contains("Example | 12-Wk avg — hrs/wk | Hours vs target n/a (New hire)", text);
        Assert.Contains("Example | 12-Wk avg 37.5 hrs/wk | Hours vs target ", text);
        Assert.DoesNotContain("avg 0.0 hrs/wk", text);
        Assert.Contains("Status mix: 1 High / 0 Normal / 0 Low / 0 On leave / 1 New hire / 0 No time.", text);
    }

    // ── 9: the Clients tiles are for all clients, and the count line says so while the list is searched ──
    [Fact]
    public void Item9_WhileTheClientListIsSearched_TheCountLineSaysTheTilesCountAllClients()
    {
        var vm = FinancialsR3OverviewTests.NewVm(out _);
        vm.ClientRows.Add(new ClientRollupRow { ClientId = "A", ClientName = "Acme", ProjectCount = 2, LifetimeFee = 100 });
        vm.ClientRows.Add(new ClientRollupRow { ClientId = "B", ClientName = "Bravo", ProjectCount = 1, LifetimeFee = 50 });
        Assert.Equal("2 clients", vm.ClientCountDisplay);
        vm.ClientSearchText = "acme";
        Assert.Equal("1 client found by the search (the tiles count all 2 clients, not only those found)", vm.ClientCountDisplay);
        Assert.Equal(2, vm.ClientsTotalCount);          // the tiles do not follow the search
        Assert.Equal(150, vm.ClientsLifetimeFee, 6);
        vm.ClientSearchText = " ";
        Assert.Equal("2 clients", vm.ClientCountDisplay);
    }

    [Fact]
    public void Item9_TheClientsLeftOut_AreMarkedAsAnAssumption_OnTheTotalClientsTile()
    {
        var a = Caveat("AssumeClientsWithNothingNotCounted");
        Assert.StartsWith("Assumption, not yet confirmed by the partners: ", a);
        Assert.Contains("no fee, billing or open AR", a);
        Assert.Contains("No dollar figure moves", a);
        var xaml = Src("Kor.Operations.App", "Financials", "FinancialsWindow.xaml");
        var line = Assert.Single(xaml.Split('\n'), l => l.Contains("{Binding ClientsLeftOutNote, Mode=OneWay}", StringComparison.Ordinal));
        Assert.Contains("ToolTip=\"{x:Static bus:FinancialCaveats.AssumeClientsWithNothingNotCounted}\"", line);
        // Under the note, which holds the count and is what it was, a line that is shown whenever the note is.
        Assert.StartsWith("1,137 of the 1,477 clients with a project in Deltek;", new ClientsLeftOut(340, 5867, 180).NotListedNote(1137));
        Assert.Equal("Leaving them out is an assumption, not yet confirmed by the partners.", Caveat("ClientsLeftOutMark"));
        var mark = Assert.Single(xaml.Split('\n'), l => l.Contains("{x:Static bus:FinancialCaveats.ClientsLeftOutMark}", StringComparison.Ordinal));
        Assert.Contains("Visibility=\"{Binding ClientsLeftOutNoteVisibility}\"", mark);
        Assert.Contains("ToolTip=\"{x:Static bus:FinancialCaveats.AssumeClientsWithNothingNotCounted}\"", mark);
    }

    // ── 10: the Overview's Draft% and Eng% on a job with no budget ───────────────────────────────────────
    [Fact]
    public void Item10_OverviewDraftAndEngPercent_AreADash_OnAJobWithNoBudget()
    {
        var none = new FinancialsProjectRow { EngHrs = 27, DraftHrs = 4 };   // no budget: the percents are 0 by SafeDiv
        Assert.Equal("—", (string)Prop(none, "EngPercentText")!);
        Assert.Equal("—", (string)Prop(none, "DraftPercentText")!);
        var some = new FinancialsProjectRow { EngBudget = 100, EngPercent = 0.45, DraftBudget = 50, DraftPercent = 0 };
        Assert.Equal(0.45.ToString("P0"), (string)Prop(some, "EngPercentText")!);
        Assert.Equal(0.0.ToString("P0"), (string)Prop(some, "DraftPercentText")!);   // a budget and no hours yet is a true 0%

        var xaml = Src("Kor.Operations.App", "Financials", "FinancialsWindow.xaml");
        Assert.Contains("<DataGridTextColumn Header=\"Draft%\" Binding=\"{Binding DraftPercentText}\" SortMemberPath=\"DraftPercent\" Width=\"90\"", xaml);
        Assert.Contains("<DataGridTextColumn Header=\"Eng%\" Binding=\"{Binding EngPercentText}\" SortMemberPath=\"EngPercent\" Width=\"90\"", xaml);
        Assert.DoesNotContain("{Binding DraftPercent, StringFormat", xaml);
        Assert.DoesNotContain("{Binding EngPercent, StringFormat", xaml);
        Assert.Contains("A dash: the job has no drafting budget.", xaml);
        Assert.Contains("A dash: the job has no engineering budget.", xaml);
    }
}
