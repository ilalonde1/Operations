#nullable enable
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using Serilog;

namespace Kor.Operations.StandardDetails;

/// <summary>
/// Sees Bluebeam close (Ian, 16 Dec about 22:45: closing and reopening Bluebeam must be enough to get the republished sets): fed
/// "is Revu running" by a poll every <see cref="BluebeamAutoRefresh.PollEvery"/>. A close makes a refresh due; it stays due on every
/// later poll until a round has actually started (one already copying does not use it up), and is dropped if Bluebeam is open again
/// (its next close makes it due again). A poll was chosen over events: WMI process-stop events need admin rights,
/// __InstanceDeletionEvent polls through WMI anyway, and Process.Exited needs re-attaching to every new Revu. A poll of one process
/// name every 3 s costs almost nothing.
/// </summary>
internal sealed class BluebeamCloseWatch
{
    private bool _wasRunning;
    private bool _due;

    /// <summary>True when a refresh is due now: Bluebeam was seen running, is closed now, and no round has started since.</summary>
    internal bool Due(bool runningNow)
    {
        if (_wasRunning && !runningNow) _due = true;
        if (runningNow) _due = false;
        _wasRunning = runningNow;
        return _due;
    }

    internal void Started() => _due = false;

    /// <summary>One poll. <paramref name="tryRefresh"/> returns null when a round could not start (one is already running): the close
    /// stays due for the next poll.</summary>
    internal static int OnPoll(BluebeamCloseWatch watch, bool runningNow, Func<int?> tryRefresh)
    {
        if (!watch.Due(runningNow)) return 0;
        if (tryRefresh() is not { } replaced) return 0;
        watch.Started();
        return replaced;
    }
}

/// <summary>
/// Keeps a person's copies of the KOR Standard Details tool sets up to date by itself (Ian, 16 Dec 2026 about 22:33: "yes make it
/// automatic"): once when the app starts, every 30 minutes, and at once when Bluebeam closes (BluebeamCloseWatch, a 3 s poll), for
/// every user of the app on a PC with Bluebeam installed. Each round runs <see cref="BluebeamProfile.AutoRefresh"/> off the UI thread:
/// first the sets the person lacks are listed in their profile while Bluebeam is closed (AddMissing), then newer office files replace their copies, only while Bluebeam (process "Revu") is closed. Silent
/// when there is nothing to do; one log line when it replaces; a failure is logged, never shown. Same shape as Crm.RfpReviewLauncher
/// (CanRunHere, a DispatcherTimer, a busy guard); started beside it in App.xaml.cs OnStartup, stopped in OnExit.
/// </summary>
internal static class BluebeamAutoRefresh
{
    private static readonly TimeSpan Every = TimeSpan.FromMinutes(30);
    internal static readonly TimeSpan PollEvery = TimeSpan.FromSeconds(3);
    private static DispatcherTimer? _timer;
    private static DispatcherTimer? _poll;
    private static readonly BluebeamCloseWatch Watch = new();
    private static int _busy;
    private static int _polling;

    /// <summary>Bluebeam Revu is installed for this person: Revu.exe under Program Files and their Revu profile folder (BluebeamProfile.Find).</summary>
    internal static bool CanRunHere => BluebeamProfile.Find() is not null;

    /// <param name="masterPath">StandardDetails.MasterPath; the office's sets are in the Bluebeam folder beside the MASTER's.</param>
    internal static void StartWatching(string? masterPath)
    {
        if (_timer is not null) return;
        if (string.IsNullOrWhiteSpace(masterPath)) return;
        string shared;
        try { shared = BluebeamToolSets.FolderBesideMaster(masterPath); }
        catch (ArgumentException) { return; }

        if (!CanRunHere) return;   // no Bluebeam on this PC: nothing to keep up to date
        _timer = new DispatcherTimer { Interval = Every };
        _timer.Tick += async (_, _) => await RoundAsync(shared).ConfigureAwait(true);
        _timer.Start();
        _poll = new DispatcherTimer { Interval = PollEvery };
        _poll.Tick += async (_, _) => await PollAsync(shared).ConfigureAwait(true);
        _poll.Start();
        _ = RoundAsync(shared);   // once at start, without waiting for it
    }

    internal static void Stop()
    {
        _timer?.Stop();
        _timer = null;
        _poll?.Stop();
        _poll = null;
    }

    /// <summary>Every 3 s, off the UI thread: is Revu running? On the first poll that finds it closed, a refresh round at once.</summary>
    private static async Task PollAsync(string shared)
    {
        if (Interlocked.Exchange(ref _polling, 1) == 1) return;
        try
        {
            var running = await Task.Run(BluebeamProfile.IsRunning).ConfigureAwait(true);
            if (Watch.Due(running) && await RoundAsync(shared).ConfigureAwait(true))
            {
                Watch.Started();   // a round ran after the close; while one was already copying, the close stays due for the next poll
            }
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Bluebeam: checking whether Bluebeam is running failed.");
        }
        finally
        {
            Interlocked.Exchange(ref _polling, 0);
        }
    }

    /// <summary>One refresh round; false when one was already running, so it did not start.</summary>
    private static async Task<bool> RoundAsync(string shared)
    {
        if (Interlocked.Exchange(ref _busy, 1) == 1) return false;
        try
        {
            // First the sets this person lacks, listed in their profile with no window, only while Bluebeam is closed (Ian, 17 Dec: "I want you to
            // automatically push them to bluebeam"); then the newer office files over the ones they have.
            try
            {
                var added = await Task.Run(() => BluebeamProfile.Find() is { } install
                    ? BluebeamProfile.AddMissing(shared, install.ProfileFolder, BluebeamProfile.IsRunning, DateTime.UtcNow)
                    : BluebeamAddResult.None).ConfigureAwait(true);
                if (added.Added.Count > 0)
                {
                    Log.Information("Bluebeam: added {Sets} to this person's Tool Chest from {Shared}.", string.Join(", ", added.Added.Select(BluebeamToolSets.SetTitle)), shared);
                }

                if (added.Failure is not null)
                {
                    Log.Warning("Bluebeam: adding the KOR Standard Details tool sets failed: {Failure}", added.Failure);
                }
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Bluebeam: adding the KOR Standard Details tool sets from {Shared} failed.", shared);   // the refresh below still runs
            }

            var replaced = await Task.Run(() => BluebeamProfile.Find() is { } install
                ? (Count: BluebeamProfile.AutoRefresh(shared, install.ProfileFolder, BluebeamProfile.IsRunning), install.ProfileFolder)
                : (Count: 0, ProfileFolder: "")).ConfigureAwait(true);
            if (replaced.Count > 0)
            {
                Log.Information("Bluebeam: {Count} KOR Standard Details tool set(s) brought up to date from {Shared} into {Profile}.", replaced.Count, shared, replaced.ProfileFolder);
            }
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Bluebeam: refreshing the KOR Standard Details tool sets from {Shared} failed.", shared);
        }
        finally
        {
            Interlocked.Exchange(ref _busy, 0);
        }

        return true;
    }
}
