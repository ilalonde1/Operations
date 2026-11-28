#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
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

    /// <summary>One row of a monthly reports list, as written by the FileSync report move.</summary>
    internal readonly record struct ReportListRow(string? Project, string? FileName, string? Simulated);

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

        /// <summary>Reports issued inside the range, one per list row (the same PDF listed twice counts twice, as the list does).</summary>
        public static List<ProjectDay> CountReports(IEnumerable<ReportListRow> rows, DateOnly from, DateOnly to)
        {
            var result = new List<ProjectDay>();
            foreach (var r in rows)
            {
                if (IsSimulated(r.Simulated)) continue;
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

        /// <summary>The last month whose reports are listed: the month before the newest list.</summary>
        public static DateOnly? ReportsListedThrough(IEnumerable<DateOnly> namedMonths)
        {
            var newest = namedMonths.DefaultIfEmpty(DateOnly.MinValue).Max();
            return newest == DateOnly.MinValue ? null : newest.AddMonths(-1);
        }

        /// <summary>
        /// One line of a reports list split into fields: comma-separated, a field may be quoted, a
        /// doubled quote inside quotes is one quote. Older lists quote every field; newer ones only
        /// fields that need it.
        /// </summary>
        public static List<string> SplitCsvLine(string line)
        {
            var fields = new List<string>();
            var sb = new StringBuilder();
            var quoted = false;
            for (var i = 0; i < line.Length; i++)
            {
                var c = line[i];
                if (quoted)
                {
                    if (c == '"')
                    {
                        if (i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; }
                        else quoted = false;
                    }
                    else sb.Append(c);
                }
                else if (c == '"') quoted = true;
                else if (c == ',') { fields.Add(sb.ToString()); sb.Clear(); }
                else sb.Append(c);
            }
            fields.Add(sb.ToString());
            return fields;
        }

        /// <summary>Every row of one reports list, located by header name (Project, FileName, Simulated).</summary>
        public static List<ReportListRow> ParseReportList(IEnumerable<string> lines)
        {
            var rows = new List<ReportListRow>();
            int project = -1, file = -1, simulated = -1;
            var header = true;
            foreach (var raw in lines)
            {
                var line = raw.TrimStart('﻿');
                if (line.Length == 0) continue;
                var f = SplitCsvLine(line);
                if (header)
                {
                    header = false;
                    for (var i = 0; i < f.Count; i++)
                    {
                        var h = f[i].Trim();
                        if (h.Equals("Project", StringComparison.OrdinalIgnoreCase)) project = i;
                        else if (h.Equals("FileName", StringComparison.OrdinalIgnoreCase)) file = i;
                        else if (h.Equals("Simulated", StringComparison.OrdinalIgnoreCase)) simulated = i;
                    }
                    if (file < 0) return rows;
                    continue;
                }
                string? At(int i) => i >= 0 && i < f.Count ? f[i] : null;
                rows.Add(new ReportListRow(At(project), At(file), At(simulated)));
            }
            return rows;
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
