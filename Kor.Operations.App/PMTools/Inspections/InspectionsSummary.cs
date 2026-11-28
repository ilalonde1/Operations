#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace Kor.Operations.PMTools.Inspections
{
    /// <summary>One source's counted items, or why it could not be read. Never a silent zero.</summary>
    internal sealed record InspectionSource(IReadOnlyList<ProjectDay>? Items, string? Unavailable)
    {
        public static InspectionSource Of(IReadOnlyList<ProjectDay> items) => new(items, null);
        public static InspectionSource Missing(string why) => new(null, why);
        public bool IsAvailable => Items is not null;
    }

    /// <summary>The reports source also says which months its lists cover.</summary>
    internal sealed record ReportsSource(IReadOnlyList<ProjectDay>? Items, string? Unavailable, DateOnly? ListedThrough)
    {
        public bool IsAvailable => Items is not null;
    }

    /// <summary>
    /// Each job's inspection allowance and the inspections used over its whole life, or why Deltek could not
    /// be read for them. Never a silent zero.
    /// </summary>
    internal sealed record AllowanceSource(IReadOnlyDictionary<string, InspectionAllowance>? Allowances, IReadOnlyDictionary<string, int>? UsedToDate, string? Unavailable)
    {
        public static AllowanceSource Of(IReadOnlyDictionary<string, InspectionAllowance> allowances, IReadOnlyDictionary<string, int> used) => new(allowances, used, null);
        public static AllowanceSource Missing(string why) => new(null, null, why);
        public bool IsAvailable => Allowances is not null && UsedToDate is not null;
    }

    internal sealed record InspectionMonthRow(DateOnly Month, int? Bookings, int? DaysCharged, int? Reports, bool ReportsNotYetListed)
    {
        public string MonthLabel => Month.ToString("MMM yyyy", System.Globalization.CultureInfo.InvariantCulture);

        /// <summary>The month table's reports cell: the count, "not yet" for a month whose list is not written yet, "n/a" when the lists could not be read.</summary>
        public string ReportsText => Reports is { } r ? r.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) : ReportsNotYetListed ? "not yet" : "n/a";
    }

    /// <summary>
    /// One project. <see cref="Allowance"/> and <see cref="UsedToDate"/> are null when the allowance could not
    /// be read; <see cref="Flag"/> holds every flag the project carries, joined with "; ".
    /// </summary>
    internal sealed record InspectionProjectRow(string Project, string Name, int? Bookings, int? DaysCharged, int? Reports, int? Gap, string Flag,
        InspectionAllowance? Allowance = null, int? UsedToDate = null)
    {
        private static readonly System.Globalization.CultureInfo Inv = System.Globalization.CultureInfo.InvariantCulture;

        public int AbsGap => Gap is { } g ? Math.Abs(g) : 0;

        public IReadOnlyList<string> Flags => InspectionCountRules.SplitFlags(Flag);
        public bool HasFlag(string flag) => Flags.Contains(flag);

        /// <summary>Included minus used; null when Unlimited, Not set or unreadable.</summary>
        public decimal? Left => Allowance is { } a && UsedToDate is { } u ? InspectionCountRules.Left(a, u) : null;
        public bool IsOverAllowance => Allowance is { } a && UsedToDate is { } u && InspectionCountRules.IsOverAllowance(a, u);

        public string IncludedText => Allowance switch
        {
            null => "n/a",
            { Kind: AllowanceKind.Unlimited } => "Unlimited",
            { Kind: AllowanceKind.NotSet } => "Not set",
            { } a => a.Included.ToString("#,0.##", Inv),
        };
        public string UsedText => UsedToDate is { } u ? u.ToString("N0", Inv) : "n/a";
        public string LeftText => Left is { } l ? l.ToString("#,0.##;-#,0.##;0", Inv) : string.Empty;

        /// <summary>Sort keys for the grid: unlimited above any number, not set and unreadable below.</summary>
        public decimal IncludedSort => Allowance switch
        {
            null => -2m,
            { Kind: AllowanceKind.Unlimited } => decimal.MaxValue,
            { Kind: AllowanceKind.NotSet } => -1m,
            { } a => a.Included,
        };
        public int UsedSort => UsedToDate ?? -1;
        public decimal LeftSort => Left ?? decimal.MaxValue;
    }

    /// <summary>Everything the window and the PDF show for one date range, built once from the three sources.</summary>
    internal sealed class InspectionsSummary
    {
        public required DateOnly From { get; init; }
        public required DateOnly To { get; init; }
        public required InspectionSource Bookings { get; init; }
        public required InspectionSource DaysCharged { get; init; }
        public required ReportsSource Reports { get; init; }
        public required AllowanceSource Allowances { get; init; }
        public required IReadOnlyList<InspectionMonthRow> Months { get; init; }
        public required IReadOnlyList<InspectionProjectRow> Projects { get; init; }

        public int? BookingsTotal => Bookings.Items?.Count;
        public int? DaysChargedTotal => DaysCharged.Items?.Count;
        public int? ReportsTotal => Reports.Items?.Count;

        /// <summary>Bookings that share a project and a day with another booking: what days charged cannot see.</summary>
        public int? SameDayRepeatBookings => Bookings.Items is { } b ? b.Count - b.Distinct().Count() : null;

        /// <summary>Months inside the range whose reports are not listed yet (the list for month M is written on the 1st of M+1).</summary>
        public IReadOnlyList<DateOnly> MonthsAwaitingReports => Months.Where(m => m.ReportsNotYetListed).Select(m => m.Month).ToList();

        /// <summary>Projects carrying any flag (the gap flags or Over allowance).</summary>
        public IReadOnlyList<InspectionProjectRow> Flagged => Projects.Where(p => p.Flag.Length > 0).ToList();

        /// <summary>Projects whose bookings and days charged disagree (the four gap flags): the "Where they differ" list.</summary>
        public IReadOnlyList<InspectionProjectRow> Differing => Projects.Where(p => p.Flags.Any(f => f != InspectionCountRules.FlagOverAllowance)).ToList();

        /// <summary>Projects shown that have used more inspections than their fee includes; null when the allowance could not be read.</summary>
        public int? OverAllowanceCount => Allowances.IsAvailable ? Projects.Count(p => p.IsOverAllowance) : null;

        public static InspectionsSummary Build(
            DateOnly from, DateOnly to,
            InspectionSource bookings, InspectionSource daysCharged, ReportsSource reports,
            IReadOnlyDictionary<string, string>? names,
            AllowanceSource? allowances = null)
        {
            allowances ??= AllowanceSource.Missing("Inspection allowances unavailable: they were not read.");
            var months = InspectionCountRules.MonthsIn(from, to).Select(m =>
            {
                int? Count(IReadOnlyList<ProjectDay>? items) => items?.Count(d => InspectionCountRules.MonthOf(d.Date) == m);
                var notListed = reports.IsAvailable && (reports.ListedThrough is not { } through || m > through);
                return new InspectionMonthRow(m, Count(bookings.Items), Count(daysCharged.Items),
                    notListed ? null : Count(reports.Items), notListed);
            }).ToList();

            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var src in new[] { bookings.Items, daysCharged.Items, reports.Items })
                if (src is not null) foreach (var day in src) keys.Add(day.Project);

            static Dictionary<string, int>? ByProject(IReadOnlyList<ProjectDay>? items)
                => items?.GroupBy(d => d.Project, StringComparer.OrdinalIgnoreCase)
                         .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
            var b = ByProject(bookings.Items);
            var d = ByProject(daysCharged.Items);
            var r = ByProject(reports.Items);
            static int? Get(Dictionary<string, int>? map, string k) => map is null ? null : (map.TryGetValue(k, out var v) ? v : 0);

            var projects = keys.Select(k =>
            {
                var bk = Get(b, k);
                var dc = Get(d, k);
                int? gap = bk is { } x && dc is { } y ? x - y : null;
                var gapFlag = bk is { } fb && dc is { } fd ? InspectionCountRules.Flag(k, fb, fd) : string.Empty;
                var name = names is not null && names.TryGetValue(k, out var n) ? n : string.Empty;
                InspectionAllowance? allowance = null;
                int? used = null;
                if (allowances.IsAvailable)
                {
                    allowance = allowances.Allowances!.TryGetValue(k, out var a) ? a : new InspectionAllowance(AllowanceKind.NotSet, 0m, false);
                    used = allowances.UsedToDate!.TryGetValue(k, out var u) ? u : 0;
                }
                var over = allowance is { } al && used is { } us && InspectionCountRules.IsOverAllowance(al, us);
                var flag = InspectionCountRules.JoinFlags(gapFlag, over ? InspectionCountRules.FlagOverAllowance : null);
                return new InspectionProjectRow(k, name, bk, dc, Get(r, k), gap, flag, allowance, used);
            })
            .OrderByDescending(p => p.AbsGap)
            .ThenByDescending(p => (p.Bookings ?? 0) + (p.DaysCharged ?? 0))
            .ThenBy(p => p.Project, StringComparer.Ordinal)
            .ToList();

            return new InspectionsSummary
            {
                From = from, To = to,
                Bookings = bookings, DaysCharged = daysCharged, Reports = reports, Allowances = allowances,
                Months = months, Projects = projects,
            };
        }
    }
}
