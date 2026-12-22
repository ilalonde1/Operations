#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using ClosedXML.Excel;
using Kor.Operations.App.Options;
using Kor.Operations.App.PMTools;
using Kor.Operations.Data;
using Kor.Operations.Financials;
using Kor.Operations.PMTools;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Kor.Operations.App.Tests.PMTools;

/// <summary>
/// Adversarial round 1 (21 Dec 2026, row 10464), findings 18 to 24, 26 and 27 on the PM Tools windows: what each shows after
/// a read that failed, and while another scope or meeting is being read. A read is a double that fails or waits.
/// Does NOT compare: the text a person sees drawn (the XAML bindings are read as text in FailedReadScreenClassTests), the
/// Deltek SQL behind the doubles (GetJobNamesAsync is read live by MeetingJobNamesLiveTests), or Outlook (never opened here).
/// A same-class fault it would NOT catch: a new read in either window whose failure is only logged; the loader list in
/// FailedReadScreenClassTests is what stops that one.
/// </summary>
public sealed class AdversarialRound1StateTests
{
    private static FinancialsSnapshot Snapshot(params string[] wbs1s) => new()
    {
        RefreshedAt = DateTimeOffset.Now, UsdToCadRate = 1.36,
        Rows = wbs1s.Select(w => new FinancialsProjectRow { Wbs1 = w, Name = "Job " + w, Pm = "Pat", Fee = 1000 }).ToList(),
    };

    internal static PmToolsViewModel PmTools(Func<bool, Task<FinancialsSnapshot>> read)
        => new(new FinancialsService(new DeltekOdbcOptions(), new FinancialsOptions()), (_, watchlistOnly, _) => read(watchlistOnly));

    private static Task<FinancialsSnapshot> Down() => Task.FromException<FinancialsSnapshot>(new InvalidOperationException("ODBC down"));

    // ── 19 ──
    [Fact]
    public void F19_AFailedDraftersRead_SaysSo_InsteadOfNobodyDrafted() => UiThread.Run(async _ =>
    {
        var vm = PmTools(_ => Task.FromResult(Snapshot("31001-01", "31002-01")));
        await vm.ReloadAsync(false);

        await WorkloadMeetingWindowFlow.GroupByDrafterAsync(vm, () => Task.FromException<IReadOnlyDictionary<string, IReadOnlyList<string>>>(new InvalidOperationException("ODBC down")));
        Assert.True(vm.GroupByDrafter);
        Assert.Equal(PmToolsViewModel.DraftersUnreadLabel, Assert.Single(vm.PmGroups).PmName);
        Assert.True(PmToolsViewModel.IsPlaceholderKey(PmToolsViewModel.DraftersUnreadLabel));

        // Read, with hours on one of the two: "no drafting hours" is now a fact, and said.
        await WorkloadMeetingWindowFlow.GroupByDrafterAsync(vm, () => Task.FromResult<IReadOnlyDictionary<string, IReadOnlyList<string>>>(
            new Dictionary<string, IReadOnlyList<string>> { ["31001-01"] = new[] { "Jing Zheng" } }));
        Assert.Equal(new[] { "Jing Zheng", PmToolsViewModel.NoRecentDrafterLabel }, vm.PmGroups.Select(g => g.PmName));
    });

    // ── 20 ──
    [Fact]
    public void F20_NoReportIsDrafted_UnlessTheDeadlinesWereRead() => UiThread.Run(async dispatcher =>
    {
        var (panel, _) = await Meeting(dispatcher);
        var drafted = 0;
        var said = new List<string>();
        Task<bool> Click() => WorkloadMeetingWindowFlow.DraftReportAsync(panel.ReportRefusal, () => { drafted++; return Task.CompletedTask; }, said.Add);

        Assert.False(await Click());                                    // still being read
        Assert.DoesNotContain("No deadline in Deltek", panel.NoDeadlineTitle, StringComparison.Ordinal);
        panel.SetDeadlines(null, "Could not read deadlines from Deltek: ODBC down");
        Assert.False(await Click());
        Assert.Equal(0, drafted);
        Assert.Equal(2, said.Count);
        Assert.Contains("deadlines could not be read", said[1], StringComparison.Ordinal);
        Assert.DoesNotContain("No deadline in Deltek", panel.NoDeadlineTitle, StringComparison.Ordinal);
        Assert.DoesNotContain("Enter the next deadline", panel.NoDeadlineNote, StringComparison.Ordinal);
        Assert.False(panel.ShowNothingDue);

        panel.SetDeadlines(ProjectDeadlines.None);                      // read, and there are none
        Assert.StartsWith("No deadline in Deltek", panel.NoDeadlineTitle, StringComparison.Ordinal);
        panel.JobNamesError = "The names and PMs of 2 jobs could not be read.";
        Assert.False(await Click());                                    // nor with PMs it could not read
        panel.JobNamesError = null;
        panel.JobNamesReading = true;
        Assert.False(await Click());                                    // nor with PMs still on their way
        panel.JobNamesReading = false;
        Assert.True(await Click());
        Assert.Equal(1, drafted);
        panel.Dispose();
    });

    [Fact]
    public void F20_AFailedStaffDirectoryRead_IsNotSaidAsNoEmail()
    {
        string Html(bool read) => WorkloadMeetingReport.Html(new DateTime(2026, 12, 21), new DateTime(2026, 12, 21), 2,
            Array.Empty<WorkloadMeetingReport.Job>(), null, new[] { "Pat" }, read);
        Assert.Contains("no email in the staff directory", Html(true), StringComparison.Ordinal);
        Assert.DoesNotContain("no email in the staff directory", Html(false), StringComparison.Ordinal);
        Assert.Contains("could not be read", Html(false), StringComparison.Ordinal);
    }

    // ── 18, 21 and 23 ──
    [Fact]
    public void F21_AFailedScopeSwitch_PutsTheButtonBack_AndTheExportStillAsks() => UiThread.Run(async _ =>
    {
        var answer = new TaskCompletionSource<FinancialsSnapshot>();
        var vm = PmTools(watchlist => watchlist ? Task.FromResult(Snapshot("W-1")) : answer.Task);
        Assert.Equal(Visibility.Collapsed, vm.FiguresVisibility);        // nothing read yet: no zeros
        await vm.ReloadAsync(false);
        Assert.Equal(Visibility.Visible, vm.FiguresVisibility);
        Assert.Contains("hot list only: 1 job", vm.ScopeText, StringComparison.Ordinal);   // 18
        Assert.Equal("Hot-List Projects", vm.ProjectCountLabel);

        vm.ShowWatchlistOnly = false;
        var reload = vm.ReloadAsync(true);
        Assert.Equal(Visibility.Collapsed, vm.FiguresVisibility);        // 23: not the hot list under All Active
        Assert.Contains("all active", vm.DataStateMessage, StringComparison.Ordinal);
        answer.SetException(new InvalidOperationException("ODBC down"));
        await reload;

        Assert.True(vm.IsWatchlistOnly);
        Assert.Equal("W-1", Assert.Single(vm.ProjectRows).Wbs1);
        Assert.Equal(Visibility.Visible, vm.FiguresVisibility);
        Assert.Contains("still shows the hot list", vm.ErrorMessage, StringComparison.Ordinal);
        Assert.Contains(WorkloadMeetingWindowFlow.ActiveExportFilters(vm.ShowWatchlistOnly, "All", "All", false, ""), f => f.StartsWith("Scope: Watchlist", StringComparison.Ordinal));
        Assert.Contains("hot list only", vm.ExportBasis, StringComparison.Ordinal);
    });

    [Fact]
    public void F18_AllActive_SaysSo() => UiThread.Run(async _ =>
    {
        var vm = PmTools(_ => Task.FromResult(Snapshot("A-1", "A-2")));
        vm.ShowWatchlistOnly = false;
        await vm.ReloadAsync(false);
        Assert.Equal("All active jobs: 2.", vm.ScopeText);
        Assert.Equal("Active Projects", vm.ProjectCountLabel);
    });

    // ── 22 ──
    [Fact]
    public void F22_AJobOutsideTheGrid_GetsItsNameAndPm_OnceRead() => UiThread.Run(async dispatcher =>
    {
        var asked = new List<string>();
        var down = true;
        var names = new MeetingJobNames((w, _) =>
        {
            asked.AddRange(w);
            return down ? Task.FromException<IReadOnlyDictionary<string, JobNames>>(new InvalidOperationException("ODBC down"))
                : Task.FromResult<IReadOnlyDictionary<string, JobNames>>(new Dictionary<string, JobNames> { ["31184-01"] = new("7788 Cambie St", "Jason Stuart", "Serban Acosti") });
        });
        var (panel, _) = await Meeting(dispatcher);
        void Sync() { panel.RefreshPriorityProjects(names.For); panel.JobNamesError = names.Error; }

        Assert.True(await names.ReadAsync(new[] { "31184-01", "39999-99" }, default));
        Sync();
        Assert.True(panel.HasJobNamesError);                             // said, not a number with no PM and no reason
        Assert.False(await names.ReadAsync(new[] { "31184-01", "39999-99" }, default));   // not asked again on every sync

        names.TryAgain();
        down = false;
        Assert.True(await names.ReadAsync(new[] { "31184-01", "39999-99" }, default));
        Sync();
        var row = Assert.Single(panel.PriorityProjects, r => r.Wbs1 == "31184-01");
        Assert.Equal(("7788 Cambie St", "Jason Stuart", "Serban Acosti"), (row.ProjectName, row.PmName, row.DraftingManagerName));
        Assert.False(panel.HasJobNamesError);
        Assert.Equal(4, asked.Count);
        panel.Dispose();
    });

    // ── 26 ──
    private static async Task<(WorkloadMeetingPanelViewModel Panel, WorkloadMeeting Past)> Meeting(
        System.Windows.Threading.Dispatcher dispatcher, Func<Task<IReadOnlyList<WorkloadMeetingProject>>>? past = null)
    {
        var latest = new WorkloadMeeting { Id = Guid.NewGuid(), MeetingDate = new DateTime(2026, 12, 21), Notes = "latest notes" };
        var older = new WorkloadMeeting { Id = Guid.NewGuid(), MeetingDate = new DateTime(2026, 11, 30), Notes = "older notes" };
        var store = new Mock<IWorkloadMeetingStore>();
        store.Setup(s => s.GetAllMeetingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new[] { latest, older });
        store.Setup(s => s.GetProjectsForMeetingAsync(latest.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new[]
        {
            new WorkloadMeetingProject { MeetingId = latest.Id, Wbs1 = "31251-01", Priority = 1, Notes = "the latest job note" },
            new WorkloadMeetingProject { MeetingId = latest.Id, Wbs1 = "31184-01", Priority = 2 },
        });
        store.Setup(s => s.GetProjectsForMeetingAsync(older.Id, It.IsAny<CancellationToken>()))
            .Returns(past ?? (() => Task.FromException<IReadOnlyList<WorkloadMeetingProject>>(new InvalidOperationException("SQL down"))));
        var panel = new WorkloadMeetingPanelViewModel(store.Object, "jim@example.test", NullLogger<WorkloadMeetingPanelViewModel>.Instance, dispatcher);
        await panel.LoadAsync();
        Assert.Equal(2, panel.CurrentProjects.Count);
        return (panel, older);
    }

    private static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 500 && !done(); i++) await Task.Delay(10);
        Assert.True(done());
    }

    [Fact]
    public void F26_AMeetingThatFailsToLoad_DoesNotShowThePreviousOnesRows() => UiThread.Run(async dispatcher =>
    {
        var answer = new TaskCompletionSource<IReadOnlyList<WorkloadMeetingProject>>();
        var (panel, older) = await Meeting(dispatcher, () => answer.Task);
        var latest = panel.SelectedMeeting!;

        panel.SelectedMeeting = older;
        Assert.Empty(panel.CurrentProjects);                             // gone at once, not when the read lands
        Assert.Empty(panel.PriorityProjects);
        Assert.Equal("older notes", panel.MeetingNotes);
        Assert.Equal("latest notes", latest.Notes);                      // clearing the screen did not write over the other meeting

        answer.SetException(new InvalidOperationException("SQL down"));
        await Until(() => panel.HasMeetingError && !panel.IsBusy);
        Assert.Empty(panel.CurrentProjects);
        Assert.Contains("November 30, 2026", panel.MeetingError, StringComparison.Ordinal);
        Assert.False(panel.ShowNoPrioritiesYet);                         // "no priorities set yet" would be a claim
        Assert.NotNull(panel.ReportRefusal);
        Assert.True(panel.IsViewingPastMeeting);

        panel.SelectedMeeting = latest;                                  // and back: read again, editable again
        await Until(() => panel.CurrentProjects.Count == 2 && !panel.IsBusy);
        Assert.True(panel.IsCurrentMeeting);
        Assert.Equal("latest notes", panel.MeetingNotes);
        panel.Dispose();
    });

    [Fact]
    public void F26_TheLatestMeetingUnread_CannotBeEdited() => UiThread.Run(async dispatcher =>
    {
        var meeting = new WorkloadMeeting { Id = Guid.NewGuid(), MeetingDate = new DateTime(2026, 12, 21), Notes = "n" };
        var other = new WorkloadMeeting { Id = Guid.NewGuid(), MeetingDate = new DateTime(2026, 11, 30) };
        var fail = false;
        var store = new Mock<IWorkloadMeetingStore>();
        store.Setup(s => s.AllowsNotesWithoutPriority).Returns(true);
        store.Setup(s => s.GetAllMeetingsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new[] { meeting, other });
        store.Setup(s => s.GetProjectsForMeetingAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).Returns(() => fail
            ? Task.FromException<IReadOnlyList<WorkloadMeetingProject>>(new InvalidOperationException("SQL down"))
            : Task.FromResult<IReadOnlyList<WorkloadMeetingProject>>(Array.Empty<WorkloadMeetingProject>()));
        var panel = new WorkloadMeetingPanelViewModel(store.Object, "jim@example.test", NullLogger<WorkloadMeetingPanelViewModel>.Instance, dispatcher);
        await panel.LoadAsync();
        panel.SelectedMeeting = other;
        await Until(() => !panel.IsBusy);
        fail = true;
        panel.SelectedMeeting = meeting;
        await Until(() => panel.HasMeetingError && !panel.IsBusy);

        // A note typed now would replace the job's own note in the database, which was never shown.
        Assert.False(panel.IsCurrentMeeting);
        Assert.False(panel.IsViewingPastMeeting);
        panel.QueueProjectNotesSaveFromUi("31251-01", "typed blind", 1);
        Assert.False(await panel.UpsertPriorityFromUiAsync("31251-01", 1));
        Assert.Empty(panel.CurrentProjects);
        await Task.Delay(800);
        store.Verify(s => s.SaveProjectNotesAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);
        panel.Dispose();
    });

    // ── 24 ──
    [Fact]
    public void F24_JobsWithNoManager_AreALineOfTheirOwn_InTheTotals_AndGradeNobody()
    {
        HistoricalProjectRow Job(string wbs1, string pm, double fee, double hours) => new()
        {
            Wbs1 = wbs1, Pm = pm, DraftingManager = pm, Fee = fee, EngHrs = hours, DraftHrs = hours, EstEngBudget = 100, EstDraftBudget = 100,
        };
        var named = new[] { Job("1", "Ann", 10_000, 90), Job("2", "Bob", 20_000, 140) };
        var all = named.Append(Job("3", "", 900_000, 1)).Append(Job("4", "  ", 100_000, 1)).ToArray();

        foreach (var build in new Func<IReadOnlyList<HistoricalProjectRow>, List<PmPerformanceSummaryRow>>[] { PmPerformanceService.Build, DmPerformanceService.Build })
        {
            var rows = build(all);
            var line = Assert.Single(rows, r => !r.IsNamed);
            Assert.Same(line, rows[^1]);                                 // after the people, whatever its fee
            Assert.Equal((PmPerformanceSummaryRow.NoManager, 2, 1_000_000.0), (line.Pm, line.ProjectCount, line.TotalFee));
            Assert.Equal(all.Sum(j => j.TotalFee), rows.Sum(r => r.TotalFee), 6);
            Assert.Equal(all.Length, rows.Sum(r => r.ProjectCount));
            Assert.Equal(("—", 0), (line.PerformanceGrade, line.GradeSortKey));

            // The named managers' grades are what they are without the line.
            var alone = build(named).ToDictionary(r => r.Pm, r => (r.PerformanceScore, r.RevenueEfficiencyScore, r.EstimationAccuracyScore));
            foreach (var r in rows.Where(r => r.IsNamed))
                Assert.Equal(alone[r.Pm], (r.PerformanceScore, r.RevenueEfficiencyScore, r.EstimationAccuracyScore));

            var vm = new HistoricalAnalyticsViewModel();
            vm.SetPmSummaryDetail(line);
            Assert.DoesNotContain(vm.DetailMetrics, m => (m.Value ?? "").Contains("/100", StringComparison.Ordinal));
            Assert.Contains(vm.DetailMetrics, m => (m.Label ?? "").Contains("not graded", StringComparison.Ordinal));
        }

        var screen = new HistoricalAnalyticsViewModel { ViewMode = "PM Summary" };
        screen.SetRows(all.ToList());
        Assert.Equal(3, screen.PmSummaryRows.Count);
        Assert.Equal(2, screen.KpiCount);                                // "PMs shown": people
    }

    // ── 27 ──
    [Fact]
    public void F27_EveryWorkbook_SaysItsScopeAndItsCurrency() => UiThread.Run(async _ =>
    {
        var vm = PmTools(_ => Task.FromResult(Snapshot("31001-01")));
        await vm.ReloadAsync(false);
        var dir = Directory.CreateTempSubdirectory("pmtools-basis-").FullName;
        try
        {
            var groups = vm.PmGroups.ToList();
            var none = new Dictionary<string, WorkloadMeetingProjectRow>();
            foreach (var (name, write) in new (string, Action<string>)[]
                     {
                         ("eng", p => PmToolsExportService.ExportUtilization(p, "Engineering", true, vm.UtilizationRows.ToList(), null, 1.36, vm.ExportBasis)),
                         ("draft", p => PmToolsExportService.ExportUtilization(p, "Drafting", false, null, vm.DraftUtilizationRows.ToList(), 1.36, vm.ExportBasis)),
                         ("groups", p => PmToolsExportService.ExportPmGroups(p, groups, vm.ExportBasis)),
                         ("meeting", p => PmToolsExportService.ExportMeeting(p, "Dec 21, 2026", groups, none, null, vm.ExportBasis)),
                     })
            {
                var path = Path.Combine(dir, name + ".xlsx");
                write(path);
                using var wb = new XLWorkbook(path);
                var line = wb.Worksheet(1).Cell(2, 1).GetString();
                Assert.Contains("hot list only", line, StringComparison.Ordinal);
                Assert.Contains("CAD", line, StringComparison.Ordinal);
                Assert.Contains("1.36", line, StringComparison.Ordinal);
            }
        }
        finally { Directory.Delete(dir, true); }
    });
}
