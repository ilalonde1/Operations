#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Kor.Operations.App.Crm;
using Kor.Operations.App.Options;
using Kor.Operations.Financials;
using Kor.Operations.PMTools;
using Xunit;
using PartnerRow = Kor.Operations.Financials.BilledFinancialsService.PartnerBilledRevenueRow;

namespace Kor.Operations.App.Tests.Financials.DeltekProof;

/// <summary>
/// The app-side readers added to the live proof for the registry (row 10473), run on made-up rows, so a renamed member or a changed
/// wording is found here and not in a live run. COVERS: that each reader reaches the screen's own member and reads its text.
/// DOES NOT COVER: the amounts (the live proof compares them) or the SQL those members run.
/// </summary>
public sealed class AddedCasesOfflineTests
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    [Fact]
    public void TheDetailPage_IsRead()
    {
        var f = new Figures();
        var row = new FinancialsProjectRow { Wbs1 = "30001-01", Pm = "Pat", Fee = 100, EngHrs = 200, EngBudget = 100, DraftHrs = 10, DraftBudget = 100, FeeBilled = 0, TotalInspections = 12, InspectionAllowance = InspectionAllowanceRules.Classify(new decimal?[] { 10 }) };
        AppFigures.OverviewDetails(f, "Hot list", new FinancialsSnapshot { Rows = { row } });
        double V(string g) => f.Groups["1 Overview / Hot list / " + g]["30001-01"];
        Assert.Equal(1, V("detail Burn Risk flag [n]"));
        Assert.Equal(1, V("detail Over Budget flag [n]"));
        Assert.Equal(0, V("detail Billed past the original fee flag [n]"));
        Assert.Equal(10, V("detail Inspections included [n]"));
        Assert.Equal(-2, V("detail Inspections left [n]"));
        Assert.Equal(new[] { "30001-01/1 = Delivery Risk", "30001-01/2 = engineering over budget" }, f.Groups["1 Overview / Hot list / detail Risk Drivers listed [n]"].Keys.OrderBy(k => k, StringComparer.Ordinal));
        Assert.Contains("30001-01 = Pat", f.Groups["1 Overview / Hot list / grid Project Manager [n]"].Keys);
    }

    [Fact]
    public void ThePartnerRow_AndCharts_AreRead()
    {
        var year = DateTime.Today.Year - 1;
        var vm = new PartnerFinancialsViewModel(new BilledFinancialsService(new DeltekOdbcOptions(), new FinancialsOptions()), new FinancialsOptions());
        typeof(PartnerFinancialsViewModel).GetField("_selectedYear", Any)!.SetValue(vm, year);
        vm.ApplyRows(Enumerable.Range(1, 12).Select(m => new PartnerRow("E1", "Pat", "30001", "Project", year * 100 + m, "CAD", m * 1000m)).ToList());
        var f = new Figures();
        AppFigures.PartnerRowDetails(f, "p / ", "partner", vm.CombinedRows.Single(r => r.IsHeader), "Pat");
        AppFigures.PartnerCharts(f, "q / ", vm);
        Assert.Equal(1, f.Groups["p / partner trend arrow [n]"]["Pat"]);
        Assert.Equal(1, f.Groups["p / partner info, projects [n]"]["Pat"]);
        Assert.Equal(12, f.Groups["p / partner info, active months [n]"]["Pat"]);
        Assert.Equal(78000, f.Groups["q / chart, billed by partner [$]"]["Pat"]);
        Assert.Equal(12000, f.Groups["q / 60-month chart, by partner as shown [$0]"]["59/Pat"]);
    }

    [Fact]
    public void TheMembersReachedByName_Exist()
    {
        var w = RuntimeHelpers.GetUninitializedObject(typeof(StaffHoursDetailWindow));
        foreach (var field in new[] { "_staff", "_odbcOptions" }) Assert.NotNull(typeof(StaffHoursDetailWindow).GetField(field, Any));
        typeof(StaffHoursDetailWindow).GetField("_staff", Any)!.SetValue(w, new StaffUtilizationRow());
        Assert.Equal(typeof(List<ProjectDetailRow>), typeof(StaffHoursDetailWindow).GetMethod("LoadProjectRows", Any)!.ReturnType);
        Assert.Equal(typeof(List<WeekDetailRow>), typeof(StaffHoursDetailWindow).GetMethod("LoadWeekRows", Any)!.ReturnType);
        Assert.Equal(typeof((int, decimal, DateTime?)), typeof(DeltekClientContextService).GetMethod("LoadProjectAggregate", Any)!.ReturnType);
        Assert.Equal(5, typeof(DeltekClientContextService).GetMethod("LoadCompanyFacts", Any)!.GetParameters().Length);
        var f = new Figures();
        AppFigures.StaffDetails(f, "s / ", new StaffUtilizationRow { EmployeeId = "E1", Trend = "↓", Status = "Low" });
        Assert.Equal(-1, f.Groups["s / Trend arrow [n]"]["E1"]);
        Assert.Contains("E1 = Low", f.Groups["s / Status [n]"].Keys);
    }
}
