#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Kor.Operations.App.PMTools;
using Kor.Operations.Data;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Kor.Operations.App.Tests.PMTools;

/// <summary>
/// T03 (row 2451): a project note waits 600 ms before it is saved, so for that long the newest text is
/// only in memory. These interleave that debounce with the meeting's other writes against a fake store
/// that keeps the real store's rules (the latest-meeting guard, the P0 insert/delete of migration 013,
/// carry-forward's filter):
///   C03 - New Meeting inside the debounce: the note is saved to the OLD meeting first, so it is carried
///         into the new one and nothing is refused afterwards (no false "A newer meeting was created").
///   C04 - a priority save on job A while job B's first note is still on its debounce: B's row stays in
///         the meeting's rows and the top list (it was dropped by A's re-read).
///   C06 - the store's blank-note rule (whitespace of any kind is blank).
/// Does NOT cover: the SQL (WorkloadMeetingStoreGuardTests, LocalDB, skipped where absent), the grid's
/// TextChanged wiring, or two clients. A same-class fault it would miss: another operation that copies
/// the meeting (a future "duplicate meeting") without FlushPendingProjectNotesAsync.
/// </summary>
public sealed class WorkloadMeetingPendingNotesTests
{
    /// <summary>The real store's rules, in memory. Log lines: "create", "notes {meeting#} {wbs1} {text}",
    /// "refused {wbs1}", "priority {wbs1} {p}", "carry".</summary>
    private sealed class FakeStore : IWorkloadMeetingStore
    {
        public readonly List<string> Log = new();
        public readonly List<WorkloadMeeting> Meetings = new();
        public readonly List<WorkloadMeetingProject> Rows = new();
        public bool AllowsNotesWithoutPriority { get; set; } = true;
        private Guid Latest => Meetings.OrderByDescending(m => m.MeetingDate).ThenByDescending(m => m.CreatedAt).First().Id;
        public int Number(Guid id) => Meetings.FindIndex(m => m.Id == id) + 1;

        public Task EnsureTablesAsync(CancellationToken ct = default) => Task.CompletedTask;
        public Task<IReadOnlyList<WorkloadMeeting>> GetAllMeetingsAsync(CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<WorkloadMeeting>>(Meetings.OrderByDescending(m => m.MeetingDate).ThenByDescending(m => m.CreatedAt).ToList());

        public Task<WorkloadMeeting> CreateMeetingAsync(DateTime meetingDate, string? createdBy, CancellationToken ct = default)
        {
            lock (Log)
            {
                var m = new WorkloadMeeting { Id = Guid.NewGuid(), MeetingDate = meetingDate.Date, CreatedAt = DateTime.UtcNow.AddMinutes(Meetings.Count) };
                Meetings.Add(m);
                Log.Add("create");
                return Task.FromResult(m);
            }
        }

        /// <summary>Set to hold the NEXT note save (project or meeting) on its caller's thread until the event is
        /// set, the way a real store call has begun but not yet returned its Task. NoteSaveHeld is set once held.</summary>
        public ManualResetEventSlim? HoldNextNoteSave;
        public readonly ManualResetEventSlim NoteSaveHeld = new();
        private void HoldIfAsked()
        {
            var hold = Interlocked.Exchange(ref HoldNextNoteSave, null);
            if (hold is null) return;
            NoteSaveHeld.Set();
            // D100 (Codex 20 Dec): a hold nobody released used to time out and let the save go on, so the test passed
            // whether or not it ever released it; now it fails the save, and the test with it.
            if (!hold.Wait(TimeSpan.FromSeconds(10)))
                throw new TimeoutException("A held note save was never released by the test.");
        }
        public string[] LogNow() { lock (Log) return Log.ToArray(); }

        public Task<bool> SaveMeetingNotesAsync(Guid meetingId, string? notes, CancellationToken ct = default)
        {
            HoldIfAsked();
            lock (Log)
            {
                if (meetingId != Latest) { Log.Add("refused meeting notes"); return Task.FromResult(false); }
                Log.Add($"meeting notes {Number(meetingId)} {notes}");
                return Task.FromResult(true);
            }
        }

        public Task<IReadOnlyList<WorkloadMeetingProject>> GetProjectsForMeetingAsync(Guid meetingId, CancellationToken ct = default)
        {
            lock (Log)
                return Task.FromResult<IReadOnlyList<WorkloadMeetingProject>>(Rows.Where(r => r.MeetingId == meetingId)
                    .Select(r => new WorkloadMeetingProject { Id = r.Id, MeetingId = r.MeetingId, Wbs1 = r.Wbs1, Priority = r.Priority, Notes = r.Notes })
                    .ToList());
        }

        public Task<bool> UpsertProjectPriorityAsync(Guid meetingId, string wbs1, int priority, string? notes, CancellationToken ct = default)
        {
            lock (Log)
            {
                if (meetingId != Latest) { Log.Add("refused " + wbs1); return Task.FromResult(false); }
                var row = Rows.FirstOrDefault(r => r.MeetingId == meetingId && r.Wbs1 == wbs1);
                if (row is null) Rows.Add(new WorkloadMeetingProject { Id = Guid.NewGuid(), MeetingId = meetingId, Wbs1 = wbs1, Priority = priority, Notes = notes });
                else row.Priority = priority;
                Log.Add($"priority {wbs1} {priority}");
                return Task.FromResult(true);
            }
        }

        public Task<bool> SaveProjectNotesAsync(Guid meetingId, string wbs1, string? notes, CancellationToken ct = default)
        {
            HoldIfAsked();
            lock (Log)
            {
                if (meetingId != Latest) { Log.Add("refused " + wbs1); return Task.FromResult(false); }
                notes = SqlWorkloadMeetingStore.NormaliseNote(notes);
                var blank = string.IsNullOrEmpty(notes);
                var row = Rows.FirstOrDefault(r => r.MeetingId == meetingId && r.Wbs1 == wbs1);
                if (row is null && !blank) Rows.Add(new WorkloadMeetingProject { Id = Guid.NewGuid(), MeetingId = meetingId, Wbs1 = wbs1, Priority = 0, Notes = notes });
                else if (row is not null && row.Priority == 0 && blank) Rows.Remove(row);
                else if (row is not null) row.Notes = notes;
                Log.Add($"notes {Number(meetingId)} {wbs1} {notes}");
                return Task.FromResult(true);
            }
        }

        public Task DeleteMeetingAsync(Guid meetingId, CancellationToken ct = default) => Task.CompletedTask;

        public Task CarryForwardProjectsAsync(Guid sourceMeetingId, Guid targetMeetingId, CancellationToken ct = default)
        {
            lock (Log)
            {
                foreach (var r in Rows.Where(r => r.MeetingId == sourceMeetingId && (r.Priority > 0 || !string.IsNullOrWhiteSpace(r.Notes))).ToList())
                    Rows.Add(new WorkloadMeetingProject { Id = Guid.NewGuid(), MeetingId = targetMeetingId, Wbs1 = r.Wbs1, Priority = r.Priority, Notes = r.Notes });
                Log.Add("carry");
                return Task.CompletedTask;
            }
        }
    }

    private static async Task<(WorkloadMeetingPanelViewModel Vm, FakeStore Store, Guid First)> OpenAsync(System.Windows.Threading.Dispatcher dispatcher)
    {
        var store = new FakeStore();
        var first = new WorkloadMeeting { Id = Guid.NewGuid(), MeetingDate = DateTime.Today.AddDays(-7), CreatedAt = DateTime.UtcNow.AddDays(-7) };
        store.Meetings.Add(first);
        store.Rows.Add(new WorkloadMeetingProject { Id = Guid.NewGuid(), MeetingId = first.Id, Wbs1 = "31251-01", Priority = 1, Notes = "old text" });
        var vm = new WorkloadMeetingPanelViewModel(store, "jim@example.test", NullLogger<WorkloadMeetingPanelViewModel>.Instance, dispatcher);
        await vm.LoadAsync();
        Assert.True(vm.IsCurrentMeeting);
        return (vm, store, first.Id);
    }

    [Fact]
    public void C03_NewMeetingInsideTheDebounce_SavesTheNotesToTheOldMeetingFirst_AndCarriesThem()
    {
        UiThread.Run(async dispatcher =>
        {
            var (vm, store, _) = await OpenAsync(dispatcher);
            try
            {
                vm.QueueProjectNotesSaveFromUi("31184-01", "first note on a job with no priority");   // P0 row, on the debounce
                vm.QueueProjectNotesSaveFromUi("31251-01", "new text", uiPriority: 1);                // an edit on an existing row

                await vm.NewMeetingAsync();

                var create = store.Log.IndexOf("create");
                Assert.True(create > 0, string.Join(" | ", store.Log));
                Assert.Contains("notes 1 31184-01 first note on a job with no priority", store.Log.Take(create));
                Assert.Contains("notes 1 31251-01 new text", store.Log.Take(create));

                var carried = vm.CurrentProjects.ToDictionary(p => p.Wbs1, p => p.Notes);
                Assert.Equal("first note on a job with no priority", carried["31184-01"]);
                Assert.Equal("new text", carried["31251-01"]);

                await Task.Delay(900);                                 // past the 600 ms debounce
                Assert.DoesNotContain(store.Log, l => l.StartsWith("refused"));
                Assert.Null(vm.MeetingError);                          // no "A newer meeting was created..."
            }
            finally { vm.Dispose(); }
        });
    }

    private static async Task<bool> WaitUntilAsync(Func<bool> condition, int timeoutMs)
    {
        var until = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTime.UtcNow < until)
        {
            if (condition()) return true;
            await Task.Delay(20);
        }
        return condition();
    }

    /// <summary>Review 3842: the debounce has passed its version check and its store call has begun but not
    /// returned (held by the fake). New Meeting must wait for that save before it creates the new meeting.
    /// Before the fix the flush neither stopped nor waited for it: the meeting was created, the held save then
    /// landed on the old meeting, was refused, and raised a false "A newer meeting was created". The same shape
    /// held for the meeting's own notes (ScheduleMeetingNotesSave), so both debounces are driven.</summary>
    [Theory]
    [InlineData("project")]
    [InlineData("meeting")]
    public void NewMeeting_WaitsForADebouncedSaveAlreadyPastItsCheck(string which)
    {
        UiThread.Run(async dispatcher =>
        {
            var (vm, store, _) = await OpenAsync(dispatcher);
            using var release = new ManualResetEventSlim();
            try
            {
                store.HoldNextNoteSave = release;
                if (which == "project") vm.QueueProjectNotesSaveFromUi("31251-01", "typed just before New Meeting", uiPriority: 1);
                else vm.MeetingNotes = "agenda typed just before New Meeting";

                // The debounce fired, passed its check, and its store call is under way.
                Assert.True(await Task.Run(() => store.NoteSaveHeld.Wait(5000)), "the debounced save never reached the store");

                var newMeeting = vm.NewMeetingAsync();
                var createdWhileHeld = await WaitUntilAsync(() => store.LogNow().Contains("create"), 1000);
                release.Set();
                await newMeeting;
                await WaitUntilAsync(() => vm.MeetingError != null, 1500);

                var log = store.LogNow();
                Assert.False(createdWhileHeld, "the meeting was created while a save to the old one was still on its way: " + string.Join(" | ", log));
                Assert.DoesNotContain(log, l => l.StartsWith("refused"));
                Assert.Null(vm.MeetingError);
                var create = Array.IndexOf(log, "create");
                Assert.True(create > 0, string.Join(" | ", log));
                Assert.DoesNotContain(log.Skip(create), l => l.StartsWith("notes") || l.StartsWith("meeting notes"));
            }
            finally { release.Set(); vm.Dispose(); }
        });
    }

    /// <summary>Review 4085: a save of OLDER text is under way (held by the fake) when the user types newer
    /// text and presses New Meeting. The flush must let the older save land first, so the newest text is the
    /// last write to the old meeting. Before the fix the flush sent the newest text at once and only then
    /// waited, so the older text landed last and replaced it. Does NOT cover: two debounced saves of the same
    /// note overlapping with no flush (a store call slower than the 600 ms debounce), which can still land
    /// out of order.</summary>
    [Theory]
    [InlineData("project")]
    [InlineData("meeting")]
    public void NewMeeting_SendsTheNewestTextAfterAnOlderSaveStillOnItsWay(string which)
    {
        UiThread.Run(async dispatcher =>
        {
            var (vm, store, _) = await OpenAsync(dispatcher);
            using var release = new ManualResetEventSlim();
            try
            {
                store.HoldNextNoteSave = release;
                if (which == "project") vm.QueueProjectNotesSaveFromUi("31251-01", "older text", uiPriority: 1);
                else vm.MeetingNotes = "older text";
                Assert.True(await Task.Run(() => store.NoteSaveHeld.Wait(5000)), "the debounced save never reached the store");

                if (which == "project") vm.QueueProjectNotesSaveFromUi("31251-01", "newest text", uiPriority: 1);
                else vm.MeetingNotes = "newest text";

                var newMeeting = vm.NewMeetingAsync();
                await Task.Delay(300);          // give a wrong flush time to send the newest text first
                release.Set();
                await newMeeting;

                var log = store.LogNow();
                var prefix = which == "project" ? "notes 1 31251-01 " : "meeting notes 1 ";
                var create = Array.IndexOf(log, "create");
                Assert.True(create > 0, string.Join(" | ", log));
                var writes = log.Take(create).Where(l => l.StartsWith(prefix)).ToArray();
                Assert.True(writes.Length > 0 && writes[^1] == prefix + "newest text",
                    "the last write to the old meeting was not the newest text: " + string.Join(" | ", log));
                Assert.DoesNotContain(log, l => l.StartsWith("refused"));
            }
            finally { release.Set(); vm.Dispose(); }
        });
    }

    [Fact]
    public void C04_APrioritySaveWhileAnotherJobsFirstNoteIsOnTheDebounce_KeepsThatJob()
    {
        UiThread.Run(async dispatcher =>
        {
            var (vm, store, _) = await OpenAsync(dispatcher);
            try
            {
                vm.QueueProjectNotesSaveFromUi("31184-01", "first note on B");     // B: in memory only
                Assert.True(await vm.UpsertPriorityFromUiAsync("31251-01", 2));    // A's save re-reads the meeting

                var b = Assert.Single(vm.CurrentProjects, p => p.Wbs1 == "31184-01");
                Assert.Equal("first note on B", b.Notes);
                Assert.Contains(vm.PriorityProjects, r => r.Wbs1 == "31184-01" && r.Notes == "first note on B");
                Assert.Equal(2, vm.CurrentProjects.Single(p => p.Wbs1 == "31251-01").Priority);

                await Task.Delay(900);                                              // B's save lands
                Assert.Contains("notes 1 31184-01 first note on B", store.Log);
                Assert.Single(vm.CurrentProjects, p => p.Wbs1 == "31184-01");
            }
            finally { vm.Dispose(); }
        });
    }

    [Fact]
    public void MergeReadback_KeepsInMemoryNotes_AndOnlyNotYetReadRowsWithANote()
    {
        var m = Guid.NewGuid();
        var readback = new[] { new WorkloadMeetingProject { MeetingId = m, Wbs1 = "A", Priority = 2, Notes = "db" } };
        var memory = new[]
        {
            new WorkloadMeetingProject { MeetingId = m, Wbs1 = "A", Priority = 1, Notes = "newer" },
            new WorkloadMeetingProject { MeetingId = m, Wbs1 = "B", Priority = 0, Notes = "first" },
            new WorkloadMeetingProject { MeetingId = m, Wbs1 = "C", Priority = 0, Notes = "  " },
            new WorkloadMeetingProject { MeetingId = m, Wbs1 = "D", Priority = 3, Notes = "deleted elsewhere" },
        };
        var merged = WorkloadMeetingPanelViewModel.MergeReadback(readback, memory, new HashSet<string> { "B", "C" });
        Assert.Equal(new[] { "A", "B" }, merged.Select(p => p.Wbs1));
        Assert.Equal(("newer", 2), (merged[0].Notes, merged[0].Priority));   // in-memory note, database priority
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", "")]
    [InlineData("   ", "")]
    [InlineData("\r\n", "")]
    [InlineData("\t\r\n ", "")]
    [InlineData(" a note ", " a note ")]
    public void C06_EveryKindOfWhitespaceIsABlankNote(string? input, string? written)
        => Assert.Equal(written, SqlWorkloadMeetingStore.NormaliseNote(input));
}
