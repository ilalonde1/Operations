#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Kor.Operations.Financials;
using Kor.Operations.PMTools;
using Xunit;

namespace Kor.Operations.App.Tests.PMTools;

/// <summary>
/// C01 / N1 / N2 (row 2451): the one PM Tools reload. Two windows share one PmToolsViewModel, and before
/// this a second reload cancelled the first, returned at once because the first was still loading, and
/// let the cancelled one go on to the deadline read with the new token - so All Active was never
/// fetched and deadlines were read twice.
///
/// Covers: LatestWinsRunner's order (newest wins, the older cancelled and finished first, a queued one
/// that is superseded never starting); PmToolsViewModel.ReloadAsync with a fake Deltek read - a scope
/// switch during a load fetches the new scope and drops the old result even when it arrives anyway,
/// the participant steps (priorities, group build, deadline read) run once per completed reload, a
/// force asked for by a superseded request is still owed; the hot-list "Applied" reload only on the
/// Watchlist scope; IsGroupByPm (the PM column's switch, row 2434) following the grouping.
/// Does NOT cover: the windows' click handlers, the scroll restore, or the real ODBC read - the snapshot
/// reader is a fake. A same-class fault it would miss: a third window that refreshes the singleton
/// without going through ReloadAsync (a search for "RefreshAsync(" on PmToolsViewModel finds none today).
/// </summary>
public sealed class PmToolsReloadTests
{
    [Fact]
    public void Runner_NewestWins_TheOlderIsCancelledAndFinishedFirst_AQueuedOneNeverStarts()
    {
        UiThread.Run(async _ =>
        {
            var runner = new LatestWinsRunner();
            var log = new List<string>();
            var releaseA = new TaskCompletionSource();
            CancellationToken aToken = default;

            var a = runner.RunAsync(async ct => { aToken = ct; log.Add("A start"); await releaseA.Task; log.Add("A end"); });
            var b = runner.RunAsync(ct => { log.Add("B start"); return Task.CompletedTask; });
            var c = runner.RunAsync(ct => { log.Add("C start"); return Task.CompletedTask; });

            Assert.True(aToken.IsCancellationRequested);   // B cancelled A at once
            Assert.Equal(new[] { "A start" }, log);         // nothing else runs while A is still going
            releaseA.SetResult();

            Assert.False(await a);   // A ignored its token and finished, but it is not the winner
            Assert.False(await b);   // superseded by C while it waited: never started
            Assert.True(await c);
            Assert.Equal(new[] { "A start", "A end", "C start" }, log);
        });
    }

    private static async Task Until(Func<bool> condition)
    {
        for (var i = 0; i < 500 && !condition(); i++) await Task.Delay(10);
        Assert.True(condition());
    }

    private sealed class Participant : IPmToolsReloadParticipant
    {
        public int RowsLoaded, AfterGroups;
        public void OnRowsLoaded() => RowsLoaded++;
        public Task AfterGroupsBuiltAsync(CancellationToken ct) { AfterGroups++; return Task.CompletedTask; }
    }

    private static FinancialsSnapshot Snapshot(params string[] wbs1s) => new()
    {
        RefreshedAt = DateTimeOffset.Now,
        Rows = wbs1s.Select(w => new FinancialsProjectRow { Wbs1 = w, Name = w, Pm = "PM " + w }).ToList(),
    };

    /// <summary>Row 10464: after a load the PM and Type boxes showed blank instead of the filter in force. COVERS a real
    /// ComboBox bound as the windows bind it, over two loads, with a PM that stays and one that goes; NOT the drawn text.</summary>
    [Fact]
    public void AFilterBox_ShowsTheFilterInForce_AfterALoad()
    {
        UiThread.Run(async _ =>
        {
            var (vm, calls) = Vm();
            System.Windows.Controls.ComboBox Box(string items, string selected)
            {
                var box = new System.Windows.Controls.ComboBox { DataContext = vm };
                box.SetBinding(System.Windows.Controls.ItemsControl.ItemsSourceProperty, items);
                box.SetBinding(System.Windows.Controls.Primitives.Selector.SelectedItemProperty, selected);
                return box;
            }
            var pm = Box(nameof(vm.UtilizationPmOptions), nameof(vm.SelectedUtilizationPm));
            var type = Box(nameof(vm.ConstructionTypeOptions), nameof(vm.SelectedConstructionType));
            async Task Load(params string[] jobs)
            {
                var load = vm.ReloadAsync(forceRefresh: true);
                await Until(() => calls.Count > 0 && !calls[^1].Answer.Task.IsCompleted);
                calls[^1].Answer.SetResult(Snapshot(jobs));
                await load;
            }

            // The index, not only SelectedItem: the blank box still answered "All" for its item, with nothing selected.
            Assert.Equal(0, pm.SelectedIndex);
            await Load("1", "2");
            Assert.Equal((0, 0), (pm.SelectedIndex, type.SelectedIndex));
            Assert.Equal(("All", "All"), (pm.SelectedItem, type.SelectedItem));
            Assert.Equal(new[] { "All", "PM 1", "PM 2" }, vm.UtilizationPmOptions);

            pm.SelectedItem = "PM 2";
            await Load("0", "2", "3");
            Assert.Equal(2, pm.SelectedIndex);
            Assert.Equal(("PM 2", "PM 2"), (pm.SelectedItem, vm.SelectedUtilizationPm));
            Assert.Equal(new[] { "All", "PM 0", "PM 2", "PM 3" }, vm.UtilizationPmOptions);

            await Load("1");
            Assert.Equal(0, pm.SelectedIndex);
            Assert.Equal(("All", "All"), (pm.SelectedItem, vm.SelectedUtilizationPm));
            Assert.Equal(new[] { "All", "PM 1" }, vm.UtilizationPmOptions);
        });
    }

    private sealed record Call(bool Force, bool WatchlistOnly, TaskCompletionSource<FinancialsSnapshot> Answer);

    private static (PmToolsViewModel Vm, List<Call> Calls) Vm()
    {
        var calls = new List<Call>();
        var vm = new PmToolsViewModel(
            new FinancialsService(new Kor.Operations.App.Options.DeltekOdbcOptions(), new Kor.Operations.App.Options.FinancialsOptions()),
            (force, watchlistOnly, ct) =>
            {
                var tcs = new TaskCompletionSource<FinancialsSnapshot>();
                calls.Add(new Call(force, watchlistOnly, tcs));
                return tcs.Task;   // ignores ct on purpose: the worst case, a read that finishes anyway
            });
        return (vm, calls);
    }

    [Fact]
    public void ScopeSwitchDuringALoad_FetchesTheNewScope_DropsTheOldResult_AndSyncsOnce()
    {
        UiThread.Run(async _ =>
        {
            var (vm, calls) = Vm();
            var meeting = new Participant();
            vm.AddReloadParticipant(meeting);

            Assert.True(vm.ShowWatchlistOnly);
            var watchlist = vm.ReloadAsync(forceRefresh: true);          // window open, Watchlist
            vm.ShowWatchlistOnly = false;                                 // All Active clicked mid-load
            var allActive = vm.ReloadAsync(forceRefresh: true);

            Assert.Single(calls);                                         // the second waits for the first
            calls[0].Answer.SetResult(Snapshot("W-1"));                   // the old scope's answer arrives anyway
            Assert.False(await watchlist);
            await Until(() => calls.Count == 2);
            Assert.False(calls[1].WatchlistOnly);                         // All Active IS fetched
            calls[1].Answer.SetResult(Snapshot("A-1", "A-2"));
            Assert.True(await allActive);

            Assert.Equal(new[] { "A-1", "A-2" }, vm.ProjectRows.Select(r => r.Wbs1));   // never the watchlist rows
            Assert.Equal(1, meeting.RowsLoaded);                          // priorities synced once
            Assert.Equal(1, meeting.AfterGroups);                         // ONE deadline read
            Assert.Equal(2, vm.PmGroups.Count);                           // the groups built from the winner
        });
    }

    [Fact]
    public void AForceAskedByASupersededRequest_IsStillOwed()
    {
        UiThread.Run(async _ =>
        {
            var (vm, calls) = Vm();
            var first = vm.ReloadAsync(forceRefresh: false);              // no rows yet: loads
            calls[0].Answer.SetResult(Snapshot("X-1"));
            Assert.True(await first);

            var refresh = vm.ReloadAsync(forceRefresh: true);             // Refresh...
            var open = vm.ReloadAsync(forceRefresh: false);               // ...then another window opens
            calls[1].Answer.SetResult(Snapshot("X-1"));
            await refresh;
            await Until(() => calls.Count == 3);
            Assert.True(calls[2].Force);                                  // the Refresh is not lost
            calls[2].Answer.SetResult(Snapshot("X-2"));
            Assert.True(await open);
            Assert.Equal("X-2", Assert.Single(vm.ProjectRows).Wbs1);
        });
    }

    [Fact]
    public void HotlistApplied_ReloadsOnTheWatchlistScopeOnly()
    {
        UiThread.Run(async _ =>
        {
            var (vm, calls) = Vm();
            vm.ShowWatchlistOnly = false;
            await vm.OnHotlistAppliedAsync();
            Assert.Empty(calls);                                          // All Active: the row is right in place

            vm.ShowWatchlistOnly = true;
            var reload = vm.OnHotlistAppliedAsync();
            var call = Assert.Single(calls);
            Assert.True(call.Force);
            Assert.True(call.WatchlistOnly);
            call.Answer.SetResult(Snapshot("W-1"));
            await reload;
        });
    }

    [Fact]
    public void IsGroupByPm_FollowsTheGrouping_AndIsAnnounced()
    {
        var (vm, _) = Vm();
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        Assert.True(vm.IsGroupByPm);
        vm.GroupByDraftingManager = true;
        Assert.False(vm.IsGroupByPm);
        vm.GroupByDrafter = true;
        Assert.False(vm.IsGroupByPm);
        Assert.False(vm.GroupByDraftingManager);
        vm.GroupByDrafter = false;
        Assert.True(vm.IsGroupByPm);
        Assert.Equal(3, raised.Count(n => n == nameof(PmToolsViewModel.IsGroupByPm)));
    }
}
