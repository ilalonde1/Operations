#nullable enable
using System;
using System.Globalization;

namespace Kor.Operations.Financials
{
    /// <summary>
    /// What a P&amp;L says of a range of months that is not all finished months (B6, row 10464, 21 Dec 2026). One wording for the
    /// label beside the totals, the Excel workbook, the Ask-AI lines and the /ask tools get_billed_pnl and get_gl_pnl (item 5).
    /// </summary>
    public static class PnlMonths
    {
        /// <summary>Blank when every month has ended; otherwise the month in progress with the date its figures run to, and
        /// whether months after it have not begun.</summary>
        public static string UnfinishedNote(int[] periods, DateTime? today = null)
        {
            if (periods.Length == 0) return "";
            var day = (today ?? DateTime.Today).Date;
            var now = (day.Year * 100) + day.Month;
            if (periods[^1] < now) return "";
            if (periods[0] > now) return "These months have not begun.";
            var running = string.Create(CultureInfo.InvariantCulture, $"{Month(now)} is not finished: its figures run to {day:d MMM yyyy} and will change.");
            return periods[^1] > now ? $"{running} The months after it have not begun." : running;
        }

        /// <summary>"Whole months Jan 2026 - Apr 2026." only of finished months; otherwise "Months ..." and the note.</summary>
        public static string Label(int[] periods, DateTime? today = null)
        {
            if (periods.Length == 0) return "";
            var note = UnfinishedNote(periods, today);
            return $"{(note.Length == 0 ? "Whole months" : "Months")} {Month(periods[0])} - {Month(periods[^1])}.{(note.Length == 0 ? "" : " " + note)}";
        }

        private static string Month(int period) => PrSummaryPeriod.Label(period.ToString(CultureInfo.InvariantCulture));
    }
}
