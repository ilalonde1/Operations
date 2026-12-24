#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using ClosedXML.Excel;
using Kor.Operations.App.Options;
using Kor.Operations.App.PMTools;
using Kor.Operations.App.Tests.PMTools;
using Kor.Operations.Data;
using Kor.Operations.Financials;
using Kor.Operations.PMTools;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Kor.Operations.App.Tests.Financials;

/// <summary>
/// The third Codex review of Financials, package 5 (23 Dec 2026): the rows left open after commit ec95812e, one test or
/// more a row; docs/fin-review-evidence/third-review-package-5-2026-12-23.txt names each beside its row.
/// COMPARES: what each test's name says, on a built input. No test here reads Deltek or any database.
/// DOES NOT COMPARE: what a screen draws (the XAML is read as text where a row is about a binding or a header); whether
/// Deltek holds the input a row describes (the ledger marks those "not checked").
/// A same-class fault it would NOT catch: the same mistake on a screen that is not one of the PM Tools ones named here.
/// </summary>
public sealed class ThirdReviewPackage5RowsTests
{
    // ── Class K8: the one "has unposted billing" rule ──
    [Theory]
    [InlineData(20.0, true)]
    [InlineData(-20.0, true)]      // a pending credit counts: the fault of the nine inline copies
    [InlineData(0.0041, true)]
    [InlineData(-0.0041, true)]
    [InlineData(0.004, false)]     // the floor itself is not an amount
    [InlineData(-0.004, false)]
    [InlineData(0.0, false)]
    public void UnpostedBilling_Has_CountsAnAmountInEitherDirection_AboveTheFloor(double unposted, bool has)
    {
        Assert.Equal(has, UnpostedBilling.Has(unposted));
        Assert.Equal(has, UnpostedBilling.Has((double?)unposted));
        Assert.Equal(has, UnpostedBilling.Has((decimal)unposted));
        Assert.False(UnpostedBilling.Has((double?)null));
        Assert.Equal(0.004, AnalyticsThresholds.RoundingDollarFloor);   // the floor is the shared one, not a new literal
    }

    // ── Row 3-16, the PM row: 100 posted and a credit of 20 pending on a fee of 100 ──
    [Fact]
    public void UnpostedCredit_IsMarkedOnThePmRow()
    {
        var row = PmProjectRow.FromProject(new FinancialsProjectRow { Wbs1 = "1", Org = "CAD", Fee = 100, FeeBilled = 100, UnpostedFeeBilled = -20 }, 1.36);
        Assert.Equal(0.8, row.PercentBilledWithUnposted, 6);
        Assert.True(row.HasUnpostedBilling);   // the mark, and the "unposted" words of the AI context, follow this
    }

    private static string Src(params string[] path) => File.ReadAllText(Path.Combine(new[] { XamlStaticResourceOrderTests.GetRepoRoot() }.Concat(path).ToArray()));
    private static string Def(string key) => FinancialMetricDefinitions.Definitions[key].Description;
    private static PmProjectRow Pm(string wbs1, double fee = 1000, double billed = 0, double engBudget = 0, double engHrs = 0, double labour = 0, double earned = 0, string pm = "Lee")
        => PmProjectRow.FromProject(new FinancialsProjectRow { Wbs1 = wbs1, Name = "Job " + wbs1, Pm = pm, Org = "CAD", Fee = fee, FeeBilled = billed, EngBudget = engBudget, EngHrs = engHrs, EngLaborCost = labour, EarnedFee = earned }, 1.36);

    // ── Row 3-26: +8 and -8 hours on two jobs ──
    [Fact]
    public void ZeroNetPeriod_SharesAreDashes()
    {
        Assert.Null(ProjectDetailRow.ShareOf(8, 0));
        Assert.Null(ProjectDetailRow.ShareOf(-8, 1e-13));   // what +8.1 - 8.1 can leave
        Assert.Null(ProjectDetailRow.ShareOf(8, -4));
        Assert.Equal(0.25, ProjectDetailRow.ShareOf(10, 40));
        Assert.Contains("{Binding PctOfTotal, StringFormat={}{0:P0}, TargetNullValue=\u2014}", Src("Kor.Operations.App", "PMTools", "StaffHoursDetailWindow.xaml"), StringComparison.Ordinal);
        Assert.Contains("A dash when the period's hours net to zero", Def("StaffUtil_PctOfTotal"), StringComparison.Ordinal);
    }

    /// <summary>Reads the query's text: the job count takes a job's net hours over the same dates and lines. What the server answers is not read here.</summary>
    [Fact]
    public void AJobWhoseHoursNetToZero_IsNotCounted_AsTheDetailDoesNotListIt()
    {
        var sql = StaffUtilizationWindow.UtilizationSql("CAT", "1.36");
        Assert.Contains("ABS(t.JobNetHrs) >= 0.005 THEN t.WBS1 END) AS ProjectCount", sql, StringComparison.Ordinal);
        Assert.Contains("OVER (PARTITION BY t.Employee, t.WBS1) AS JobNetHrs", sql, StringComparison.Ordinal);
        Assert.True(sql.IndexOf("t.TransDate < ?", StringComparison.Ordinal) < sql.IndexOf("LEFT JOIN [CAT].dbo.PR", StringComparison.Ordinal), "the dates bound the lines the net is taken over");
        Assert.Equal(4, sql.Count(c => c == '?'));
    }

    // ── Row 3-27 ──
    private static StaffUtilizationRow Staff(DateTime asOf, DateTime hired, double hours, double leave)
        => StaffUtilizationRow.Build(StaffUtilizationPeriod.Weeks12, asOf, "E1", "Example", hours, hours, hours, 0, hours - leave, leave, 1, 0, 0, true, hired);

    [Fact]
    public void HiredThisWeek_WithAnHourOfLeave_IsNewHire()
    {
        var (wednesday, friday) = (new DateTime(2026, 12, 9), new DateTime(2026, 12, 11));
        Assert.Equal("New hire", Staff(friday, wednesday, 22.5, 1).Status);
        Assert.Equal("New hire", Staff(friday, wednesday, 22.5, 0).Status);
        // Hired inside the period and long enough ago: under a week is left because of the leave, so that is what it says.
        Assert.Equal("On leave", Staff(friday, friday.AddDays(-21), 112.5, 100).Status);
    }

    [Fact]
    public Task YearToDate_IsNotOfferedInAYoungYear_ByAWindowLeftOpen() => StaffUtilizationAuditFixesTests.OnTheApp(() =>
    {
        var window = new StaffUtilizationWindow(new DeltekOdbcOptions(), new FinancialsOptions()) { ReadFromDeltek = (_, _) => new() };
        var box = (System.Windows.Controls.ComboBox)window.FindName("PeriodBox");
        List<string> Offered() => box.Items.Cast<StaffUtilizationPeriod>().Select(p => p.ShortLabel).ToList();
        window.OfferPeriods(new DateTime(2026, 12, 31));
        Assert.Contains("YTD", Offered());
        box.SelectedItem = box.Items.Cast<StaffUtilizationPeriod>().Single(p => p.ShortLabel == "YTD");
        var kept = box.Items[0];
        window.OfferPeriods(new DateTime(2027, 1, 4));
        Assert.DoesNotContain("YTD", Offered());
        Assert.Same(StaffUtilizationPeriod.Weeks12, box.SelectedItem);
        Assert.Same(kept, box.Items[0]);
        window.OfferPeriods(new DateTime(2027, 2, 1));
        Assert.Contains("YTD", Offered());
        return Task.CompletedTask;
    });

    [Fact]
    public void AFailedLoad_SaysRefresh_WhenThePickerCannotGoBack()
    {
        var (four, twelve) = (StaffUtilizationPeriod.Options(new DateTime(2026, 12, 23))[0], StaffUtilizationPeriod.Weeks12);
        Assert.EndsWith("pick 4 weeks again to retry.", StaffUtilizationWindow.WhatNext(twelve, four, shownIsOffered: true), StringComparison.Ordinal);
        Assert.EndsWith("Still showing the 12 weeks loaded before; press Refresh to try again.", StaffUtilizationWindow.WhatNext(twelve, four, shownIsOffered: false), StringComparison.Ordinal);
        Assert.EndsWith("press Refresh to try again.", StaffUtilizationWindow.WhatNext(twelve, twelve, true), StringComparison.Ordinal);
        Assert.StartsWith("Nothing is shown", StaffUtilizationWindow.WhatNext(null, four, false), StringComparison.Ordinal);
    }

    // ── Row 3-28 (rule question 15) ──
    [Fact]
    public void TheStaffLabourCost_IsCalledRecorded_AndCarriesTheAssumption()
    {
        foreach (var key in new[] { "StaffUtil_LaborCost", "StaffUtil_CostPerBillableHr" })
        {
            Assert.Contains("Recorded labor cost", Def(key), StringComparison.Ordinal);
            Assert.EndsWith(FinancialCaveats.LabourCostAsRecorded, Def(key), StringComparison.Ordinal);
            foreach (var gone in new[] { "urdened", "ully-loaded", "break even" }) Assert.DoesNotContain(gone, Def(key), StringComparison.OrdinalIgnoreCase);
        }
        Assert.Contains(FinancialCaveats.NotConfirmed, FinancialCaveats.LabourCostAsRecorded, StringComparison.Ordinal);
        Assert.Contains("Recorded Labor Cost\";", Src("Kor.Operations.App", "PMTools", "StaffUtilizationWindow.xaml.cs"), StringComparison.Ordinal);
    }

    // ── Rows 3-30a and 3-30c ──
    [Fact]
    public void NoBudget_ScreenShowsADash()
    {
        var none = Pm("1");
        Assert.Equal(("\u2014", "\u2014"), (none.EngBudgetDisplay, none.DraftBudgetDisplay));
        Assert.Equal(100.0.ToString("N1") + " *", Pm("2", engBudget: 100).EngBudgetDisplay);
        var xaml = Src("Kor.Operations.App", "PMTools", "PmCapacityWindow.xaml");
        foreach (var side in new[] { "Eng", "Draft" })
        {
            Assert.Contains($"Header=\"{side} Budget\" Binding=\"{{Binding {side}BudgetText}}\" SortMemberPath=\"{side}Budget\"", xaml, StringComparison.Ordinal);
            Assert.DoesNotContain($"{{Binding {side}Budget, StringFormat", xaml, StringComparison.Ordinal);
        }
        Assert.Equal("\u2014", UtilizationRow.FromProject(none.Source).EngBudgetText);
    }

    [Fact]
    public void NothingBilled_BilledToCostIsZero()
    {
        var row = Pm("1", billed: 0, labour: 500, earned: 900);
        Assert.Equal((0.0.ToString("0.00"), 0.0.ToString("0.00")), (row.BilledToCostText, row.BilledToEarnedText));
        Assert.Equal(("-", "-"), (Pm("2", billed: 100).BilledToCostText, Pm("2", billed: 100).BilledToEarnedText));   // nothing to divide by
    }

    // ── Row 3-30b ──
    [Fact]
    public void TheMeetingsLabourColumn_IsNotCalledCost()
    {
        var xaml = Src("Kor.Operations.App", "PMTools", "WorkloadMeetingWindow.xaml");
        Assert.DoesNotContain("Header=\"Cost\"", xaml, StringComparison.Ordinal);
        Assert.Contains("Header=\"Labour (timesheets)\" Binding=\"{Binding LaborCost", xaml, StringComparison.Ordinal);
        Assert.Contains("admin and non-billable included", xaml, StringComparison.Ordinal);
    }

    // ── Rows 3-13a, 3-13b, 3-31a and 3-31d: the workbooks, reopened ──
    private static void Workbook(Action<string> write, Action<IXLWorksheet> read)
    {
        var path = Path.Combine(Path.GetTempPath(), $"package5-rows-{Guid.NewGuid():N}.xlsx");
        try
        {
            write(path);
            using var wb = new XLWorkbook(path);
            read(wb.Worksheet(1));
        }
        finally { File.Delete(path); }
    }

    private static IXLCell Cell(IXLWorksheet ws, string wbs1, string header)
        => ws.Cell(ws.CellsUsed().Single(c => c.GetString() == wbs1).Address.RowNumber, ws.Row(3).CellsUsed().Single(c => c.GetString() == header).Address.ColumnNumber);

    private static void Groups(string path, params PmGroupViewModel[] groups) => PmToolsExportService.ExportPmGroups(path, groups, "Basis.");
    private static void Meeting(string path, PmGroupViewModel[] groups, bool byDm = false, bool byDrafter = false)
        => PmToolsExportService.ExportMeeting(path, "Dec 21, 2026", groups, new Dictionary<string, WorkloadMeetingProjectRow>(), null, "Basis.", byDm, byDrafter);

    [Fact]
    public void PctCells_AreNumbers()
    {
        var jobs = new[] { Pm("31001-01", billed: 400, engBudget: 100, engHrs: 86), Pm("31002-01", fee: 0), Pm("31003-01", engBudget: 100) };
        var groups = new[] { new PmGroupViewModel("Lee", jobs) };
        void Check(IXLWorksheet ws, string used)
        {
            Assert.Equal((0.4, "0%"), (Cell(ws, "31001-01", "% Billed").GetDouble(), Cell(ws, "31001-01", "% Billed").Style.NumberFormat.Format));
            Assert.Equal(0.86, Cell(ws, "31001-01", used).GetDouble(), 6);
            foreach (var (job, header) in new[] { ("31003-01", "% Billed"), ("31003-01", used) })   // a real zero is a number
                Assert.Equal((XLDataType.Number, 0.0), (Cell(ws, job, header).DataType, Cell(ws, job, header).GetDouble()));
            foreach (var header in new[] { "% Billed", used }) Assert.Equal("\u2014", Cell(ws, "31002-01", header).GetString());
        }
        Workbook(p => Groups(p, groups), ws => Check(ws, "Eng %"));
        Workbook(p => Meeting(p, groups), ws => Check(ws, "Eng %"));
        Workbook(p => PmToolsExportService.ExportUtilization(p, "Engineering", true, jobs.Select(j => UtilizationRow.FromProject(j.Source)).ToList(), null, 1.36, "Basis."), ws => Check(ws, "% Used"));
    }

    [Fact]
    public void NegativeBudget_NoPercentUsed()
    {
        var job = Pm("31001-01", engBudget: -10, engHrs: 5);
        Assert.Equal("\u2014", job.EngPercentText);
        void Check(IXLWorksheet ws, string budget, string used)
        {
            if (budget.Length > 0) Assert.Equal("\u2014", Cell(ws, "31001-01", budget).GetString());
            Assert.Equal("\u2014", Cell(ws, "31001-01", used).GetString());
        }
        Workbook(p => PmToolsExportService.ExportUtilization(p, "Engineering", true, new[] { UtilizationRow.FromProject(job.Source) }, null, 1.36, "Basis."), ws => Check(ws, "Eng Budget", "% Used"));
        Workbook(p => Groups(p, new PmGroupViewModel("Lee", new[] { job })), ws => Check(ws, "Eng Budget", "Eng %"));
        Workbook(p => Meeting(p, new[] { new PmGroupViewModel("Lee", new[] { job }) }), ws => Check(ws, "", "Eng %"));
    }

    [Theory]
    [InlineData(false, false, "PM")]
    [InlineData(true, false, "Drafting Mgr (group) / PM (job)")]
    [InlineData(false, true, "Drafter, last 4 weeks (group) / PM (job)")]
    public void MeetingExport_ByDrafter_HeadsTheColumnDrafter(bool byDm, bool byDrafter, string heading)
        => Workbook(p => Meeting(p, new[] { new PmGroupViewModel("Group Name", new[] { Pm("31001-01") }) }, byDm, byDrafter), ws =>
        {
            Assert.Equal((heading, "Group Name", "Lee"), (ws.Cell(3, 4).GetString(), ws.Cell(4, 4).GetString(), ws.Cell(5, 4).GetString()));
            Assert.Contains("ExportMeeting(path, dateLabel, groups, priorityByWbs1, notes, basis, byDm, byDrafter)", Src("Kor.Operations.App", "PMTools", "WorkloadMeetingWindow.xaml.cs"), StringComparison.Ordinal);
        });

    [Fact]
    public void WatchOnlyGroup_IsNotHealthy()
    {
        // 95 of 100 hours used and 90% billed: a small gap, and under 15% of the hours left, which is Watch.
        var watch = Pm("31001-01", billed: 900, engBudget: 100, engHrs: 95);
        Assert.Equal(DeliveryConfidenceLevel.Watch, watch.ConfidenceLevel);
        var risky = Pm("31003-01", billed: 500, engBudget: 100, engHrs: 80);
        Assert.Equal(DeliveryConfidenceLevel.AtRisk, risky.ConfidenceLevel);
        var good = Pm("31002-01", billed: 500, engBudget: 100, engHrs: 10);
        Assert.Equal(DeliveryConfidenceLevel.HighConfidence, good.ConfidenceLevel);
        foreach (var meeting in new[] { true, false })
        {
            string Said(params PmProjectRow[] jobs)
            {
                var said = "";
                var groups = new[] { new PmGroupViewModel("Lee", jobs) };
                Workbook(p => { if (meeting) Meeting(p, groups); else Groups(p, groups); }, ws => said = ws.Cell(4, meeting ? 17 : 23).GetString());
                return said;
            }
            Assert.Equal(("1 on watch", "Healthy"), (Said(watch, good), Said(good)));
            // The colour is the level's own: "1 at risk" was filled in the colour of a healthy job, green.
            string Filled(params PmProjectRow[] jobs)
            {
                var fill = "";
                var groups = new[] { new PmGroupViewModel("Lee", jobs) };
                Workbook(p => { if (meeting) Meeting(p, groups); else Groups(p, groups); }, ws => fill = ws.Cell(4, meeting ? 17 : 23).Style.Fill.BackgroundColor.Color.ToArgb().ToString("X8"));
                return fill;
            }
            Assert.Equal(("1 at risk", "FFEA580C", "FFD97706"), (Said(risky, good), Filled(risky, good), Filled(watch, good)));
        }
        Assert.Equal(2, Src("Kor.Operations.App", "PMTools", "WorkloadMeetingWindow.xaml").Split("<DataTrigger Binding=\"{Binding WatchCount, ").Length - 1);   // the screen's badge: its colour and its words
    }

    // ── Rows 3-32a and 3-32b: the drafters' grouping ──
    private static IReadOnlyDictionary<string, IReadOnlyList<string>> Drafted(string name) => new Dictionary<string, IReadOnlyList<string>> { ["31001-01"] = new[] { name } };
    private static PmToolsViewModel OneJob() => AdversarialRound1StateTests.PmTools(_ => Task.FromResult(new FinancialsSnapshot
    {
        RefreshedAt = DateTimeOffset.Now, UsdToCadRate = 1.36, Rows = new List<FinancialsProjectRow> { new() { Wbs1 = "31001-01", Name = "Job", Pm = "Pat", Fee = 1000 } },
    }));

    [Fact]
    public void Refresh_ReadsRecentDraftersAgain() => UiThread.Run(async _ =>
    {
        var vm = OneJob();
        await vm.ReloadAsync(false);
        var answers = new Queue<Func<Task<IReadOnlyDictionary<string, IReadOnlyList<string>>>>>(new Func<Task<IReadOnlyDictionary<string, IReadOnlyList<string>>>>[]
        {
            () => Task.FromResult(Drafted("Ann First")), () => Task.FromResult(Drafted("Bea Second")), () => throw new InvalidOperationException("ODBC down"),
        });
        var drafters = new WorkloadMeetingWindowFlow.RecentDrafters(() => answers.Dequeue()());
        drafters.Read();
        await drafters.GroupAsync(vm);
        Assert.Equal("Ann First", Assert.Single(vm.PmGroups).PmName);

        drafters.Read();                         // what the window does on every reload
        await drafters.AfterReloadAsync(vm);
        Assert.Equal("Bea Second", Assert.Single(vm.PmGroups).PmName);

        drafters.Read();                         // and a read that fails says so
        await drafters.AfterReloadAsync(vm);
        Assert.Equal(PmToolsViewModel.DraftersUnreadLabel, Assert.Single(vm.PmGroups).PmName);

        var window = Src("Kor.Operations.App", "PMTools", "WorkloadMeetingWindow.xaml.cs");
        var loaded = window[window.IndexOf("void IPmToolsReloadParticipant.OnRowsLoaded()", StringComparison.Ordinal)..];
        Assert.Contains("_recentDrafters.Read();", loaded[..loaded.IndexOf("AfterGroupsBuiltAsync", StringComparison.Ordinal)], StringComparison.Ordinal);
    });

    [Fact]
    public void LateDrafterRead_DoesNotSwitchBack() => UiThread.Run(async _ =>
    {
        var vm = OneJob();
        await vm.ReloadAsync(false);
        var answer = new TaskCompletionSource<IReadOnlyDictionary<string, IReadOnlyList<string>>>();
        var drafters = new WorkloadMeetingWindowFlow.RecentDrafters(() => answer.Task);
        var slow = drafters.GroupAsync(vm);
        drafters.AnotherGroupingPicked();
        vm.GroupByDraftingManager = true;
        answer.SetResult(Drafted("Ann First"));
        await slow;
        Assert.True(vm.GroupByDraftingManager);
        Assert.False(vm.GroupByDrafter);
        await drafters.GroupAsync(vm);           // picked again, it switches
        Assert.True(vm.GroupByDrafter);

        var window = Src("Kor.Operations.App", "PMTools", "WorkloadMeetingWindow.xaml.cs");
        Assert.Equal(2, window.Split("_recentDrafters.AnotherGroupingPicked();").Length - 1);   // the PM and the drafting manager buttons
    });

    [Fact]
    public void AnOldDrafterRead_DoesNotReplaceANewerOne() => UiThread.Run(async _ =>
    {
        var vm = OneJob();
        await vm.ReloadAsync(false);
        var (first, second) = (new TaskCompletionSource<IReadOnlyDictionary<string, IReadOnlyList<string>>>(), new TaskCompletionSource<IReadOnlyDictionary<string, IReadOnlyList<string>>>());
        var reads = new Queue<Task<IReadOnlyDictionary<string, IReadOnlyList<string>>>>(new[] { first.Task, second.Task });
        var drafters = new WorkloadMeetingWindowFlow.RecentDrafters(() => reads.Dequeue());
        var click = drafters.GroupAsync(vm);
        drafters.Read();
        first.SetException(new InvalidOperationException("ODBC down"));   // the replaced read's failure is not the newer one's
        second.SetResult(Drafted("Bea Second"));
        await click;
        Assert.Equal("Bea Second", Assert.Single(vm.PmGroups).PmName);
    });

    // ── Row 3-32c, and 3-33's button ──
    private static async Task<(WorkloadMeetingPanelViewModel Panel, WorkloadMeeting Latest, WorkloadMeeting Older)> TwoMeetings(System.Windows.Threading.Dispatcher dispatcher)
    {
        var latest = new WorkloadMeeting { Id = Guid.NewGuid(), MeetingDate = new DateTime(2026, 12, 21), Notes = "latest notes" };
        var older = new WorkloadMeeting { Id = Guid.NewGuid(), MeetingDate = new DateTime(2026, 11, 30), Notes = "older notes" };
        var store = new Mock<IWorkloadMeetingStore>();
        store.Setup(s => s.GetAllMeetingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new[] { latest, older });
        store.Setup(s => s.GetProjectsForMeetingAsync(latest.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new[] { new WorkloadMeetingProject { MeetingId = latest.Id, Wbs1 = "31251-01", Priority = 1 } });
        store.Setup(s => s.GetProjectsForMeetingAsync(older.Id, It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<WorkloadMeetingProject>());
        var panel = new WorkloadMeetingPanelViewModel(store.Object, "someone@example.test", NullLogger<WorkloadMeetingPanelViewModel>.Instance, dispatcher);
        await panel.LoadAsync();
        panel.RefreshPriorityProjects();
        return (panel, latest, older);
    }

    [Fact]
    public void ReportDraft_OneMeetingOnly() => UiThread.Run(async dispatcher =>
    {
        var (panel, latest, older) = await TwoMeetings(dispatcher);
        var directory = new TaskCompletionSource<IReadOnlyDictionary<string, string>>();
        var draft = WorkloadMeetingWindowFlow.ComposeReportAsync(latest.MeetingDate, new DateTime(2026, 12, 23), panel, () => directory.Task, _ => { });
        panel.SelectedMeeting = older;           // while the staff directory is on its way
        panel.LookAheadWeeks = 6;
        Assert.Equal("older notes", panel.MeetingNotes);
        directory.SetResult(new Dictionary<string, string>());
        var (_, subject, html) = await draft;
        Assert.Contains("December 21, 2026", subject, StringComparison.Ordinal);
        Assert.Contains("31251-01", html, StringComparison.Ordinal);
        Assert.Contains("latest notes", html, StringComparison.Ordinal);
        Assert.DoesNotContain("older notes", html, StringComparison.Ordinal);
        Assert.Contains("due by January 6, 2027", html, StringComparison.Ordinal);   // two weeks, not six
        panel.Dispose();
    });

    [Fact]
    public void AMeetingWithNotesAndNoPriorities_CanBeExported() => UiThread.Run(async dispatcher =>
    {
        var (panel, _, older) = await TwoMeetings(dispatcher);
        var said = 0;
        panel.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(panel.CanExportMeeting)) said++; };
        panel.SelectedMeeting = older;
        Assert.False(panel.HasPriorityProjects);
        Assert.True(panel.CanExportMeeting);
        Assert.True(said > 0);                   // the button hears it
        older.Notes = "";
        panel.MeetingNotes = "";
        Assert.False(panel.CanExportMeeting);
        var xaml = Src("Kor.Operations.App", "PMTools", "WorkloadMeetingWindow.xaml");
        Assert.Contains("IsEnabled=\"{Binding CanExportMeeting}\"", xaml[xaml.IndexOf("ExportMeetingBtn_Click", StringComparison.Ordinal)..][..200], StringComparison.Ordinal);
        panel.Dispose();
    });

    // ── Row 3-33: the count's words ──
    [Fact]
    public void DueCount_SaysOverdue()
    {
        var today = new DateTime(2026, 12, 23);
        WorkloadMeetingReport.Job Job(string wbs1, int days) => new(wbs1, "Name " + wbs1, 1, "Lee", "", today.AddDays(days), "Progress", "");
        var html = WorkloadMeetingReport.Html(new DateTime(2026, 11, 30), today, 2, new[] { Job("31001-01", -2), Job("31002-01", 0), Job("31003-01", 14), Job("31004-01", 15) }, null);
        Assert.Contains("4 prioritised jobs &middot; 3 due by January 6, 2027, 1 of them overdue &middot; 0 with no deadline", html, StringComparison.Ordinal);
        var none = WorkloadMeetingReport.Html(new DateTime(2026, 11, 30), today, 2, new[] { Job("31002-01", 0) }, null);
        Assert.DoesNotContain("overdue", none, StringComparison.Ordinal);
    }

    // ── Row 3-32d ──
    [Fact]
    public void TwoStaffOneName_IsNotAddressed()
    {
        Kor.Opportunities.Data.Crm.BdStaffRow Row(int id, string mail, string name) => new(id, mail, mail, name, true, "deltek:emmain");
        var map = WorkloadMeetingReport.EmailsByName(new[]
        {
            Row(1, "one@example.test", "Alex Same"), Row(2, "two@example.test", "alex same"),
            Row(3, "bea@example.test", "Bea Alone"), Row(4, "BEA@example.test", "Bea Alone"),   // one mailbox twice is one person
        });
        Assert.Equal("Bea Alone", Assert.Single(map).Key);
        var jobs = new[] { new WorkloadMeetingReport.Job("31001-01", "Job", 1, "Alex Same", "Bea Alone", null, "", "") };
        var (to, unmatched) = WorkloadMeetingReport.Recipients(jobs, map);
        Assert.Equal(("bea@example.test", "Alex Same"), (Assert.Single(to), Assert.Single(unmatched)));
        Assert.Contains("two people there with the name): Alex Same", WorkloadMeetingReport.Html(DateTime.Today, DateTime.Today, 2, jobs, null, unmatched), StringComparison.Ordinal);
    }

    // ── Rows 1-47 and 3-39: words ──
    [Fact]
    public void TheBadDebtNote_SaysWhenItWasRead()
        => Assert.Contains($"as read on 21 December 2026, December {FinancialCaveats.BadDebtLastPeriod / 100}: ", FinancialCaveats.BadDebtNote, StringComparison.Ordinal);

    /// <summary>The estimate is a formula on the fee (the default) or the hours of similar jobs (ProjectAnalyticsService, UseTargetRateBudget off):
    /// the sentence has to be true under both settings, as it cannot see which is on.</summary>
    [Fact]
    public void TheJobsManagedBasis_IsTrueInBothBudgetModes()
    {
        Assert.Contains("a formula on the fee or, when the app is set to compare with similar jobs, the hours those took", FinancialCaveats.JobsManagedBasis, StringComparison.Ordinal);
        Assert.Contains("not a budget anyone set", FinancialCaveats.JobsManagedBasis, StringComparison.Ordinal);
        Assert.Contains("_opts.UseTargetRateBudget", Src("Kor.Operations.Business", "Analytics", "ProjectAnalyticsService.cs"), StringComparison.Ordinal);   // the two modes still exist
    }

    // ── Row D100: when the store guard tests stand down. The errors are built, as DeadlockRetryTests builds its own; no server is asked. ──
    [Theory]
    [InlineData(18456, 14, false)]   // login failed
    [InlineData(262, 14, false)]     // CREATE DATABASE permission denied
    [InlineData(4060, 11, false)]    // cannot open the database
    [InlineData(-2, 11, false)]      // the client's timeout
    [InlineData(0, 20, true)]        // raised by the client library itself: nothing answered
    public void Probe_PermissionDenied_Fails(int number, byte severity, bool standsDown)
    {
        const BindingFlags any = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static;
        var create = typeof(SqlError).GetConstructors(any).OrderByDescending(c => c.GetParameters().Length).First();
        var error = create.Invoke(create.GetParameters().Select(p => p.Name switch
        {
            "infoNumber" => (object)number,
            "errorClass" => severity,
            "server" or "errorMessage" or "procedure" => "test",
            "exception" => null!,
            _ => p.ParameterType.IsValueType ? Activator.CreateInstance(p.ParameterType)! : null!,
        }).ToArray());
        var errors = (SqlErrorCollection)typeof(SqlErrorCollection).GetConstructors(any).First().Invoke(null);
        typeof(SqlErrorCollection).GetMethod("Add", any)!.Invoke(errors, new[] { error });
        var made = typeof(SqlException).GetMethods(any).Single(m => m.Name == "CreateException" && m.GetParameters() is { Length: 2 } p && p[0].ParameterType == typeof(SqlErrorCollection) && p[1].ParameterType == typeof(string));
        var ex = (SqlException)made.Invoke(null, new object[] { errors, "16.0" })!;
        Assert.Equal((number, severity), (ex.Number, ex.Class));
        Assert.Equal(standsDown, WorkloadMeetingStoreGuardTests.NoServerAnswered(ex));
    }
}
