#nullable enable
using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using Serilog;

namespace Kor.Operations.StandardDetails;

/// <summary>
/// Keeps a person's copies of the KOR Standard Details tool sets up to date by itself (Ian, 16 Dec 2026 about 22:33: "yes make it
/// automatic"): once when the app starts, every 30 minutes, and at once when Bluebeam closes (BluebeamCloseWatch, a 3 s poll), for
/// every user of the app on a PC with Bluebeam installed. Each round
/// runs <see cref="BluebeamProfile.AutoRefresh"/> off the UI thread: only sets the person already added, only when the office's file
/// is newer, only while Bluebeam (process "Revu") is closed. Silent when there is nothing to do; one log line when it replaces; a
/// failure is logged, never shown. Same shape as Crm.RfpReviewLauncher (CanRunHere, a DispatcherTimer, a busy guard); started beside
/// it in App.xaml.cs OnStartup, stopped in OnExit.
/// </summary>
/// <summary>
/// Sees Bluebeam close (Ian, 16 Dec about 22:45: closing and reopening Bluebeam must be enough to get the republished sets): fed
/// "is Revu running" by a poll every <see cref="BluebeamAutoRefresh.PollEvery"/>, it answers true once, on the first poll after a
/// running Bluebeam is gone. A poll was chosen over events: WMI process-stop events need admin rights, __InstanceDeletionEvent polls
/// through WMI anyway, and Process.Exited needs re-attaching to every new Revu. A poll of one process name every 3 s costs almost nothing.
/// </summary>
internal sealed class BluebeamCloseWatch
{
    private bool _wasRunning;

    internal bool JustClosed(bool runningNow)
    {
        var closed = _wasRunning && !runningNow;
        _wasRunning = runningNow;
        return closed;
    }

    /// <summary>One poll: the refresh runs at once when this poll is the first to see Bluebeam closed; otherwise nothing.</summary>
    internal static int OnPoll(BluebeamCloseWatch watch, bool runningNow, Func<int> refresh)
        => watch.JustClosed(runningNow) ? refresh() : 0;
}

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
            if (Watch.JustClosed(running))
            {
                await RoundAsync(shared).ConfigureAwait(true);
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

    private static async Task RoundAsync(string shared)
    {
        if (Interlocked.Exchange(ref _busy, 1) == 1) return;
        try
        {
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
    }
}
