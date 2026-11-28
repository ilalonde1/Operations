#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Kor.Operations.PMTools.Inspections
{
    /// <summary>One project on one day. The key every count is built from.</summary>
    internal readonly record struct ProjectDay(string Project, DateOnly Date);

    /// <summary>One inspection timesheet line as Deltek holds it, before the counting rules run.</summary>
    internal readonly record struct InspectionTimeLine(string Wbs1, DateOnly Date, double? Hours, string? ApprovalStatus);

    /// <summary>What a job's fee says about inspections: a number of visits, unlimited, or nothing entered.</summary>
    internal enum AllowanceKind { NotSet, Number, Unlimited }

    /// <summary>
    /// One job's inspection allowance from Deltek's "Inspections included in fee", after the key rule.
    /// <see cref="Included"/> is the number of visits when <see cref="Kind"/> is Number, else 0.
    /// <see cref="HasVisitLimit"/> is Deltek's "Has inspection visit limit" ('Y' on any row of the job);
    /// it is carried but no rule reads it yet.
    /// </summary>
    internal readonly record struct InspectionAllowance(AllowanceKind Kind, decimal Included, bool HasVisitLimit);

    /// <summary>One row of Deltek's project custom fields at project level, before the key rule runs.</summary>
    internal readonly record struct AllowanceRow(string? Wbs1, decimal? IncludedInFee, string? HasVisitLimit);

    /// <summary>
    /// One row of a monthly reports list, as written by the FileSync report move. <see cref="Status"/> is null
    /// for the older lists, which have no Status column.
    /// </summary>
    internal readonly record struct ReportListRow(string? Project, string? FileName, string? Simulated, string? Status = null);

    /// <summary>
    /// Whether a month's reports can be counted. The list for month M is written on the 1st of M+1.
    /// Listed: that list was read. NotYetDue: M is the current month (or later), its list is not written yet.
    /// Missing: the list should exist and does not, or it could not be read (no FileName header, an IO error).
    /// </summary>
    internal enum ReportsMonthState { Listed, NotYetDue, Missing }

    /// <summary>
    /// Which months' reports lists were read, per list (review I02): one good list never vouches for another
    /// month. <see cref="ListedMonths"/> and <see cref="UnreadableMonths"/> hold the months the reports were
    /// written in (a list's named month minus one), not the months the lists are named for.
    /// </summary>
    internal sealed record ReportListCoverage(IReadOnlySet<DateOnly> ListedMonths, IReadOnlySet<DateOnly> UnreadableMonths, DateOnly Today)
    {
        public ReportsMonthState StateOf(DateOnly month)
        {
            var m = InspectionCountRules.MonthOf(month);
            if (ListedMonths.Contains(m)) return ReportsMonthState.Listed;
            if (m >= InspectionCountRules.MonthOf(Today)) return ReportsMonthState.NotYetDue;
            return ReportsMonthState.Missing;
        }

        /// <summary>A missing month whose list exists but could not be read (as against no list at all).</summary>
        public bool IsUnreadable(DateOnly month) => UnreadableMonths.Contains(InspectionCountRules.MonthOf(month));
    }

    /// <summary>
    /// The counting rules for the Inspections page, in one place so the window, the PDF and the tests
    /// all read the same ones. These rules are the source of truth; they reproduce the figures in
    /// docs/KOR-Inspections-Bookings-vs-Deltek-2026-11-27.html (pinned in InspectionCountRulesTests).
    /// The Python analysis scripts behind that report were deleted on 27 Nov (Ian: C#, not scripts).
    /// </summary>
    internal static class InspectionCountRules
    {
        /// <summary>The project Deltek uses for vacation; inspection time charged here was charged to the wrong project.</summary>
        public const string VacationProject = "99999";

        /// <summary>Bookings and days charged further apart than this on one project are flagged.</summary>
        public const int GapTolerance = 2;

        public const string FlagNeverBooked = "Never booked";
        public const string FlagChargedTo99999 = "Charged to 99999";
        public const string FlagMoreBookings = "More bookings than days";
        public const string FlagMoreDays = "More days than bookings";
        public const string FlagOverAllowance = "Over allowance";

        /// <summary>A project row carrying more than one flag shows them joined with this.</summary>
        public const string FlagSeparator = "; ";

        /// <summary>The figure Deltek's "Inspections included in fee" holds for a job with no limit on visits.</summary>
        public const decimal UnlimitedInspections = 99999m;

        private static readonly Regex ReportDate = new(@"(\d{4}-\d{2}-\d{2})", RegexOptions.CultureInvariant);
        private static readonly Regex LeadingProject = new(@"^\s*(\d{5})", RegexOptions.CultureInvariant);
        private static readonly Regex AuditFileMonth = new(@"^Move_Reports_Audit_(\d{2})-(\d{4})\.csv$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

        // ---------- Bookings ----------

        /// <summary>
        /// A booking counts unless it was cancelled or is a test booking (project number starting TEST).
        /// Mirrors <c>Status &lt;&gt; 'Cancelled' AND ProjectNumber NOT LIKE 'TEST%'</c> under the
        /// database's case-insensitive collation; a missing project number or status does not count,
        /// as it would not in SQL.
        /// </summary>
        public static bool IsCountableBooking(string? projectNumber, string? status)
        {
            if (projectNumber is null || status is null) return false;
            if (string.Equals(status.TrimEnd(), "Cancelled", StringComparison.OrdinalIgnoreCase)) return false;
            return !projectNumber.StartsWith("TEST", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>The five-digit project key: <c>LEFT(LTRIM(ProjectNumber), 5)</c>, trimmed. '30123-01' and '30123' are one project.</summary>
        public static string ProjectKey(string? projectNumber)
        {
            var t = (projectNumber ?? string.Empty).TrimStart();
            return (t.Length <= 5 ? t : t.Substring(0, 5)).Trim();
        }

        /// <summary>Counted bookings inside the range, one entry per booking (two bookings on one day stay two).</summary>
        public static List<ProjectDay> CountBookings(
            IEnumerable<(string? ProjectNumber, string? Status, DateOnly PacificDate)> rows, DateOnly from, DateOnly to)
            => rows.Where(r => r.PacificDate >= from && r.PacificDate <= to && IsCountableBooking(r.ProjectNumber, r.Status))
                   .Select(r => new ProjectDay(ProjectKey(r.ProjectNumber), r.PacificDate))
                   .ToList();

        // ---------- Days charged ----------

        /// <summary>
        /// A timesheet line is inspection time charged when it carries hours (regular + overtime +
        /// special overtime &gt; 0; a missing figure is no hours) and was not rejected.
        /// </summary>
        public static bool IsChargedLine(double? hours, string? approvalStatus)
            => hours is > 0
               && !string.Equals((approvalStatus ?? string.Empty).Trim(), "R", StringComparison.OrdinalIgnoreCase);

        // Keyed by the 5-digit root on purpose: this page shows one number per job. FinancialsService and
        // ProjectAnalyticsService count the same rule per WBS1 on purpose (their grids show one row per WBS1); do not merge one into the other.
        /// <summary>
        /// Days charged: one per project per date with charged inspection time, inside the range and
        /// not after <paramref name="today"/>. Two inspectors on one site on one day are one day.
        /// </summary>
        public static List<ProjectDay> CountDaysCharged(IEnumerable<InspectionTimeLine> lines, DateOnly from, DateOnly to, DateOnly today)
        {
            var last = to < today ? to : today;
            return lines.Where(l => l.Date >= from && l.Date <= last && IsChargedLine(l.Hours, l.ApprovalStatus))
                        .Select(l => new ProjectDay(ProjectKey(l.Wbs1), l.Date))
                        .Distinct()
                        .ToList();
        }

        // ---------- Reports issued ----------

        /// <summary>
        /// One report PDF: the date is the first yyyy-MM-dd in the file name (the day the report was
        /// written, 0-2 days after the visit); the project is the first five digits of the file name,
        /// else of the Project column. A row with neither is not a report.
        /// </summary>
        public static bool TryParseReport(string? fileName, string? project, out ProjectDay report)
        {
            report = default;
            if (string.IsNullOrWhiteSpace(fileName)) return false;
            var m = ReportDate.Match(fileName);
            if (!m.Success) return false;
            if (!DateOnly.TryParseExact(m.Groups[1].Value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                return false;
            var k = LeadingProject.Match(fileName);
            if (!k.Success) k = LeadingProject.Match(project ?? string.Empty);
            if (!k.Success) return false;
            report = new ProjectDay(k.Groups[1].Value, date);
            return true;
        }

        /// <summary>A row written by a simulated (shadow) run is a report that was not moved, so it is not counted.</summary>
        public static bool IsSimulated(string? simulated)
            => string.Equals((simulated ?? string.Empty).Trim(), "True", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// A row whose move succeeded: Status "Moved", or blank because the older lists have no Status column
        /// (review I01). Failed and WouldMove are not issued reports.
        /// </summary>
        public static bool IsIssued(string? status)
        {
            var s = (status ?? string.Empty).Trim();
            return s.Length == 0 || s.Equals("Moved", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>A report is a PDF (review I03): photos (.heic, .jpg, .png) and notes moved beside them are not reports.</summary>
        public static bool IsReportFile(string? fileName)
            => (fileName ?? string.Empty).TrimEnd().EndsWith(".pdf", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Reports issued inside the range, one per list row (the same PDF listed twice counts twice, as the list does).
        /// A row counts when it was not simulated, was moved (or has no Status), and is a PDF.
        /// </summary>
        public static List<ProjectDay> CountReports(IEnumerable<ReportListRow> rows, DateOnly from, DateOnly to)
        {
            var result = new List<ProjectDay>();
            foreach (var r in rows)
            {
                if (IsSimulated(r.Simulated) || !IsIssued(r.Status) || !IsReportFile(r.FileName)) continue;
                if (!TryParseReport(r.FileName, r.Project, out var day)) continue;
                if (day.Date >= from && day.Date <= to) result.Add(day);
            }
            return result;
        }

        /// <summary>
        /// The month a reports list is NAMED for: <c>Move_Reports_Audit_11-2026.csv</c> is November 2026.
        /// It is written on the 1st of that month and holds the month BEFORE it.
        /// </summary>
        public static bool TryParseListMonth(string? fileName, out DateOnly namedMonth)
        {
            namedMonth = default;
            var m = AuditFileMonth.Match(fileName ?? string.Empty);
            if (!m.Success) return false;
            var month = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            var year = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
            if (month < 1 || month > 12) return false;
            namedMonth = new DateOnly(year, month, 1);
            return true;
        }

        /// <summary>The month whose reports a list holds: the month before the one it is named for.</summary>
        public static DateOnly ReportsMonthOf(DateOnly namedMonth) => MonthOf(namedMonth).AddMonths(-1);

        /// <summary>
        /// Every row of one reports list, located by header name (Project, FileName, Status, Simulated), through the
        /// app's one CSV parser (<see cref="Kor.Opportunities.Core.Ingestion.CsvParser"/>, review D05). False when the
        /// list has no FileName header: such a list is unreadable, and its month is not covered (review I02).
        /// </summary>
        public static bool TryParseReportList(string text, out List<ReportListRow> rows)
        {
            rows = new List<ReportListRow>();
            var records = Kor.Opportunities.Core.Ingestion.CsvParser.Parse(text, ',');
            if (records.Count == 0) return false;
            var header = Kor.Opportunities.Core.Ingestion.CsvParser.NormalizeHeaderRow(records[0]);
            int Col(string name)
            {
                for (var i = 0; i < header.Count; i++) if (header[i] == name) return i;
                return -1;
            }
            int project = Col("project"), file = Col("filename"), status = Col("status"), simulated = Col("simulated");
            if (file < 0) return false;
            for (var r = 1; r < records.Count; r++)
            {
                var f = records[r];
                if (f.All(string.IsNullOrWhiteSpace)) continue;
                string? At(int i) => i >= 0 && i < f.Count ? f[i] : null;
                rows.Add(new ReportListRow(At(project), At(file), At(simulated), At(status)));
            }
            return true;
        }

        // ---------- Months and flags ----------

        /// <summary>The first of the month a date falls in. Reports are compared by month, never by day.</summary>
        public static DateOnly MonthOf(DateOnly d) => new(d.Year, d.Month, 1);

        /// <summary>Every month the range touches, first to last.</summary>
        public static List<DateOnly> MonthsIn(DateOnly from, DateOnly to)
        {
            var months = new List<DateOnly>();
            for (var m = MonthOf(from); m <= to; m = m.AddMonths(1)) months.Add(m);
            return months;
        }

        /// <summary>
        /// The flag for one project. Charged to 99999 first (it is the wrong project whatever the
        /// counts), then never booked (time charged, no booking), then a gap beyond the tolerance either way.
        /// </summary>
        public static string Flag(string project, int bookings, int daysCharged)
        {
            if (project == VacationProject && daysCharged > 0) return FlagChargedTo99999;
            if (daysCharged > 0 && bookings == 0) return FlagNeverBooked;
            var gap = bookings - daysCharged;
            if (gap > GapTolerance) return FlagMoreBookings;
            if (gap < -GapTolerance) return FlagMoreDays;
            return string.Empty;
        }

        /// <summary>Every non-empty flag, in the order given, joined with <see cref="FlagSeparator"/>.</summary>
        public static string JoinFlags(params string?[] flags)
            => string.Join(FlagSeparator, flags.Where(f => !string.IsNullOrEmpty(f)));

        /// <summary>The flags a row's joined Flag text carries.</summary>
        public static IReadOnlyList<string> SplitFlags(string? joined)
            => string.IsNullOrEmpty(joined) ? Array.Empty<string>() : joined.Split(FlagSeparator, StringSplitOptions.RemoveEmptyEntries);

        // ---------- Inspection allowance ----------

        /// <summary>
        /// The allowance for each five-digit job from its project-level rows (several WBS1, e.g. 31007-01 and
        /// 31007-02, can share one key). Any row at or above 99999 makes the job Unlimited; otherwise
        /// Included is the SUM of the positive numbers; a job whose rows are all 0 or empty is Not set.
        /// </summary>
        public static Dictionary<string, InspectionAllowance> Allowances(IEnumerable<AllowanceRow> rows)
        {
            var result = new Dictionary<string, InspectionAllowance>(StringComparer.OrdinalIgnoreCase);
            foreach (var g in rows.GroupBy(r => ProjectKey(r.Wbs1), StringComparer.OrdinalIgnoreCase))
            {
                if (g.Key.Length == 0) continue;
                var limit = g.Any(r => string.Equals((r.HasVisitLimit ?? string.Empty).Trim(), "Y", StringComparison.OrdinalIgnoreCase));
                if (g.Any(r => r.IncludedInFee >= UnlimitedInspections))
                {
                    result[g.Key] = new InspectionAllowance(AllowanceKind.Unlimited, 0m, limit);
                    continue;
                }
                var sum = g.Where(r => r.IncludedInFee > 0).Sum(r => r.IncludedInFee!.Value);
                result[g.Key] = sum > 0
                    ? new InspectionAllowance(AllowanceKind.Number, sum, limit)
                    : new InspectionAllowance(AllowanceKind.NotSet, 0m, limit);
            }
            return result;
        }

        /// <summary>
        /// Inspections used to date per job: days charged over the job's WHOLE life (the allowance covers the
        /// whole job, not the window's dates), by the same rule as <see cref="CountDaysCharged"/>, up to today.
        /// </summary>
        public static Dictionary<string, int> UsedToDate(IEnumerable<InspectionTimeLine> lines, DateOnly today)
            => CountDaysCharged(lines, DateOnly.MinValue, today, today)
                .GroupBy(d => d.Project, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);

        /// <summary>Included minus used, only when the allowance is a number; null (shown blank) when Unlimited or Not set.</summary>
        public static decimal? Left(InspectionAllowance allowance, int used)
            => allowance.Kind == AllowanceKind.Number ? allowance.Included - used : null;

        /// <summary>A job is over its allowance when it has a number and more inspections have been used than it allows.</summary>
        public static bool IsOverAllowance(InspectionAllowance allowance, int used)
            => allowance.Kind == AllowanceKind.Number && used > allowance.Included;
    }
}
