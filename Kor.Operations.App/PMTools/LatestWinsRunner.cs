#nullable enable
using System;
using System.Threading;
using System.Threading.Tasks;

namespace Kor.Operations.PMTools
{
    /// <summary>
    /// C01 (row 2451): runs one piece of work at a time where the NEWEST request wins. A new request
    /// cancels the one before it and waits for it to finish before starting, so two never run at once
    /// and a cancelled one can never carry on with the newer request's token. A request that is
    /// superseded while it waits never starts. <see cref="RunAsync"/> returns true only for a request
    /// that ran to the end and was still the newest then; its caller does the "after" work (a scroll
    /// restore) only on true.
    ///
    /// Call from one thread (the UI thread): the bookkeeping is not locked.
    /// Covers (LatestWinsRunnerTests): order, cancellation of the older request, a queued request that
    /// is superseded never starting, the winner's result. Does NOT cover: work that ignores its token -
    /// the next request then waits for it, which is the point, and stale results are its job to drop
    /// (it must check the token before publishing, as PmToolsViewModel.LoadSnapshotAsync does).
    /// </summary>
    internal sealed class LatestWinsRunner
    {
        private CancellationTokenSource? _cts;
        private Task _running = Task.CompletedTask;
        private long _generation;

        /// <summary>Requests made so far (also advanced by <see cref="CancelAll"/>).</summary>
        public long Generation => Interlocked.Read(ref _generation);

        public async Task<bool> RunAsync(Func<CancellationToken, Task> work)
        {
            ArgumentNullException.ThrowIfNull(work);
            var gen = Interlocked.Increment(ref _generation);
            _cts?.Cancel();
            var cts = new CancellationTokenSource();
            _cts = cts;
            var mine = RunAfterAsync(_running, gen, cts.Token, work);
            _running = mine;
            try
            {
                return await mine.ConfigureAwait(true);
            }
            finally
            {
                if (ReferenceEquals(_cts, cts)) _cts = null;
                cts.Dispose();
            }
        }

        /// <summary>Cancel whatever is running or queued (the window is closing).</summary>
        public void CancelAll()
        {
            Interlocked.Increment(ref _generation);
            _cts?.Cancel();
        }

        private async Task<bool> RunAfterAsync(Task previous, long gen, CancellationToken ct, Func<CancellationToken, Task> work)
        {
            try { await previous.ConfigureAwait(true); }
            catch { /* the earlier request's own caller has its failure */ }

            if (gen != Generation) return false;   // superseded while it waited: never starts
            try
            {
                await work(ct).ConfigureAwait(true);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return false;
            }
            return gen == Generation && !ct.IsCancellationRequested;
        }
    }
}
