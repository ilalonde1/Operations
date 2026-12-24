#nullable enable
using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;

namespace Kor.Operations.Financials
{
    /// <summary>
    /// D03 (row 2451): the ONE hot-list (Deltek CustWatchlist) toggle, for every window with the
    /// Hotlist checkbox (Financials, Workload Meeting). The checkbox's TwoWay binding has already
    /// flipped <see cref="FinancialsProjectRow.IsOnHotlist"/> when this runs: it sends that state to the
    /// watchlist sync service, waits up to 30 s for Deltek to apply it, and puts the row's sync state
    /// right - reverting the tick when the change failed. The window only shows the returned message
    /// (under its own title) and does its own refresh on <see cref="Outcome.Applied"/>.
    ///
    /// Covers (HotlistToggleTests): every outcome's row state and message, with a fake sync. Does NOT
    /// cover: the HTTP client itself (WatchlistSyncClient), or a window's refresh after Applied.
    /// </summary>
    internal static class HotlistToggle
    {
        internal enum Outcome { Applied, Rejected, StillPending, Cancelled, Failed, Unavailable }

        /// <summary>What happened; <see cref="Message"/> and <see cref="Caption"/> are set when the user must be told.</summary>
        internal sealed record Result(Outcome Outcome, string? Message = null, string? Caption = null);

        /// <summary>The sync service as this operation needs it (WatchlistSyncClient in the app; a fake in tests). The Action is given the
        /// change's number once it is queued.</summary>
        internal sealed record Sync(
            bool IsConfigured,
            Func<string, bool, string, Action<int>, CancellationToken, Task<WatchlistSyncClient.StatusResponse>> EnqueueAndWaitAsync,
            Func<int, CancellationToken, Task<WatchlistSyncClient.StatusResponse>>? GetStatusAsync = null);

        /// <summary>
        /// D10 (third review, 23 Dec): the changes sent and not yet answered, by job number. The pending mark was on the row object
        /// alone, and a Refresh replaces every row, so a click on the new row sent a second change while the first was still
        /// with Deltek. A null id: the first wait is still running, and its answer will clear the entry.
        /// </summary>
        internal sealed class PendingChanges
        {
            internal sealed record Change(bool DesiredOn, int? RequestId);
            internal ConcurrentDictionary<string, Change> ByJob { get; } = new(StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>The app's one set, shared by every window with the checkbox.</summary>
        private static readonly PendingChanges AppPending = new();

        internal static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);
        internal static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);

        /// <summary>With the app's WatchlistSyncClient.</summary>
        internal static Task<Result> ToggleAsync(FinancialsProjectRow row, CancellationToken ct)
        {
            Sync sync;
            try
            {
                var client = Kor.Operations.Services.AppServices.Get<WatchlistSyncClient>();
                sync = new Sync(client.IsConfigured,
                    (wbs1, on, by, queued, token) => client.EnqueueAndWaitAsync(wbs1, on, by, Timeout, PollInterval, token, queued),
                    client.GetStatusAsync);
            }
            catch (Exception ex)
            {
                row.IsOnHotlist = !row.IsOnHotlist;
                return Task.FromResult(new Result(Outcome.Unavailable, $"The hot list sync service is unavailable:\n{ex.Message}", "Hot List Sync Unavailable"));
            }
            return ToggleAsync(row, sync, Environment.UserName, ct, AppPending);
        }

        /// <param name="pending">The changes still with Deltek (<see cref="PendingChanges"/>); null = this row's own state only.</param>
        internal static async Task<Result> ToggleAsync(FinancialsProjectRow row, Sync sync, string requestedBy, CancellationToken ct, PendingChanges? pending = null)
        {
            var job = (row.Wbs1 ?? "").Trim();
            pending ??= new PendingChanges();
            var desiredOn = row.IsOnHotlist;
            var previousState = !desiredOn;

            // D10 (Codex 20 Dec): one change per row at a time. A second click while the first is still with Deltek
            // is undone here; it used to start a second request whose older answer could overwrite the newer state.
            if (row.HotlistSyncState == HotlistSyncState.Pending)
            {
                row.IsOnHotlist = previousState;
                // HotlistSyncError is set only by the timeout below: from then on nothing is polling, so waiting changes nothing.
                return new Result(Outcome.Unavailable,
                    row.HotlistSyncError is null
                        ? $"The hot-list change for {row.Wbs1} is still being applied in Deltek. Wait for it to finish."
                        : $"Deltek had not confirmed the hot-list change for {row.Wbs1} after {Timeout.TotalSeconds:0} seconds. Press Refresh to see whether it was applied, then try again.",
                    "Hot List Change In Progress");
            }

            if (!sync.IsConfigured)
            {
                row.IsOnHotlist = previousState;
                return new Result(Outcome.Unavailable,
                    "Hot list sync is not configured in App.config (WatchlistSync.ServiceUrl / Username / Password).",
                    "Hot List Sync Not Configured");
            }

            // D10 (third review): the row may be new since the first change was sent; the change itself is not.
            if (pending.ByJob.TryGetValue(job, out var earlier))
            {
                // While the service is asked, the row and the job read as pending, so one more click waits like any other.
                row.HotlistSyncState = HotlistSyncState.Pending;
                row.HotlistSyncError = null;
                pending.ByJob[job] = earlier with { RequestId = null };
                var still = await StillWithDeltekAsync(earlier, previousState, sync, ct).ConfigureAwait(true);
                pending.ByJob[job] = earlier;
                row.HotlistSyncState = HotlistSyncState.Idle;
                if (ct.IsCancellationRequested) return new Result(Outcome.Cancelled);
                if (!still) earlier = null;
            }
            if (earlier is not null)
            {
                row.IsOnHotlist = previousState;
                return new Result(Outcome.Unavailable,
                    $"An earlier hot-list change for {row.Wbs1} is still being applied in Deltek, so this one was not sent. Press Refresh to see whether it was applied, then try again.",
                    "Hot List Change In Progress");
            }

            row.HotlistSyncState = HotlistSyncState.Pending;
            row.HotlistSyncError = null;
            pending.ByJob[job] = new PendingChanges.Change(desiredOn, null);
            // D10: the change's number, once it is queued. A wait that ends badly after that forgets nothing: the next click asks for it.
            int? queued = null;
            void TheWaitEnded()
            {
                if (queued is int id) pending.ByJob[job] = new PendingChanges.Change(desiredOn, id);
                else pending.ByJob.TryRemove(job, out _);
            }
            try
            {
                var result = await sync.EnqueueAndWaitAsync(row.Wbs1!, desiredOn, requestedBy, id => queued = id, ct).ConfigureAwait(true);
                if (result.Status is "Applied" or "Error") pending.ByJob.TryRemove(job, out _);
                else pending.ByJob[job] = new PendingChanges.Change(desiredOn, result.Id);
                if (result.Status == "Applied")
                {
                    row.HotlistSyncState = HotlistSyncState.Idle;
                    row.HotlistSyncError = null;
                    return new Result(Outcome.Applied);
                }
                if (result.Status == "Error")
                {
                    row.IsOnHotlist = previousState;
                    row.HotlistSyncState = HotlistSyncState.Error;
                    row.HotlistSyncError = result.ErrorMessage ?? "Deltek rejected the change.";
                    return new Result(Outcome.Rejected, $"Failed to update the hot list on {row.Wbs1}:\n\n{row.HotlistSyncError}", "Hot List Sync Failed");
                }
                // Still pending at the timeout: keep the optimistic tick, say so on the row.
                row.HotlistSyncState = HotlistSyncState.Pending;
                row.HotlistSyncError = "Still pending — the next Refresh will reflect the real Deltek state.";
                return new Result(Outcome.StillPending);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                // The window closed: leave the tick, stop showing it as syncing.
                TheWaitEnded();
                row.HotlistSyncState = HotlistSyncState.Idle;
                return new Result(Outcome.Cancelled);
            }
            catch (Exception ex)
            {
                TheWaitEnded();
                row.IsOnHotlist = previousState;
                row.HotlistSyncState = HotlistSyncState.Error;
                row.HotlistSyncError = ex.Message;
                return new Result(Outcome.Failed, $"Failed to update the hot list on {row.Wbs1}:\n\n{ex.Message}", "Hot List Sync Failed");
            }
        }

        /// <summary>Whether an earlier change of the job is still on its way. A row that already shows what it asked for says it was
        /// applied. Otherwise the service is asked for that change; when it cannot be asked, the change counts as pending.</summary>
        private static async Task<bool> StillWithDeltekAsync(PendingChanges.Change earlier, bool shownOn, Sync sync, CancellationToken ct)
        {
            if (earlier.RequestId is not int id) return true;
            if (shownOn == earlier.DesiredOn) return false;
            if (sync.GetStatusAsync is null) return true;
            try { return (await sync.GetStatusAsync(id, ct).ConfigureAwait(true)).Status is not ("Applied" or "Error"); }
            catch (Exception ex)   // a timeout is an OperationCanceledException too; the caller looks at its own token
            {
                Serilog.Log.Warning(ex, "Hot list: the earlier change {Id} could not be asked for.", id);
                return true;
            }
        }
    }
}
