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
                active.Add("Scope: Watchlist only (default)");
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
        internal static async Task GroupByDrafterAsync(PmToolsViewModel vm, Func<Task<IReadOnlyDictionary<string, IReadOnlyList<string>>>> read)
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
            vm.GroupByDrafter = true;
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
