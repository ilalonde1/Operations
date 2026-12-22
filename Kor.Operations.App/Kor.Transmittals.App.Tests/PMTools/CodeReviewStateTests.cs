#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Kor.Operations.App.PMTools;
using Kor.Operations.Data;
using Kor.Operations.PMTools;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Kor.Operations.App.Tests.PMTools;

/// <summary>
/// The office code review of 21 Dec (row 10464): what the Workload Meeting says and allows WHILE a meeting is read, and
/// after a read failed. COVERS the panel's flags, messages and note guard, and the error of the job names read, on a fake
/// store. DOES NOT COVER the XAML bound to them. A same-class fault it would NOT catch: another panel of the window that
/// claims "none" while its own read is on its way.
/// </summary>
public sealed class CodeReviewStateTests
{
    private sealed class Fixture
    {
        public readonly WorkloadMeeting Latest = new() { Id = Guid.NewGuid(), MeetingDate = new DateTime(2026, 12, 21), Notes = "latest notes" };
        public readonly WorkloadMeeting Older = new() { Id = Guid.NewGuid(), MeetingDate = new DateTime(2026, 11, 30), Notes = "older notes" };
        public readonly Mock<IWorkloadMeetingStore> Store = new();
        public Func<Task<IReadOnlyList<WorkloadMeeting>>> Meetings;
        public Func<Task<IReadOnlyList<WorkloadMeetingProject>>> LatestRows;

        public Fixture()
        {
            Meetings = () => Task.FromResult<IReadOnlyList<WorkloadMeeting>>(new[] { Latest, Older });
            LatestRows = () => Task.FromResult(Rows());
            Store.Setup(s => s.AllowsNotesWithoutPriority).Returns(true);
            Store.Setup(s => s.GetAllMeetingsAsync(It.IsAny<CancellationToken>())).Returns(() => Meetings());
            Store.Setup(s => s.GetProjectsForMeetingAsync(Latest.Id, It.IsAny<CancellationToken>())).Returns(() => LatestRows());
            Store.Setup(s => s.GetProjectsForMeetingAsync(Older.Id, It.IsAny<CancellationToken>())).ReturnsAsync(Array.Empty<WorkloadMeetingProject>());
        }

        public IReadOnlyList<WorkloadMeetingProject> Rows() => new[]
        {
            new WorkloadMeetingProject { MeetingId = Latest.Id, Wbs1 = "31251-01", Priority = 1, Notes = "the stored note" },
        };

        public WorkloadMeetingPanelViewModel Panel(System.Windows.Threading.Dispatcher dispatcher)
            => new(Store.Object, "jim@example.test", NullLogger<WorkloadMeetingPanelViewModel>.Instance, dispatcher);
    }

    private static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 500 && !done(); i++) await Task.Delay(10);
        Assert.True(done());
    }

    [Fact]
    public void WhileAMeetingIsRead_NothingIsClaimed_AndNoNoteIsTaken() => UiThread.Run(async dispatcher =>
    {
        var f = new Fixture();
        var panel = f.Panel(dispatcher);
        await panel.LoadAsync();
        panel.SelectedMeeting = f.Older;
        await Until(() => !panel.IsBusy && panel.ShowNoPrioritiesYet);   // read, and it has none: that is said

        var answer = new TaskCompletionSource<IReadOnlyList<WorkloadMeetingProject>>();
        f.LatestRows = () => answer.Task;
        panel.SelectedMeeting = f.Latest;
        Assert.False(panel.ShowNoPrioritiesYet);                         // it has one; it is only not read yet
        Assert.False(panel.IsCurrentMeeting);
        Assert.False(panel.IsViewingPastMeeting);
        Assert.NotNull(panel.ReportRefusal);
        panel.QueueProjectNotesSaveFromUi("31251-01", "typed before the stored note was shown", 1);
        Assert.Empty(panel.CurrentProjects);

        answer.SetResult(f.Rows());
        await Until(() => panel.IsCurrentMeeting && !panel.IsBusy);
        Assert.Equal("the stored note", Assert.Single(panel.CurrentProjects).Notes);
        await Task.Delay(800);                                           // longer than a note waits before it is saved
        f.Store.Verify(s => s.SaveProjectNotesAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);
        panel.Dispose();
    });

    [Fact]
    public void WhileTheWindowOpens_NoPrioritiesIsNotSaid() => UiThread.Run(async dispatcher =>
    {
        var f = new Fixture();
        var answer = new TaskCompletionSource<IReadOnlyList<WorkloadMeeting>>();
        var asked = false;
        f.Meetings = () => { asked = true; return answer.Task; };
        var panel = f.Panel(dispatcher);
        var load = panel.LoadAsync();
        await Until(() => asked);
        Assert.False(panel.ShowNoPrioritiesYet);
        answer.SetResult(Array.Empty<WorkloadMeeting>());
        await load;
        Assert.True(panel.ShowNoPrioritiesYet);                          // read: there is no meeting yet
        panel.Dispose();
    });

    [Fact]
    public void AFailedReload_ThatKeepsThePriorities_DoesNotSayNoneAreShown() => UiThread.Run(async dispatcher =>
    {
        var f = new Fixture();
        var panel = f.Panel(dispatcher);
        await panel.LoadAsync();
        f.Meetings = () => Task.FromException<IReadOnlyList<WorkloadMeeting>>(new InvalidOperationException("SQL down"));
        await panel.LoadAsync();
        Assert.Single(panel.PriorityProjects);
        Assert.True(panel.HasMeetingError);
        Assert.DoesNotContain("no priorities are shown", panel.MeetingError, StringComparison.Ordinal);
        Assert.Contains("read earlier", panel.MeetingError, StringComparison.Ordinal);
        panel.Dispose();

        var empty = f.Panel(dispatcher);                                 // nothing on screen: then it is said
        await empty.LoadAsync();
        Assert.Contains("no priorities are shown", empty.MeetingError, StringComparison.Ordinal);
        empty.Dispose();
    });

    [Fact]
    public async Task AFailedNamesRead_IsForgotten_WhenNoJobNeedsItAnyMore()
    {
        var names = new MeetingJobNames((_, _) => Task.FromException<IReadOnlyDictionary<string, JobNames>>(new InvalidOperationException("ODBC down")));
        Assert.True(await names.ReadAsync(new[] { "31184-01" }, default));
        Assert.NotNull(names.Error);
        Assert.False(await names.ReadAsync(new[] { "31184-01" }, default));   // still missing: still said
        Assert.NotNull(names.Error);

        names.TryAgain();                                                // Refresh, with every job now in the grid
        Assert.True(await names.ReadAsync(Array.Empty<string>(), default));   // true: the screen has something new to show
        Assert.Null(names.Error);
        Assert.False(await names.ReadAsync(Array.Empty<string>(), default));
    }
}
