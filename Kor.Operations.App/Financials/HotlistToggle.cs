#nullable enable
using System;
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

        /// <summary>The sync service as this operation needs it (WatchlistSyncClient in the app; a fake in tests).</summary>
        internal sealed record Sync(
            bool IsConfigured,
            Func<string, bool, string, CancellationToken, Task<WatchlistSyncClient.StatusResponse>> EnqueueAndWaitAsync);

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
                    (wbs1, on, by, token) => client.EnqueueAndWaitAsync(wbs1, on, by, Timeout, PollInterval, token));
            }
            catch (Exception ex)
            {
                row.IsOnHotlist = !row.IsOnHotlist;
                return Task.FromResult(new Result(Outcome.Unavailable, $"The hot list sync service is unavailable:\n{ex.Message}", "Hot List Sync Unavailable"));
            }
            return ToggleAsync(row, sync, Environment.UserName, ct);
        }

        internal static async Task<Result> ToggleAsync(FinancialsProjectRow row, Sync sync, string requestedBy, CancellationToken ct)
        {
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

            row.HotlistSyncState = HotlistSyncState.Pending;
            row.HotlistSyncError = null;
            try
            {
                var result = await sync.EnqueueAndWaitAsync(row.Wbs1, desiredOn, requestedBy, ct).ConfigureAwait(true);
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
                row.HotlistSyncState = HotlistSyncState.Idle;
                return new Result(Outcome.Cancelled);
            }
            catch (Exception ex)
            {
                row.IsOnHotlist = previousState;
                row.HotlistSyncState = HotlistSyncState.Error;
                row.HotlistSyncError = ex.Message;
                return new Result(Outcome.Failed, $"Failed to update the hot list on {row.Wbs1}:\n\n{ex.Message}", "Hot List Sync Failed");
            }
        }
    }
}
