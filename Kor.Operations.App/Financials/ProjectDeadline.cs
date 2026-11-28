#nullable enable
using System;
using System.Collections.Generic;

namespace Kor.Operations.Financials
{
    /// <summary>
    /// One row of Deltek's Projects_Deadlines grid: the date a deliverable is expected, its issue
    /// type (Progress, BP, IFC, ...) and the PM's remarks. See FinancialsService.GetDeadlinesAsync.
    /// The ONE place a deadline is worded for people: the top list, the grid's Next Due column and
    /// the emailed report all format through <see cref="FormatDate"/> and <see cref="What"/>.
    /// </summary>
    public sealed record ProjectDeadline(string Wbs1, DateTime Date, string Issue, string Remarks)
    {
        /// <summary>"Fri 27 Nov".</summary>
        public static string FormatDate(DateTime date) => date.ToString("ddd d MMM");

        public string DateText => FormatDate(Date);

        /// <summary>"Progress - 60% Progress": the issue type and the PM's remark, whichever exist.</summary>
        public string What
        {
            get
            {
                if (Issue.Length == 0) return Remarks;
                if (Remarks.Length == 0) return Issue;
                return Issue + " - " + Remarks;
            }
        }
    }

    /// <summary>
    /// What one Deltek Projects_Deadlines read gives the Workload Meeting (FinancialsService.GetDeadlinesAsync):
    /// each project's next deadline (earliest dated today or later, not completed) and, apart, how many of its
    /// deliverables are dated in the past within the look-back and were never marked completed (row 2442, Jim
    /// 27 Nov: "deliverables get dated but never marked completed"). The past count never changes which
    /// deadline is "next". Keyed on WBS1, case-insensitive.
    /// </summary>
    public sealed class ProjectDeadlines
    {
        public static readonly ProjectDeadlines None = new(
            new Dictionary<string, ProjectDeadline>(StringComparer.OrdinalIgnoreCase),
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase));

        public ProjectDeadlines(IReadOnlyDictionary<string, ProjectDeadline> next, IReadOnlyDictionary<string, int> pastNotCompleted)
        {
            Next = next ?? throw new ArgumentNullException(nameof(next));
            PastNotCompleted = pastNotCompleted ?? throw new ArgumentNullException(nameof(pastNotCompleted));
        }

        public IReadOnlyDictionary<string, ProjectDeadline> Next { get; }

        public IReadOnlyDictionary<string, int> PastNotCompleted { get; }

        public ProjectDeadline? NextFor(string wbs1) => Next.TryGetValue(wbs1, out var d) ? d : null;

        public int PastNotCompletedFor(string wbs1) => PastNotCompleted.TryGetValue(wbs1, out var n) ? n : 0;

        /// <summary>"2 past, not marked complete", or "" for none: the one wording, top list and grid.</summary>
        public static string PastNotCompletedText(int count) => count <= 0 ? "" : $"{count} past, not marked complete";
    }
}
