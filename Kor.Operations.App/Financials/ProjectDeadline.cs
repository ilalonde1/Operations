#nullable enable
using System;

namespace Kor.Operations.Financials
{
    /// <summary>
    /// One row of Deltek's Projects_Deadlines grid: the date a deliverable is expected, its issue
    /// type (Progress, BP, IFC, ...) and the PM's remarks. See FinancialsService.GetNextDeadlinesAsync.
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
}
