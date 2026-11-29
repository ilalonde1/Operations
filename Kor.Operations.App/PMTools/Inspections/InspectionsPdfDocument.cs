#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using Kor.Operations.App.BusinessDevelopment.Briefs;

namespace Kor.Operations.PMTools.Inspections
{
    /// <summary>
    /// The Inspections PDF: the document of docs/KOR-Inspections-Bookings-vs-Deltek-2026-11-27-v8.html, filled
    /// for any date range from an <see cref="InspectionsSummary"/>, in the BdDocTemplate style and printed
    /// by headless Edge through the app's existing route (<see cref="HtmlBriefPdfGenerator.TryRenderHtmlPdf"/>,
    /// which renders a fresh, uniquely named copy each time so Edge's file:// cache never serves an old page).
    /// It carries the figures and what they mean, and deliberately no technical background: no database or
    /// table names, no file paths, no method (Ian, 27 Nov).
    /// </summary>
    internal static class InspectionsPdfDocument
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public static string DefaultFileName(InspectionsSummary s)
            => $"KOR-Inspections-{s.From:yyyy-MM-dd}-to-{s.To:yyyy-MM-dd}.pdf";

        /// <summary>Renders the PDF to <paramref name="outputPath"/>: a fresh render replaces the file, never an earlier PDF reused (review I04).</summary>
        public static HtmlBriefPdfGenerator.PdfRenderResult WritePdf(InspectionsSummary s, DateTime madeOn, string outputPath, out string? error)
            => HtmlBriefPdfGenerator.RenderHtmlPdf(BuildHtml(s, madeOn), outputPath, out error);

        /// <summary>
        /// Saves the PDF, then opens it in its default program (review D04): the message to show, or null when both
        /// worked. A save failure and an open failure are told apart: a PDF that saved but would not open says where it is.
        /// <paramref name="write"/> and <paramref name="open"/> default to the real render and <see cref="Kor.Operations.Shared.ShellOpen.Path"/>.
        /// </summary>
        internal static string? SaveAndOpen(InspectionsSummary s, DateTime madeOn, string outputPath,
            Func<string, (HtmlBriefPdfGenerator.PdfRenderResult Result, string? Error)>? write = null, Action<string>? open = null)
        {
            write ??= path => (WritePdf(s, madeOn, path, out var e), e);
            open ??= Kor.Operations.Shared.ShellOpen.Path;
            var (result, error) = write(outputPath);
            switch (result)
            {
                case HtmlBriefPdfGenerator.PdfRenderResult.Written:
                    break;
                case HtmlBriefPdfGenerator.PdfRenderResult.ReplaceFailed:
                    return "The PDF could not be saved to:\n" + outputPath + "\n\n" + error + "\n\nIf an earlier copy is open in a PDF viewer, close it and export again.";
                default:
                    return "The PDF could not be made: " + (error ?? "Microsoft Edge did not produce it.");
            }
            try
            {
                open(outputPath);
                return null;
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException)
            {
                Serilog.Log.Warning(ex, "Inspections: saved {Path} but could not open it.", outputPath);
                return "Saved to:\n" + outputPath + "\n\nIt could not be opened:\n" + ex.Message;
            }
        }

        public static string BuildHtml(InspectionsSummary s, DateTime madeOn)
        {
            var sb = new StringBuilder();
            sb.Append("<!doctype html>\n<html lang=\"en\">\n<head>\n<meta charset=\"utf-8\">\n")
              .Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\n")
              .Append("<title>Inspections: bookings, time charged and reports issued</title>\n")
              .Append("<style>\n").Append(InspectionsPdfStyle.Template).Append("\n</style>\n")
              .Append("<style>\n").Append(InspectionsPdfStyle.PageSpecific).Append("\n</style>\n")
              .Append("</head>\n<body>\n");

            // ---------- Hero ----------
            sb.Append("<header class=\"hero\">\n  <div class=\"hero__wrap fade\">\n")
              .Append("    <p class=\"hero__eyebrow\">KOR Structural &middot; Field reviews &middot; ").Append(E(LongDate(DateOnly.FromDateTime(madeOn)))).Append("</p>\n")
              .Append("    <h1>Inspections: bookings, time charged and reports issued</h1>\n")
              .Append("    <p class=\"hero__lede\"><strong>").Append(E(Lede(s))).Append("</strong></p>\n")
              .Append("  </div>\n</header>\n<div class=\"shell\">\n  <main>\n");

            // ---------- In short ----------
            sb.Append("    <section id=\"in-short\">\n      <h2>In short</h2>\n");
            sb.Append("      <p>").Append(InShortCounts(s)).Append("</p>\n");
            if (InShortReports(s) is { } reportsLine) sb.Append("      <p>").Append(reportsLine).Append("</p>\n");
            if (InShortDifferences(s) is { } diffLine) sb.Append("      <p>").Append(diffLine).Append("</p>\n");
            if (InShortAllowance(s) is { } allowanceLine) sb.Append("      <p>").Append(allowanceLine).Append("</p>\n");
            foreach (var missing in new[] { s.Bookings.IsAvailable ? null : "Bookings", s.DaysCharged.IsAvailable ? null : "Days charged", s.Reports.IsAvailable ? null : "Reports issued", s.Allowances.IsAvailable ? null : "The inspections included in each fee" })
                if (missing is not null) sb.Append("      <p><strong>").Append(E(missing)).Append(" could not be read when this was made</strong>, so it is left out rather than shown as zero.</p>\n");
            sb.Append("    </section>\n\n");

            // ---------- The three counts ----------
            sb.Append("    <section id=\"three-counts\">\n      <h2>The three counts</h2>\n      <div class=\"table-wrap\">\n        <table class=\"counts\">\n")
              .Append("          <thead><tr><th>Count</th><th>What one is</th></tr></thead>\n          <tbody>\n")
              .Append("            <tr><td>Bookings</td><td>One inspection booked through the inspection booking site, not cancelled</td></tr>\n")
              .Append("            <tr><td>Days charged</td><td>One project on one day where someone charged inspection time in Deltek. Two inspectors on the same site the same day count as one day</td></tr>\n")
              .Append("            <tr><td>Reports issued</td><td>One field-review report in the monthly reports list</td></tr>\n")
              .Append("          </tbody>\n        </table>\n      </div>\n");
            if (s.SameDayRepeatBookings is { } repeats && s.BookingsTotal is { } bt)
                sb.Append("      <p>Days charged can&rsquo;t tell two inspections on the same project on the same day apart. In this period that happened ")
                  .Append(Times(repeats)).Append(" in ").Append(N(bt)).Append(" bookings")
                  .Append(bt > 0 && repeats * 20 <= bt ? ", so it barely moves the totals." : ".").Append("</p>\n");
            sb.Append("    </section>\n\n");

            // ---------- Month by month ----------
            sb.Append("    <section id=\"by-month\">\n      <h2>").Append(E(MonthRangeTitle(s))).Append(", month by month</h2>\n");
            if (s.Months.Count > 1) sb.Append("      <div class=\"chart\">").Append(Chart(s)).Append("</div>\n");
            sb.Append("      <div class=\"table-wrap\">\n        <table class=\"num\">\n")
              .Append("          <thead><tr><th>Month</th><th>Bookings</th><th>Days charged</th><th>Reports issued</th></tr></thead>\n          <tbody>\n");
            foreach (var m in s.Months)
                sb.Append("            <tr><td>").Append(E(MonthCell(m.Month, s))).Append("</td><td>").Append(Cell(m.Bookings)).Append("</td><td>")
                  .Append(Cell(m.DaysCharged)).Append("</td><td>").Append(m.Reports is { } mr ? N(mr) : m.ReportsNotYetListed ? "not yet listed" : "n/a").Append("</td></tr>\n");
            sb.Append("            <tr class=\"total\"><td>").Append(E(RangeShort(s))).Append("</td><td>").Append(Cell(s.BookingsTotal)).Append("</td><td>")
              .Append(Cell(s.DaysChargedTotal)).Append("</td><td>").Append(Cell(s.ReportsTotal)).Append("</td></tr>\n")
              .Append("          </tbody>\n        </table>\n      </div>\n");
            if (s.Reports.IsAvailable && s.ReportsCoverageNote is { } coverage)
                sb.Append("      <p>").Append(E(coverage)).Append("</p>\n");
            sb.Append("    </section>\n\n");

            // ---------- Where they differ ----------
            if ((s.Bookings.IsAvailable && s.DaysCharged.IsAvailable) || s.Allowances.IsAvailable) AppendDifferences(sb, s);

            sb.Append("  </main>\n</div>\n</body>\n</html>\n");
            return sb.ToString();
        }

        private static void AppendDifferences(StringBuilder sb, InspectionsSummary s)
        {
            var active = s.Projects.Count(p => (p.Bookings ?? 0) > 0 || (p.DaysCharged ?? 0) > 0);
            var flagged = s.Flagged;
            var gapsRead = s.Bookings.IsAvailable && s.DaysCharged.IsAvailable;
            sb.Append("    <section id=\"differences\">\n      <h2>Where they differ</h2>\n");
            if (flagged.Count == 0)
            {
                sb.Append("      <p>None of the ").Append(N(active)).Append(" projects with inspections in this period ");
                if (gapsRead) sb.Append("differ by more than ").Append(InspectionCountRules.GapTolerance).Append(" between bookings and days charged");
                if (gapsRead && s.Allowances.IsAvailable) sb.Append(", and none is ");
                else if (s.Allowances.IsAvailable) sb.Append("is ");
                if (s.Allowances.IsAvailable) sb.Append("over the inspections included in its fee");
                sb.Append(".</p>\n    </section>\n\n");
                return;
            }
            var kinds = new List<string>();
            if (gapsRead) kinds.Add("inspected but never booked, time charged to the wrong project, or bookings and days charged more than " + InspectionCountRules.GapTolerance + " apart");
            if (s.Allowances.IsAvailable) kinds.Add("more inspections used to date than the fee includes");
            sb.Append("      <p>").Append(N(flagged.Count)).Append(" of the ").Append(N(s.Projects.Count))
              .Append(" projects in this period are flagged: ").Append(E(string.Join("; or ", kinds))).Append(". ")
              .Append("Included is the number of inspections in the fee; used to date counts days charged over the whole job, not only this period.</p>\n")
              .Append("      <div class=\"table-wrap\">\n        <table class=\"num diff\">\n")
              .Append("          <thead><tr><th>Project</th><th>Bookings</th><th>Days charged</th><th>Difference</th><th>Included</th><th>Used to date</th><th>Left</th></tr></thead>\n          <tbody>\n");
            var groups = new (string Flag, string Heading)[]
            {
                (InspectionCountRules.FlagNeverBooked, "Inspected but never booked"),
                (InspectionCountRules.FlagChargedTo99999, "Inspection time charged to the wrong project"),
                (InspectionCountRules.FlagMoreBookings, "More bookings than days charged"),
                (InspectionCountRules.FlagMoreDays, "More days charged than bookings"),
                (InspectionCountRules.FlagOverAllowance, "Over the inspections included in the fee"),
            };
            foreach (var (flag, heading) in groups)
            {
                var rows = flagged.Where(p => p.HasFlag(flag)).ToList();
                if (rows.Count == 0) continue;
                sb.Append("            <tr class=\"grp\"><td colspan=\"7\">").Append(E(heading)).Append("</td></tr>\n");
                foreach (var p in rows)
                    sb.Append("            <tr><td>").Append(E((p.Project + " " + p.Name).Trim())).Append("</td><td>").Append(Cell(p.Bookings))
                      .Append("</td><td>").Append(Cell(p.DaysCharged)).Append("</td><td>").Append(Signed(p.Gap))
                      .Append("</td><td>").Append(p.Allowance is null ? "&ndash;" : E(p.IncludedText))
                      .Append("</td><td>").Append(Cell(p.UsedToDate))
                      .Append("</td><td>").Append(p.Left is { } left ? SignedDecimal(left) : "").Append("</td></tr>\n");
            }
            sb.Append("          </tbody>\n        </table>\n      </div>\n");
            if (flagged.Any(p => p.HasFlag(InspectionCountRules.FlagMoreBookings)))
                sb.Append("      <p>More bookings than days charged means either two bookings on the same day, or a booking that never took place.</p>\n");
            sb.Append("    </section>\n\n");
        }

        // ---------- Sentences ----------

        private static string Lede(InspectionsSummary s)
        {
            if (s.BookingsTotal is { } b && s.DaysChargedTotal is { } d)
            {
                var pct = Pct(b, d);
                return pct <= AgreeWithinPercent
                    ? $"Bookings and days charged agree to within {pct}% for {RangeShort(s)}."
                    : $"Bookings and days charged are {pct}% apart for {RangeShort(s)}.";
            }
            return "Bookings, days charged and reports issued for " + RangeShort(s) + ".";
        }

        private static string InShortCounts(InspectionsSummary s)
        {
            var range = E(InspectionsViewModel.RangeText(s.From, s.To));
            if (s.BookingsTotal is { } b && s.DaysChargedTotal is { } d)
                return $"From {range} there were <strong>{N(b)} bookings</strong> against <strong>{N(d)} days of inspection time charged in Deltek</strong>, "
                       + AgreementPhrase(b, d);
            if (s.BookingsTotal is { } bo) return $"From {range} there were <strong>{N(bo)} bookings</strong>.";
            if (s.DaysChargedTotal is { } dd) return $"From {range} there were <strong>{N(dd)} days of inspection time charged in Deltek</strong>.";
            return $"From {range}.";
        }

        /// <summary>How the two totals compare, on the same threshold as the lede: "within N%" only up to 3%, "N% apart" beyond it.</summary>
        internal static string AgreementPhrase(int bookings, int days)
        {
            if (bookings == days) return "the same number.";
            var pct = Pct(bookings, days);
            return pct <= AgreeWithinPercent ? $"within {pct}%." : $"{pct}% apart.";
        }

        /// <summary>Totals this close are said to agree ("within N%"); further apart, the PDF says how far.</summary>
        internal const int AgreeWithinPercent = 3;

        private static string? InShortAllowance(InspectionsSummary s)
        {
            if (s.OverAllowanceCount is not { } n) return null;
            var withNumber = s.Projects.Count(p => p.Allowance is { Kind: AllowanceKind.Number });
            if (n == 0) return $"None of the {N(withNumber)} projects with a number of inspections in the fee has used more than it includes.";
            return $"<strong>{N(n)} of the {N(withNumber)} projects</strong> with a number of inspections in the fee {(n == 1 ? "has" : "have")} used more than it includes, counting the whole job to date.";
        }

        private static string? InShortReports(InspectionsSummary s)
        {
            if (!s.Reports.IsAvailable) return null;
            var complete = s.Months.Where(m => m.Reports is not null).ToList();
            if (complete.Count == 0) return "No month in this period has its reports list.";
            var r = complete.Sum(m => m.Reports ?? 0);
            var span = complete.Count == s.Months.Count ? "For the same period" : $"For {E(MonthList(complete.Select(m => m.Month).ToList(), s))}, the months with a reports list";
            var parts = new List<string>();
            if (s.Bookings.IsAvailable) parts.Add(N(complete.Sum(m => m.Bookings ?? 0)) + " bookings");
            if (s.DaysCharged.IsAvailable) parts.Add(N(complete.Sum(m => m.DaysCharged ?? 0)) + " days charged");
            return parts.Count == 0
                ? $"{span}: <strong>{N(r)} reports issued</strong>."
                : $"{span}: <strong>{N(r)} reports issued</strong>, against {string.Join(" and ", parts)}.";
        }

        private static string? InShortDifferences(InspectionsSummary s)
        {
            if (!s.Bookings.IsAvailable || !s.DaysCharged.IsAvailable) return null;
            var f = s.Differing;
            if (f.Count == 0) return "No project differs by more than " + InspectionCountRules.GapTolerance + " between bookings and days charged.";
            var kinds = new List<string>();
            if (f.Any(p => p.HasFlag(InspectionCountRules.FlagNeverBooked))) kinds.Add("projects inspected but never booked");
            if (f.Any(p => p.HasFlag(InspectionCountRules.FlagChargedTo99999))) kinds.Add("inspection time charged to Vacation");
            if (f.Any(p => p.HasFlag(InspectionCountRules.FlagMoreBookings))) kinds.Add("projects with more bookings than days charged");
            if (f.Any(p => p.HasFlag(InspectionCountRules.FlagMoreDays))) kinds.Add("projects with more days charged than bookings");
            return "The differences are " + N(f.Count) + (f.Count == 1 ? " project: " : " projects: ") + E(JoinAnd(kinds)) + ".";
        }

        // ---------- Chart ----------

        /// <summary>The month chart, drawn the way the reference draws it (same scale marks, colours and type), with reports as a third line.</summary>
        private static string Chart(InspectionsSummary s)
        {
            var months = s.Months;
            var n = months.Count;
            var max = months.SelectMany(m => new[] { m.Bookings ?? 0, m.DaysCharged ?? 0, m.Reports ?? 0 }).DefaultIfEmpty(0).Max();
            // As the reference: the plot runs to about 10% above the highest month, grid lines at round steps below it.
            var step = TickStep(max);
            var top = Math.Max(step, max * 1.09);
            double X(int i) => n == 1 ? 360 : 60 + i * (600.0 / (n - 1));
            double Y(double v) => 250 - v / top * 200;
            var o = new StringBuilder();
            o.Append("<svg viewBox='0 0 700 300' role='img' aria-label='Bookings, days charged and reports issued by month' style='width:100%;height:auto;font-family:var(--sans);font-size:12px'>\n");
            for (var v = 0; v <= top; v += step)
                o.Append(F($"<line x1='50' x2='670' y1='{Y(v):0.0}' y2='{Y(v):0.0}' stroke='#E5E4E1'/><text x='44' y='{Y(v) + 4:0.0}' text-anchor='end' fill='#8A97A2'>{v}</text>\n"));
            static string Dash(InspectionSeries series) => series.PdfDash is { } d ? $" stroke-dasharray='{d}'" : string.Empty;
            void Series(Func<InspectionMonthRow, int?> pick, InspectionSeries series)
            {
                var colour = series.Hex;
                var width = series.PdfStrokeWidth;
                var dash = Dash(series);
                var pts = months.Select((m, i) => (i, v: pick(m))).Where(p => p.v is not null).ToList();
                if (pts.Count == 0) return;
                o.Append(F($"<polyline fill='none' stroke='{colour}' stroke-width='{width}'{dash} points='"))
                 .Append(string.Join(" ", pts.Select(p => F($"{X(p.i):0.#},{Y(p.v!.Value):0.0}")))).Append("'/>\n");
                foreach (var p in pts) o.Append(F($"<circle cx='{X(p.i):0.#}' cy='{Y(p.v!.Value):0.0}' r='3.5' fill='{colour}'/>\n"));
            }
            Series(m => m.DaysCharged, InspectionSeries.DaysCharged);
            Series(m => m.Reports, InspectionSeries.Reports);
            Series(m => m.Bookings, InspectionSeries.Bookings);
            for (var i = 0; i < n; i++)
                o.Append(F($"<text x='{X(i):0.#}' y='270' text-anchor='middle' fill='#55636F'>{months[i].Month.ToString(n > 12 ? "MMM yy" : "MMM", Inv)}</text>\n"));
            var legendX = new[] { 60, 180, 320 };
            for (var i = 0; i < InspectionSeries.All.Length; i++)
            {
                var series = InspectionSeries.All[i];
                o.Append(F($"<line x1='{legendX[i]}' x2='{legendX[i] + 24}' y1='18' y2='18' stroke='{series.Hex}' stroke-width='{series.PdfStrokeWidth}'{Dash(series)}/><text x='{legendX[i] + 30}' y='22' fill='#1C2530'>"))
                 .Append(E(series.Name)).Append("</text>\n");
            }
            o.Append("</svg>");
            return o.ToString();
        }

        /// <summary>A round grid step (1, 2 or 5 times a power of ten) giving two or three lines up to <paramref name="max"/>: 220 gives 100.</summary>
        private static int TickStep(int max)
        {
            if (max <= 2) return 1;
            var pow = (int)Math.Pow(10, Math.Floor(Math.Log10(max)));
            foreach (var m in new[] { 1, 2, 5, 10 })
                if (max / (pow * m) <= 3) return pow * m;
            return pow * 10;
        }

        // ---------- Formatting ----------

        private static string E(string? s) => WebUtility.HtmlEncode(s ?? string.Empty);
        private static string F(FormattableString f) => f.ToString(Inv);
        private static string N(int v) => v.ToString("N0", Inv);
        private static string Cell(int? v) => v is { } x ? N(x) : "&ndash;";
        private static string Signed(int? v) => v switch { null => "&ndash;", > 0 => "+" + N(v.Value), < 0 => "&minus;" + N(-v.Value), _ => "0" };
        private static string SignedDecimal(decimal v) => v < 0 ? "&minus;" + (-v).ToString("#,0.##", Inv) : v.ToString("#,0.##", Inv);
        private static string Times(int n) => n == 1 ? "once" : n == 2 ? "twice" : N(n) + " times";
        /// <summary>How far apart two counts are, as a whole percent of the larger, rounded UP so "within N%" is never an understatement.</summary>
        internal static int Pct(int a, int b) => Math.Max(a, b) == 0 ? 0 : (int)Math.Ceiling(Math.Abs(a - b) * 100.0 / Math.Max(a, b));
        private static string LongDate(DateOnly d) => d.ToString("d MMMM yyyy", Inv);
        /// <summary>"June to October" for consecutive months, else "July, September and October"; the year is given when the range spans two.</summary>
        private static string MonthList(IReadOnlyList<DateOnly> months, InspectionsSummary s)
        {
            var fmt = s.From.Year == s.To.Year ? "MMMM" : "MMMM yyyy";
            if (months.Count == 1) return months[0].ToString(fmt, Inv);
            var consecutive = months.Zip(months.Skip(1), (a, b) => b == a.AddMonths(1)).All(x => x);
            return consecutive
                ? months[0].ToString(fmt, Inv) + " to " + months[^1].ToString(fmt, Inv)
                : JoinAnd(months.Select(m => m.ToString(fmt, Inv)).ToList());
        }

        private static string JoinAnd(IReadOnlyList<string> parts) => parts.Count switch
        {
            0 => string.Empty,
            1 => parts[0],
            _ => string.Join(", ", parts.Take(parts.Count - 1)) + " and " + parts[^1],
        };

        /// <summary>"1 June to 31 October 2026"; the year is given once when both ends share it.</summary>
        internal static string RangeShort(InspectionsSummary s)
            => s.From.Year == s.To.Year
                ? s.From.ToString("d MMMM", Inv) + " to " + s.To.ToString("d MMMM yyyy", Inv)
                : s.From.ToString("d MMMM yyyy", Inv) + " to " + s.To.ToString("d MMMM yyyy", Inv);

        private static string MonthRangeTitle(InspectionsSummary s)
        {
            var a = s.Months[0].Month;
            var b = s.Months[^1].Month;
            return a == b ? a.ToString("MMMM yyyy", Inv) : a.ToString(a.Year == b.Year ? "MMMM" : "MMMM yyyy", Inv) + " to " + b.ToString("MMMM yyyy", Inv);
        }

        /// <summary>A month row's label; a month the range only partly covers says so ("November, to the 27th").</summary>
        private static string MonthCell(DateOnly month, InspectionsSummary s)
        {
            var label = month.ToString(s.From.Year == s.To.Year ? "MMMM" : "MMMM yyyy", Inv);
            var end = month.AddMonths(1).AddDays(-1);
            if (s.From > month && s.To < end) return label + $", {Ordinal(s.From.Day)} to {Ordinal(s.To.Day)}";
            if (s.From > month) return label + $", from the {Ordinal(s.From.Day)}";
            if (s.To < end) return label + $", to the {Ordinal(s.To.Day)}";
            return label;
        }

        private static string Ordinal(int d) => d + ((d % 100) is 11 or 12 or 13 ? "th" : (d % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" });
    }
}
