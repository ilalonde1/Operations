#nullable enable
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Kor.Operations.App.PMTools;

namespace Kor.Operations.PMTools
{
    /// <summary>
    /// Row 8528: the Workload Meeting window's export and reload decisions, out of the code-behind so they are
    /// tested without a window (the window needs AppServices and a live Outlook/Excel/dialog to construct and
    /// drive). The window keeps only the dialogs, the MessageBox and the dispatcher; everything it decides is here.
    /// </summary>
    internal static class WorkloadMeetingWindowFlow
    {
        /// <summary>The filters that narrow the meeting export, as the warning lists them; empty when none is on.</summary>
        internal static List<string> ActiveExportFilters(bool watchlistOnly, string? phase, string? constructionType,
                                                         bool myProjectsOnly, string? search)
        {
            var active = new List<string>();
            if (watchlistOnly)
                active.Add("Scope: Hot list only (default)");
            if (!string.IsNullOrWhiteSpace(phase) && !string.Equals(phase, "All", StringComparison.OrdinalIgnoreCase))
                active.Add($"Phase: {phase}");
            if (!string.IsNullOrWhiteSpace(constructionType) && !string.Equals(constructionType, "All", StringComparison.OrdinalIgnoreCase))
                active.Add($"Construction Type: {constructionType}");
            if (myProjectsOnly)
                active.Add("My Projects Only");
            if (!string.IsNullOrWhiteSpace(search))
                active.Add($"Search: \"{search}\"");
            return active;
        }

        /// <summary>The Continue? question for the filters that are on, or null when none is (export without asking).</summary>
        internal static string? ExportFilterWarning(IReadOnlyList<string> activeFilters)
            => activeFilters.Count == 0
                ? null
                : "The export will only include projects matching your current filters:\n\n  "
                  + string.Join("\n  ", activeFilters)
                  + "\n\nContinue?";

        internal static string MeetingExportFileName(DateTime meetingDate) => $"WorkloadMeeting_{meetingDate:yyyyMMdd}.xlsx";

        internal static string MeetingDateLabel(DateTime meetingDate) => meetingDate.ToString("MMM d, yyyy");

        /// <summary>The meeting's rows by job number, ignoring case; the first row wins when a job appears twice.</summary>
        internal static Dictionary<string, WorkloadMeetingProjectRow> PriorityByWbs1(IEnumerable<WorkloadMeetingProjectRow> rows)
        {
            var byWbs1 = new Dictionary<string, WorkloadMeetingProjectRow>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in rows)
                byWbs1.TryAdd(row.Wbs1, row);
            return byWbs1;
        }

        /// <summary>Writes the workbook, then opens it (row 2441). The workbook is opened only after it was written; a
        /// failed write reports through <paramref name="exportFailed"/> and opens nothing.</summary>
        internal static async Task ExportThenOpenAsync(Func<Task> export, Action open, Action<Exception> exportFailed)
        {
            try
            {
                await export().ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                exportFailed(ex);
                return;
            }
            open();
        }

        /// <summary>Round 1, 19: the switch to the drafters' grouping. A read that failed is shown as failed (every job under
        /// PmToolsViewModel.DraftersUnreadLabel), never as "no drafting hours".</summary>
        /// <param name="stillWanted">Third review, 3-32b: false when another grouping was picked while the read ran; the screen then stays
        /// on that one.</param>
        internal static async Task GroupByDrafterAsync(PmToolsViewModel vm, Func<Task<IReadOnlyDictionary<string, IReadOnlyList<string>>>> read,
                                                       Func<bool>? stillWanted = null)
        {
            await ShowRecentDraftersAsync(vm, read).ConfigureAwait(true);
            if (stillWanted?.Invoke() ?? true) vm.GroupByDrafter = true;
        }

        private static async Task ShowRecentDraftersAsync(PmToolsViewModel vm, Func<Task<IReadOnlyDictionary<string, IReadOnlyList<string>>>> read)
        {
            try
            {
                vm.SetRecentDrafters(await read().ConfigureAwait(true));
            }
            catch (Exception ex)
            {
                Serilog.Log.Warning(ex, "Workload Meeting: recent drafters read failed; the group says so.");
                vm.SetRecentDrafters(null);
            }
        }

        /// <summary>The list of who drafted lately, and the last grouping asked for (third review, 3-32a and 3-32b). Every reload starts
        /// a new read (it was read once per window, so Refresh kept the first list), and only the newest read reaches the screen.</summary>
        internal sealed class RecentDrafters
        {
            private readonly Func<Task<IReadOnlyDictionary<string, IReadOnlyList<string>>>> _read;
            private Task<IReadOnlyDictionary<string, IReadOnlyList<string>>>? _newest;
            private int _grouping;

            internal RecentDrafters(Func<Task<IReadOnlyDictionary<string, IReadOnlyList<string>>>> read) => _read = read;

            /// <summary>Starts a new read; nothing waits for it here.</summary>
            internal void Read()
            {
                async Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> Started() => await _read().ConfigureAwait(false);
                _newest = Started();
                _ = _newest.ContinueWith(t => Serilog.Log.Warning(t.Exception, "Workload Meeting: background drafters read failed."),
                    System.Threading.CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
            }

            /// <summary>"By PM" or "By drafting manager" was picked: a drafters' read still on its way no longer switches the screen.</summary>
            internal void AnotherGroupingPicked() => _grouping++;

            /// <summary>"By drafter" was picked.</summary>
            internal Task GroupAsync(PmToolsViewModel vm)
            {
                var pick = ++_grouping;
                if (_newest is null || _newest.IsFaulted) Read();
                return GroupByDrafterAsync(vm, NewestAsync, () => pick == _grouping);
            }

            /// <summary>After a reload: the groups on screen take the list read with it. Nothing to wait for in another grouping.</summary>
            internal Task AfterReloadAsync(PmToolsViewModel vm)
                => vm.GroupByDrafter && _newest is not null ? ShowRecentDraftersAsync(vm, NewestAsync) : Task.CompletedTask;

            /// <summary>The newest read's answer: one that a newer read replaced while it ran is not used, and its failure is not the newer one's.</summary>
            private async Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> NewestAsync()
            {
                while (true)
                {
                    var read = _newest!;
                    try
                    {
                        var map = await read.ConfigureAwait(true);
                        if (ReferenceEquals(read, _newest)) return map;
                    }
                    catch (Exception) when (!ReferenceEquals(read, _newest))
                    {
                        // Replaced while it ran: wait for the newer one.
                    }
                }
            }
        }

        /// <summary>The report of one meeting, ready for Outlook. Third review, 3-32c: the jobs, the notes and the weeks are taken before the
        /// staff directory is waited for; they were read after it, so picking another meeting meanwhile mixed two.</summary>
        internal static async Task<(IReadOnlyList<string> To, string Subject, string Html)> ComposeReportAsync(DateTime meetingDate, DateTime today,
            WorkloadMeetingPanelViewModel panel, Func<Task<IReadOnlyDictionary<string, string>>> emailsByName, Action<Exception> directoryFailed)
        {
            var draft = WorkloadMeetingReport.Draft.Of(meetingDate, panel);
            IReadOnlyDictionary<string, string> emails = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var directoryRead = true;
            try
            {
                emails = await emailsByName().ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                directoryRead = false;
                directoryFailed(ex);
            }
            var (to, unmatched) = WorkloadMeetingReport.Recipients(draft.Jobs, emails);
            return (to, WorkloadMeetingReport.Subject(draft.MeetingDate),
                WorkloadMeetingReport.Html(draft.MeetingDate, today, draft.Weeks, draft.Jobs, draft.Notes, unmatched, directoryRead));
        }

        /// <summary>Round 1, 20: the report email is drafted only when what it says about the jobs was read; otherwise
        /// <paramref name="refuse"/> gets the reason and no draft is opened. The report lists jobs with "no deadline in
        /// Deltek" and asks the PMs to enter one, so it must never be built on a deadline read that failed.</summary>
        internal static async Task<bool> DraftReportAsync(string? refusal, Func<Task> draft, Action<string> refuse)
        {
            if (refusal is not null)
            {
                refuse(refusal);
                return false;
            }
            await draft().ConfigureAwait(true);
            return true;
        }

        /// <summary>Opens a saved workbook in its default program (row 2441: instead of an "Export completed." box).
        /// Returns the message to show, or null when it opened. A workbook that saved but would not open says where it is.
        /// <paramref name="open"/> defaults to <see cref="Kor.Operations.Shared.ShellOpen.Path"/>.</summary>
        internal static string? OpenSavedWorkbook(string path, Action<string>? open = null)
        {
            open ??= Kor.Operations.Shared.ShellOpen.Path;
            try
            {
                open(path);
                return null;
            }
            catch (Exception ex)
            {
                Serilog.Log.Warning(ex, "PM Tools: saved {Path} but could not open it.", path);
                return $"Saved to:\n{path}\n\nIt could not be opened:\n{ex.Message}";
            }
        }

        /// <summary>Row 2437 / C01: the listings' scroll position read before a reload is put back only by the reload
        /// that completed; a superseded one (<paramref name="reload"/> false) leaves it to the newer request.
        /// <paramref name="restore"/> is where the window queues the scroll after layout.</summary>
        internal static async Task<bool> ReloadKeepingScrollAsync(Func<double> readOffset, Func<Task<bool>> reload, Action<double> restore)
        {
            var offset = readOffset();
            if (!await reload().ConfigureAwait(true)) return false;
            restore(offset);
            return true;
        }
    }
}
