#nullable enable
using System;
using System.Collections.Generic;

namespace Kor.Operations.PMTools
{
    /// <summary>
    /// The window of hours Staff Utilization reads. It used to be fixed at a rolling 12 weeks; Jim asked on
    /// 18 Dec 2026 to "be able to set the period and not just have it defaulted to 12 weeks" (Ian: "Yep";
    /// board row 10364). Twelve weeks stays the default so the screen opens as it always has.
    /// </summary>
    public sealed class StaffUtilizationPeriod
    {
        private StaffUtilizationPeriod(string label, string shortLabel, int days, string? span = null)
        {
            Label = label;
            ShortLabel = shortLabel;
            Span = span ?? "the last " + label;
            Days = days;
        }

        /// <summary>What the picker shows, e.g. "12 weeks" or "Year to date".</summary>
        public string Label { get; }

        /// <summary>Column-header prefix, e.g. "12-Wk" or "YTD".</summary>
        public string ShortLabel { get; }

        /// <summary>The period as it reads inside a sentence: "the last 12 weeks", or "the year to date" (never
        /// "the last Year to date", which the subtitle and the Ask AI context said on 19 Dec when built from Label).</summary>
        public string Span { get; }

        /// <summary>Calendar days in the period, today included; the query reads [today + 1 - Days, today + 1).</summary>
        public int Days { get; }

        /// <summary>This period as of <paramref name="today"/>: the year to date runs from 1 January to that day (a window
        /// left open overnight used to keep yesterday's day count and start on 2 January); the others do not change.</summary>
        public StaffUtilizationPeriod On(DateTime today) => ShortLabel == YtdShortLabel ? YearToDate(today) : this;

        private const string YtdShortLabel = "YTD";
        private static StaffUtilizationPeriod YearToDate(DateTime today)
            => new("Year to date", YtdShortLabel, (today.Date - new DateTime(today.Year, 1, 1)).Days + 1, "the year to date"); // D40: 1 Jan to today, both read

        /// <summary>Weeks the average divides by: Days / 7 (84 days = 12, as before).</summary>
        public double Weeks => Days / 7.0;

        /// <summary>The full-time week, hours (the Utilization % target and the weekly "vs 37.5" column).</summary>
        public const double WeekTarget = 37.5;

        /// <summary>D40 (Codex 20 Dec): the first day read. The window is [StartFrom, EndBefore): exactly
        /// <see cref="Days"/> dates ending today. It used to be today - Days with no end, 85 dates and any
        /// future-dated line.</summary>
        public DateTime StartFrom(DateTime today) => today.Date.AddDays(1 - Days);

        /// <summary>D40: the day after the as-of date; nothing on or after it is read (future-dated time).</summary>
        public static DateTime EndBefore(DateTime today) => today.Date.AddDays(1);

        /// <summary>D40: This Week is the 7 dates ending today (it was today - 7 onward: 8 dates).</summary>
        public static DateTime ThisWeekStart(DateTime today) => today.Date.AddDays(-6);

        /// <summary>D40: the 4-Wk Avg reads the 28 dates ending today (it was today - 28 onward: 29 dates).</summary>
        public static DateTime FourWeekStart(DateTime today) => today.Date.AddDays(-27);

        public override string ToString() => Label;

        public static StaffUtilizationPeriod Weeks12 { get; } = new("12 weeks", "12-Wk", 84);

        /// <summary>The shortest period offered. The hours query reads from the period start, and the This Week
        /// and 4-Wk Avg columns need the last 28 days inside it.</summary>
        public const int MinDays = 28;

        /// <summary>The picker's choices for <paramref name="today"/>: 4, 8, 12, 26 and 52 weeks, and the
        /// year to date once the year is at least <see cref="MinDays"/> days old (before that it would cut the
        /// 4-Wk Avg short and still call itself four weeks). 12 weeks is <see cref="Weeks12"/> itself, the default.</summary>
        public static IReadOnlyList<StaffUtilizationPeriod> Options(DateTime today)
        {
            var list = new List<StaffUtilizationPeriod>
            {
                new("4 weeks", "4-Wk", 28),
                new("8 weeks", "8-Wk", 56),
                Weeks12,
                new("26 weeks", "26-Wk", 182),
                new("52 weeks", "52-Wk", 364),
            };
            var ytd = YearToDate(today);
            if (ytd.Days >= MinDays)
                list.Add(ytd);
            return list;
        }
    }
}
