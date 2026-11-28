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

    internal sealed record InspectionMonthRow(DateOnly Month, int? Bookings, int? DaysCharged, int? Reports, bool ReportsNotYetListed)
    {
        public string MonthLabel => Month.ToString("MMM yyyy", System.Globalization.CultureInfo.InvariantCulture);
    }

    internal sealed record InspectionProjectRow(string Project, string Name, int? Bookings, int? DaysCharged, int? Reports, int? Gap, string Flag)
    {
        public int AbsGap => Gap is { } g ? Math.Abs(g) : 0;
    }

    /// <summary>Everything the window and the PDF show for one date range, built once from the three sources.</summary>
    internal sealed class InspectionsSummary
    {
        public required DateOnly From { get; init; }
        public required DateOnly To { get; init; }
        public required InspectionSource Bookings { get; init; }
        public required InspectionSource DaysCharged { get; init; }
        public required ReportsSource Reports { get; init; }
        public required IReadOnlyList<InspectionMonthRow> Months { get; init; }
        public required IReadOnlyList<InspectionProjectRow> Projects { get; init; }

        public int? BookingsTotal => Bookings.Items?.Count;
        public int? DaysChargedTotal => DaysCharged.Items?.Count;
        public int? ReportsTotal => Reports.Items?.Count;

        /// <summary>Bookings that share a project and a day with another booking: what days charged cannot see.</summary>
        public int? SameDayRepeatBookings => Bookings.Items is { } b ? b.Count - b.Distinct().Count() : null;

        /// <summary>Months inside the range whose reports are not listed yet (the list for month M is written on the 1st of M+1).</summary>
        public IReadOnlyList<DateOnly> MonthsAwaitingReports => Months.Where(m => m.ReportsNotYetListed).Select(m => m.Month).ToList();

        public IReadOnlyList<InspectionProjectRow> Flagged => Projects.Where(p => p.Flag.Length > 0).ToList();

        public static InspectionsSummary Build(
            DateOnly from, DateOnly to,
            InspectionSource bookings, InspectionSource daysCharged, ReportsSource reports,
            IReadOnlyDictionary<string, string>? names)
        {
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
                var flag = bk is { } fb && dc is { } fd ? InspectionCountRules.Flag(k, fb, fd) : string.Empty;
                var name = names is not null && names.TryGetValue(k, out var n) ? n : string.Empty;
                return new InspectionProjectRow(k, name, bk, dc, Get(r, k), gap, flag);
            })
            .OrderByDescending(p => p.AbsGap)
            .ThenByDescending(p => (p.Bookings ?? 0) + (p.DaysCharged ?? 0))
            .ThenBy(p => p.Project, StringComparer.Ordinal)
            .ToList();

            return new InspectionsSummary
            {
                From = from, To = to,
                Bookings = bookings, DaysCharged = daysCharged, Reports = reports,
                Months = months, Projects = projects,
            };
        }
    }
}
