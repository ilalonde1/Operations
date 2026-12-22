#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using ClosedXML.Excel;
using Kor.Operations.App.Tests.PMTools;
using Kor.Operations.Financials;
using Kor.Operations.PMTools;
using Xunit;

namespace Kor.Operations.App.Tests.Financials;

/// <summary>
/// Round 3 (21 Dec 2026), the rule faults of the accountant (C) and the partner (Q), each on made-up rows or on the source text.
/// COVERS: Duration's SQL and the proof's own rule (C4); hours left, hours over and no-budget jobs on the Overview, PM Capacity
/// and the Workload Meeting rows, Team-Days and % Hours Spent (C5, Q4, Q5); the name on each over-budget count (Q7); the Risk
/// the Overview workbook writes (Q3); the notifications of the Clients tiles (Q1).
/// DOES NOT COVER: the amounts on live data (the live proof compares them), the XAML bindings' layout, or the PDF and /ask texts.
/// A same-class fault it would NOT catch: a new screen that sums RemainingEngHours itself instead of using HoursLeftOver.
/// </summary>
public sealed class Round3RulesTests
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    private static string Source(params string[] parts)
    {
        var repo = new DirectoryInfo(AppContext.BaseDirectory);
        while (repo is not null && !Directory.Exists(Path.Combine(repo.FullName, "Kor.Operations.Business"))) repo = repo.Parent;
        return File.ReadAllText(Path.Combine(new[] { repo!.FullName }.Concat(parts).ToArray()));
    }

    // J1: 150 h left on engineering, 20 left on drafting. J2: 60 h over on engineering, 10 over on drafting. J3: no budget, 70 h spent.
    private static List<FinancialsProjectRow> ThreeJobs() => new()
    {
        new() { Wbs1 = "1", Name = "Job 1", Pm = "Pat", Org = "CAD", Fee = 1000, EngBudget = 200, EngHrs = 50, DraftBudget = 100, DraftHrs = 80 },
        new() { Wbs1 = "2", Name = "Job 2", Pm = "Pat", Org = "CAD", Fee = 1000, EngBudget = 100, EngHrs = 160, DraftBudget = 50, DraftHrs = 60 },
        new() { Wbs1 = "3", Name = "Job 3", Pm = "Lee", Org = "CAD", Fee = 1000, EngBudget = 0, EngHrs = 50, DraftBudget = 0, DraftHrs = 20 },
    };

    // ── C4 ──
    [Fact]
    public void C4_Duration_CountsOnlyTimesheetLinesThatHoldHours()
    {
        var sql = Source("Kor.Operations.Business", "Analytics", "ProjectAnalyticsService.cs");
        const string hours = "COALESCE(RegHrs,0)+COALESCE(OvtHrs,0)+COALESCE(SpecialOvtHrs,0) <> 0";
        Assert.Contains($"MIN(CASE WHEN {hours} THEN TransDate END) AS FirstTime", sql, StringComparison.Ordinal);
        Assert.Contains($"MAX(CASE WHEN {hours} THEN TransDate END) AS LastTime", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("MIN(TransDate) AS FirstTime", sql, StringComparison.Ordinal);
        // the proof's own side, from the raw rows
        var own = Source("Kor.Operations.App", "Kor.Transmittals.App.Tests", "Financials", "DeltekProof", "Independent.People.cs");
        Assert.Contains("var worked = byJob[k].Where(t => t.Date.HasValue && t.Hours != 0)", own, StringComparison.Ordinal);
        Assert.Contains("a timesheet date with hours", HistoricalProjectRow.DurationRule, StringComparison.Ordinal);
    }

    // ── C5, Q4, Q5 ──
    [Fact]
    public void C5_TeamDays_AreHoursLeftOnly_AndPercentSpentIsOnBudgetedJobs()
    {
        var h = FinancialsHeadlineCalculator.Compute(ThreeJobs(), 1.0, productionHeadcount: 4);
        Assert.Equal(170, h.HoursLeft, 6);            // J1: 300 budget less 130 spent
        Assert.Equal(70, h.HoursOver, 6);             // J2: 220 spent on 150
        Assert.Equal(1, h.JobsWithNoBudget);
        Assert.Equal(170 / 7.5 / 4, h.TeamDaysRemaining, 6);      // it was (170 - 70) / 7.5 / 4
        Assert.Equal(350.0 / 450.0, h.PercentHoursSpent, 6);      // J3's 70 h have no budget to be a share of; it was 420 / 450
        Assert.Equal(420, h.HoursSpent, 6);                         // the hours tile is still every job's hours
    }

    [Fact]
    public void Q4_PmCapacity_ShowsHoursLeftAndOverApart_AndNoBudgetJobsInNeither() => UiThread.Run(async _ =>
    {
        var snap = new FinancialsSnapshot { RefreshedAt = DateTimeOffset.Now, UsdToCadRate = 1.36, Rows = ThreeJobs(), Headline = new() { Projects = 3 } };
        var vm = AdversarialRound1StateTests.PmTools(_ => Task.FromResult(snap));
        vm.ShowWatchlistOnly = false;
        await vm.ReloadAsync(true);
        object? Get(object o, string name) => o.GetType().GetProperty(name, Any)?.GetValue(o);
        Assert.Equal(150.0, vm.TotalEngHoursRemaining, 6);       // it was 150 - 60 - 50 = 40
        Assert.Equal(20.0, vm.TotalDraftHoursRemaining, 6);      // it was 20 - 10 - 20 = -10
        Assert.Equal(60.0, Get(vm, "TotalEngHoursOver"));
        Assert.Equal(10.0, Get(vm, "TotalDraftHoursOver"));
        Assert.Equal("left on 1 job, over on 1; 1 job has no engineering budget and is in neither", Get(vm, "EngHoursLeftOverNote"));
        Assert.Equal("left on 1 job, over on 1; 1 job has no drafting budget and is in neither", Get(vm, "DraftHoursLeftOverNote"));
        // The Workload Meeting's rows and the workbooks: a job with no budget has nothing remaining and is not "over".
        var none = vm.ProjectRows.Single(r => r.Wbs1 == "3");
        Assert.Equal("no budget", Get(none, "RemainingEngText"));
        Assert.Equal("no budget", Get(none, "RemainingDraftText"));
        Assert.Equal("-60.0", Get(vm.ProjectRows.Single(r => r.Wbs1 == "2"), "RemainingEngText"));
        Assert.Equal("150.0", Get(vm.ProjectRows.Single(r => r.Wbs1 == "1"), "RemainingEngText"));
    }, timeoutSeconds: 60);

    [Fact]
    public void Q5_TheHoursTexts_SayEngineeringPlusDrafting_AndThatNothingIsNetted()
    {
        var core = Source("Kor.Operations.App", "Financials", "MetricDefinitions", "Definitions.Core.cs");
        Assert.DoesNotContain("(hours left minus hours over)", core, StringComparison.Ordinal);
        Assert.DoesNotContain("(hoursLeft - hoursOver)", core, StringComparison.Ordinal);
        Assert.DoesNotContain("Portion of planned engineering hours already used.", core, StringComparison.Ordinal);
        Assert.Contains("engineering plus drafting hours spent on the jobs that have a budget", core, StringComparison.Ordinal);
        var pm = Source("Kor.Operations.App", "Financials", "MetricDefinitions", "Definitions.PmTools.cs");
        Assert.DoesNotContain("Negative values indicate over-budget projects. Summed", pm, StringComparison.Ordinal);
    }

    // ── Q7 ──
    [Fact]
    public void Q7_EveryOverBudgetCount_NamesWhatItCounts()
    {
        var h = FinancialsHeadlineCalculator.Compute(ThreeJobs(), 1.0);
        Assert.Equal("engineering plus drafting: left on 1 job, over on 1; 1 job has no budget and is in neither", h.HoursLeftOverNote);
        var exec = Source("Kor.Operations.App", "Financials", "ExecutiveSummaryService.cs");
        Assert.DoesNotContain("? $\"Top: {string.Join(\", \", top3)}", exec, StringComparison.Ordinal);                 // the count with no name on it
        Assert.True(exec.Split("OverBudgetNames.Engineering").Length - 1 >= 3, "the KPI (with and without jobs) and the alert name the engineering budget from one place");
        Assert.Contains("OverBudgetNames.Engineering", Source("Kor.Operations.App", "Financials", "MetricDefinitions", "Definitions.Executive.cs"), StringComparison.Ordinal);
    }

    // ── Q3 ──
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Q3_TheOverviewWorkbook_WritesTheDeliveryRiskTheScreenShows(bool engineering)
    {
        // hours far ahead of billing: Critical on screen, while the hours-against-budget colour of the row is another thing
        var jobs = new[]
        {
            new FinancialsProjectRow { Wbs1 = "A", Name = "A", Org = "CAD", Fee = 100_000, EngBudget = 100, EngHrs = 80, DraftBudget = 100, DraftHrs = 80 },
            new FinancialsProjectRow { Wbs1 = "B", Name = "B", Org = "CAD", Fee = 100_000, FeeBilled = 90_000, EngBudget = 100, EngHrs = 10, DraftBudget = 100, DraftHrs = 10 },
        };
        var eng = jobs.Select(UtilizationRow.FromProject).ToList();
        var draft = jobs.Select(DraftUtilizationRow.FromProject).ToList();
        var shown = engineering ? eng.ToDictionary(r => r.Wbs1, r => r.ConfidenceDisplay) : draft.ToDictionary(r => r.Wbs1, r => r.ConfidenceDisplay);
        Assert.NotEqual(engineering ? eng[0].RiskStatus : draft[0].RiskStatus, shown["A"]);   // the two differ on this row, so the test can tell them apart
        var path = Path.Combine(Directory.CreateTempSubdirectory("fin-r3-").FullName, "u.xlsx");
        try
        {
            FinancialsWindow.WriteUtilizationWorkbook(path, engineering ? eng : null, engineering ? null : draft, 1.36, PmToolsExportService.Basis(true, 2, 1.36));
            using var wb = new XLWorkbook(path);
            var ws = wb.Worksheet(1);
            var headers = ws.Row(3).CellsUsed().ToDictionary(c => c.GetString(), c => c.Address.ColumnNumber);
            Assert.DoesNotContain("Risk", headers.Keys);
            foreach (var (wbs1, risk) in shown)
                Assert.Equal(risk, ws.Cell(ws.Column(2).CellsUsed().First(c => c.GetString() == wbs1).Address.RowNumber, headers["Delivery Risk"]).GetString());
        }
        finally { Directory.Delete(Path.GetDirectoryName(path)!, true); }
    }

    /// <summary>No workbook writer works out a risk of its own: it writes the text the row already carries for the screen.</summary>
    [Fact]
    public void Q3_NoExport_ComputesARiskOfItsOwn()
    {
        foreach (var file in new[] { new[] { "Kor.Operations.App", "Financials", "FinancialsWindow.xaml.cs" }, new[] { "Kor.Operations.App", "PMTools", "PmToolsExportService.cs" },
                                     new[] { "Kor.Operations.App", "Financials", "FinancialsViewModel.cs" } })
        {
            var code = Source(file);
            if (!code.Contains("XLWorkbook", StringComparison.Ordinal)) continue;
            Assert.DoesNotContain("DeliveryConfidenceCalculator.Compute", code, StringComparison.Ordinal);
            Assert.DoesNotContain("DeliveryConfidenceCalculator.Calculate", code, StringComparison.Ordinal);
            Assert.DoesNotMatch(@"\.Value\s*=\s*\w+\.RiskStatus", code);
            Assert.DoesNotMatch(@"=>\s*""(Critical|At Risk|Watch)""", code);
        }
    }

    // ── Q1 ──
    /// <summary>Every figure of the Clients tiles worked out from the client rows is notified when the rows are loaded.</summary>
    [Fact]
    public void Q1_EveryClientsFigure_IsNotifiedAfterTheLoad()
    {
        var code = Source("Kor.Operations.App", "Financials", "FinancialsViewModel.cs");
        var figures = typeof(FinancialsViewModel).GetProperties(BindingFlags.Instance | BindingFlags.Public)
            .Where(p => p.Name.StartsWith("Clients", StringComparison.Ordinal) && !p.CanWrite && p.PropertyType != typeof(System.Windows.Input.ICommand)).Select(p => p.Name).ToList();
        Assert.Contains("ClientsWithValuedJobCount", figures);
        var silent = figures.Where(n => !code.Contains($"OnPropertyChanged(nameof({n}))", StringComparison.Ordinal)).ToList();
        Assert.True(silent.Count == 0, $"{silent.Count} of {figures.Count} Clients figures are never notified: " + string.Join(", ", silent));
    }
}
