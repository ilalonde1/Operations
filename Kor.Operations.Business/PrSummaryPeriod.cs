#nullable enable

namespace Kor.Operations.Financials
{
    /// <summary>
    /// The latest posted PRSummaryMain period, on real projects only. A bare MAX(Period) read 202611 on 17 Oct 2026
    /// from one empty row on placeholder 99999-00, while the real latest period was 202610 (164 rows, 136 projects).
    /// </summary>
    public static class PrSummaryPeriod
    {
        // The same WBS1 rules as the Financials snapshot (FinancialsService project query).
        public static string MaxPostedPeriodSql(string catalog) => $@"SELECT MAX(Period) FROM [{catalog}].dbo.PRSummaryMain
WHERE WBS1 NOT LIKE '[A-Z]%' AND WBS1 NOT LIKE '9[A-Z]%' AND WBS1 NOT LIKE '99%';";

        /// <summary>
        /// The same rule for a row already read: true for client work; false for a blank number and for the intercompany,
        /// staff, partner and overhead jobs (XICRV-CA, STAFF-01, 9OHVA-00, 99999-00). PRSummaryMain holds money on those: on
        /// 21 Dec 2026, 200,380 of the 509,376 posted in 202605 was intercompany, not billing (row 10464, Codex E7/E13).
        /// </summary>
        public static bool IsClientJob(string? wbs1)
        {
            var w = wbs1?.Trim() ?? string.Empty;
            if (w.Length == 0 || char.IsAsciiLetter(w[0])) return false;
            return !(w[0] == '9' && w.Length > 1 && (w[1] == '9' || char.IsAsciiLetter(w[1])));
        }

        /// <summary>
        /// The one rule for an unfinished month (row 10464, findings 4 and 5): a month is complete when it is before today's.
        /// December 2026 held 5 invoice lines on the 21st, and Partner Financials compared all of 2025 with it. The current
        /// month stays visible, but is out of comparisons and 12-month totals.
        /// </summary>
        public static int LastComplete(System.DateTime today)
        {
            var m = new System.DateTime(today.Year, today.Month, 1).AddMonths(-1);
            return (m.Year * 100) + m.Month;
        }

        /// <summary>The last posted or billed month that is also complete; the last complete one when none is given.</summary>
        public static int LastComplete(int? lastWithData, System.DateTime today)
            => System.Math.Min(lastWithData ?? int.MaxValue, LastComplete(today));

        /// <summary>"202609" → "Sep 2026"; anything else comes back trimmed, unchanged.</summary>
        public static string Label(string? period)
        {
            if (string.IsNullOrWhiteSpace(period)) return string.Empty;
            var p = period.Trim();
            // D16 (Codex 20 Dec): "000001" used to build year 0 and throw; the one parser below checks the year.
            return TryParse(p, out var month)
                ? month.ToString("MMM yyyy", System.Globalization.CultureInfo.CurrentCulture)
                : p;
        }

        /// <summary>
        /// D16 (Codex 20 Dec): the one YYYYMM period parser (Label and the Financials revenue history use it). True for
        /// a real month, years 1990-2100; false for anything else, e.g. "000001" or the adjustment period "202613".
        /// </summary>
        public static bool TryParse(string? period, out System.DateTime monthStart)
        {
            monthStart = default;
            var p = period?.Trim();
            if (p is null || p.Length != 6) return false;
            if (!int.TryParse(p.Substring(0, 4), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var y)
                || !int.TryParse(p.Substring(4, 2), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var m)
                || m < 1 || m > 12 || y < 1990 || y > 2100)
            {
                return false;
            }
            monthStart = new System.DateTime(y, m, 1);
            return true;
        }
    }
}
