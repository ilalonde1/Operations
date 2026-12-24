#nullable enable
using System;
using System.Threading;
using System.Threading.Tasks;
using Kor.Operations.Financials;
using Xunit;

namespace Kor.Operations.App.Tests.PMTools;

/// <summary>
/// D03 / N1 (row 2451): the one hot-list toggle shared by the Financials and Workload Meeting windows.
/// Covers: each outcome's row state (tick kept or reverted, sync state, error text) and whether the
/// window is told; that the wait runs on the token it is given (a window's own, never a reload's).
/// Does NOT cover: the HTTP client, the windows' message boxes, or the reload after Applied
/// (PmToolsReloadTests.HotlistApplied_ReloadsOnTheWatchlistScopeOnly). A same-class fault it would
/// miss: a third window with its own copy of the toggle.
/// </summary>
public sealed class HotlistToggleTests
{
    private static FinancialsProjectRow Ticked() => new() { Wbs1 = "31251-01", IsOnHotlist = true };   // binding already flipped it on

    private static HotlistToggle.Sync Answer(string status, string? error = null)
        => new(true, (_, _, _, _, _) => Task.FromResult(new WatchlistSyncClient.StatusResponse(1, status, null, error)));

    [Fact]
    public async Task Applied_KeepsTheTick_AndSaysNothing()
    {
        var row = Ticked();
        var r = await HotlistToggle.ToggleAsync(row, Answer("Applied"), "jim", CancellationToken.None);
        Assert.Equal(HotlistToggle.Outcome.Applied, r.Outcome);
        Assert.Null(r.Message);
        Assert.True(row.IsOnHotlist);
        Assert.Equal(HotlistSyncState.Idle, row.HotlistSyncState);
    }

    [Fact]
    public async Task Rejected_RevertsTheTick_AndTellsTheWindow()
    {
        var row = Ticked();
        var r = await HotlistToggle.ToggleAsync(row, Answer("Error", "locked"), "jim", CancellationToken.None);
        Assert.Equal(HotlistToggle.Outcome.Rejected, r.Outcome);
        Assert.False(row.IsOnHotlist);
        Assert.Equal(HotlistSyncState.Error, row.HotlistSyncState);
        Assert.Equal("locked", row.HotlistSyncError);
        Assert.Contains("31251-01", r.Message);
    }

    [Fact]
    public async Task StillPending_KeepsTheTick_AndMarksTheRow()
    {
        var row = Ticked();
        var r = await HotlistToggle.ToggleAsync(row, Answer("Pending"), "jim", CancellationToken.None);
        Assert.Equal(HotlistToggle.Outcome.StillPending, r.Outcome);
        Assert.True(row.IsOnHotlist);
        Assert.Equal(HotlistSyncState.Pending, row.HotlistSyncState);
        Assert.StartsWith("Still pending", row.HotlistSyncError);

        // Row 10464: nothing is polling after the timeout, so a further click says to refresh, never to wait.
        row.IsOnHotlist = false;
        var again = await HotlistToggle.ToggleAsync(row, Answer("Applied"), "jim", CancellationToken.None);
        Assert.Equal(HotlistToggle.Outcome.Unavailable, again.Outcome);
        Assert.True(row.IsOnHotlist);
        Assert.Contains("Press Refresh", again.Message);
        Assert.DoesNotContain("Wait for it", again.Message);
    }

    [Fact]
    public async Task NotConfigured_RevertsTheTick()
    {
        var row = Ticked();
        var r = await HotlistToggle.ToggleAsync(row, new HotlistToggle.Sync(false, (_, _, _, _, _) => throw new InvalidOperationException()), "jim", CancellationToken.None);
        Assert.Equal(HotlistToggle.Outcome.Unavailable, r.Outcome);
        Assert.False(row.IsOnHotlist);
    }

    [Fact]
    public async Task AFailure_RevertsTheTick_AndTellsTheWindow()
    {
        var row = Ticked();
        var r = await HotlistToggle.ToggleAsync(row, new HotlistToggle.Sync(true, (_, _, _, _, _) => throw new TimeoutException("no answer")), "jim", CancellationToken.None);
        Assert.Equal(HotlistToggle.Outcome.Failed, r.Outcome);
        Assert.False(row.IsOnHotlist);
        Assert.Equal("no answer", row.HotlistSyncError);
    }

    /// <summary>N1: the wait ends only on ITS token - here the window closing - and then leaves the tick.</summary>
    [Fact]
    public async Task TheWaitEndsOnItsOwnToken_LeavingTheTick()
    {
        var row = Ticked();
        using var closing = new CancellationTokenSource();
        var sync = new HotlistToggle.Sync(true, async (_, _, _, _, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return new WatchlistSyncClient.StatusResponse(1, "Applied", null, null);
        });
        var toggle = HotlistToggle.ToggleAsync(row, sync, "jim", closing.Token);
        Assert.False(toggle.IsCompleted);
        closing.Cancel();
        var r = await toggle;
        Assert.Equal(HotlistToggle.Outcome.Cancelled, r.Outcome);
        Assert.True(row.IsOnHotlist);
        Assert.Equal(HotlistSyncState.Idle, row.HotlistSyncState);
    }
}
