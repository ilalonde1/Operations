#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Kor.Operations.PMTools.Inspections;
using Xunit;

namespace Kor.Operations.App.Tests.PMTools;

/// <summary>
/// The Inspections page's counting rules (row 2417), against the reference semantics of the 27 Nov 2026
/// scripts (docs/KOR-Inspections-Bookings-vs-Deltek-2026-11-27-sources).
///
/// Covers: bookings (cancelled and TEST excluded, project key from '30123-01'), days charged (zero-hour,
/// missing-hour and rejected lines excluded, one day per project per date, future dates dropped), reports
/// (date and project parsed from the file name, the Project column as fallback, simulated rows dropped,
/// both list layouts), list month and "listed through", month bucketing, the four flags and the grid order,
/// unavailable sources staying unavailable (never zero), and the PDF carrying no technical background.
/// Does NOT cover: the SQL the live sources run (the Pacific-date conversion happens in SQL), the share
/// being reachable, or how the window looks (InspectionsWindowRenderTests). A same-class fault it would
/// NOT catch: a booking stored with a local rather than UTC StartUtc, which shifts its day in SQL before
/// these rules ever see it.
/// </summary>
public sealed class InspectionCountRulesTests
{
    private static DateOnly D(int y, int m, int d) => new(y, m, d);

    // ---------- Bookings ----------

    [Theory]
    [InlineData("31187", "Assigned", true)]
    [InlineData("31187", "Unassigned", true)]
    [InlineData("31187", "Completed", true)]
    [InlineData("31187", "Cancelled", false)]
    [InlineData("31187", "cancelled", false)]
    [InlineData("TEST-01", "Assigned", false)]
    [InlineData("test 2", "Assigned", false)]
    [InlineData(null, "Assigned", false)]
    [InlineData("31187", null, false)]
    public void A_booking_counts_unless_cancelled_or_a_test(string? project, string? status, bool counts)
        => Assert.Equal(counts, InspectionCountRules.IsCountableBooking(project, status));

    [Theory]
    [InlineData("31187", "31187")]
    [InlineData("30123-01", "30123")]
    [InlineData("  30123-01", "30123")]
    [InlineData("3012", "3012")]
    public void The_project_key_is_the_first_five_characters(string number, string key)
        => Assert.Equal(key, InspectionCountRules.ProjectKey(number));

    [Fact]
    public void Bookings_count_one_per_booking_inside_the_range()
    {
        var rows = new (string?, string?, DateOnly)[]
        {
            ("31187", "Assigned", D(2026, 6, 1)),
            ("31187", "Assigned", D(2026, 6, 1)),      // two bookings on one day stay two
            ("30123-01", "Unassigned", D(2026, 6, 2)),
            ("30123", "Cancelled", D(2026, 6, 3)),
            ("TEST1", "Assigned", D(2026, 6, 3)),
            ("31187", "Assigned", D(2026, 5, 31)),     // before the range
            ("31187", "Assigned", D(2026, 7, 1)),      // after the range
        };
        var counted = InspectionCountRules.CountBookings(rows, D(2026, 6, 1), D(2026, 6, 30));
        Assert.True(counted.Count == 3, $"EXPECTED 3 bookings; ACTUAL {counted.Count}");
        Assert.Equal(2, counted.Count(b => b.Project == "31187"));
        Assert.Equal(1, counted.Count(b => b.Project == "30123"));
    }

    // ---------- Days charged ----------

    [Theory]
    [InlineData(4.0, null, true)]
    [InlineData(4.0, "", true)]
    [InlineData(4.0, "A", true)]
    [InlineData(0.5, "S", true)]
    [InlineData(0.0, null, false)]
    [InlineData(-1.0, null, false)]
    [InlineData(4.0, "R", false)]
    [InlineData(4.0, "r ", false)]
    public void A_line_is_charged_time_when_it_has_hours_and_is_not_rejected(double hours, string? status, bool charged)
        => Assert.Equal(charged, InspectionCountRules.IsChargedLine(hours, status));

    [Fact]
    public void A_line_with_no_hours_figure_is_not_charged_time()
        => Assert.False(InspectionCountRules.IsChargedLine(null, null));

    [Fact]
    public void Days_charged_are_one_per_project_per_date()
    {
        var lines = new[]
        {
            new InspectionTimeLine("31187-01", D(2026, 6, 4), 3, null),
            new InspectionTimeLine("31187-01", D(2026, 6, 4), 2, null),   // second inspector, same site, same day
            new InspectionTimeLine("31187-02", D(2026, 6, 4), 1, null),   // another phase of the same project
            new InspectionTimeLine("31187-01", D(2026, 6, 5), 0, null),   // no hours
            new InspectionTimeLine("31187-01", D(2026, 6, 6), 4, "R"),    // rejected
            new InspectionTimeLine("30123", D(2026, 6, 4), 2, null),
            new InspectionTimeLine("30123", D(2026, 6, 9), 2, null),      // after today
        };
        var days = InspectionCountRules.CountDaysCharged(lines, D(2026, 6, 1), D(2026, 6, 30), today: D(2026, 6, 8));
        Assert.True(days.Count == 2, $"EXPECTED 2 days charged (31187 and 30123 on 4 June); ACTUAL {days.Count}: {string.Join(", ", days)}");
        Assert.Contains(new ProjectDay("31187", D(2026, 6, 4)), days);
        Assert.Contains(new ProjectDay("30123", D(2026, 6, 4)), days);
    }

    // ---------- Reports ----------

    [Theory]
    [InlineData("31064-01 CRM 2026-09-17 Report 01.pdf", "31064-01 (Somewhere)", "31064", 2026, 9, 17)]
    [InlineData("CRM 2026-10-02 Report 03.pdf", "30996-01 (Gardena South)", "30996", 2026, 10, 2)]   // project from the Project column
    [InlineData(" 01783-01 CRM 2026-10-14 Report 01.pdf", "", "01783", 2026, 10, 14)]
    public void A_report_takes_its_date_and_project_from_the_file_name(string file, string project, string key, int y, int m, int d)
    {
        Assert.True(InspectionCountRules.TryParseReport(file, project, out var report));
        Assert.Equal(new ProjectDay(key, D(y, m, d)), report);
    }

    [Theory]
    [InlineData("31064-01 CRM Report 01.pdf", "31064-01")]          // no date
    [InlineData("31064-01 CRM 2026-02-30 Report 01.pdf", "31064-01")] // not a date
    [InlineData("CRM 2026-09-17 Report 01.pdf", "Misc")]             // no project anywhere
    [InlineData("", "31064-01")]
    public void A_row_without_a_date_or_a_project_is_not_a_report(string file, string project)
        => Assert.False(InspectionCountRules.TryParseReport(file, project, out _));

    [Fact]
    public void Both_list_layouts_parse_and_simulated_rows_are_dropped()
    {
        var older = new[]
        {
            "﻿\"Project\",\"FileName\",\"Destination\",\"Time\",\"Simulated\"",
            "\"01668-01 (536 E 30 Ave Vancouver)\",\"01668-01 CRM 2026-05-09 Report 01.pdf\",\"_FIELD REVIEWS TO INITIAL/CatchAll\",\"2026-06-01 00:13:19\",\"False\"",
        };
        var newer = new[]
        {
            "Project,FileName,Destination,Time,Status,Note,Simulated",
            "01783-01 (Bean Around the World North Vancouver),01783-01 CRM 2026-10-14 Report 01.pdf,_FIELD REVIEWS TO INITIAL/CatchAll/01783-01 CRM 2026-10-14 Report 01.pdf,2026-11-01 00:09:42,Moved,,False",
            "\"31000-01 (A, B and C)\",31000-01 CRM 2026-10-20 Report 02.pdf,x,2026-11-01 00:09:42,Failed,\"EOR folder unresolved\",False",
            "31001-01 (Shadow),31001-01 CRM 2026-10-21 Report 01.pdf,x,2026-11-01 00:09:42,WouldMove,,True",
        };
        var rows = InspectionCountRules.ParseReportList(older).Concat(InspectionCountRules.ParseReportList(newer)).ToList();
        Assert.Equal(4, rows.Count);
        Assert.Equal("31000-01 (A, B and C)", rows[2].Project);
        var reports = InspectionCountRules.CountReports(rows, D(2026, 5, 1), D(2026, 10, 31));
        Assert.True(reports.Count == 3, $"EXPECTED 3 reports (the simulated row dropped); ACTUAL {reports.Count}");
        Assert.DoesNotContain(reports, r => r.Project == "31001");
    }

    [Fact]
    public void A_reports_list_is_named_for_the_month_after_the_reports_it_holds()
    {
        Assert.True(InspectionCountRules.TryParseListMonth("Move_Reports_Audit_11-2026.csv", out var nov));
        Assert.Equal(D(2026, 11, 1), nov);
        Assert.False(InspectionCountRules.TryParseListMonth("Move_ToSend_Audit_11-2026.csv", out _));
        Assert.False(InspectionCountRules.TryParseListMonth("Move_Reports_Audit_13-2026.csv", out _));
        Assert.Equal(D(2026, 10, 1), InspectionCountRules.ReportsListedThrough(new[] { D(2026, 6, 1), D(2026, 11, 1), D(2025, 12, 1) }));
        Assert.Null(InspectionCountRules.ReportsListedThrough(Array.Empty<DateOnly>()));
    }

    // ---------- Months ----------

    [Fact]
    public void Counts_are_bucketed_by_calendar_month_and_months_not_yet_listed_have_no_report_count()
    {
        var bookings = InspectionSource.Of(new[] { new ProjectDay("31187", D(2026, 9, 30)), new ProjectDay("31187", D(2026, 10, 1)), new ProjectDay("31187", D(2026, 11, 2)) });
        var days = InspectionSource.Of(new[] { new ProjectDay("31187", D(2026, 10, 1)) });
        // A report written 2 Oct for a 30 Sep visit lands in October: reports are compared by month, never by day.
        var reports = new ReportsSource(new[] { new ProjectDay("31187", D(2026, 10, 2)) }, null, ListedThrough: D(2026, 10, 1));
        var s = InspectionsSummary.Build(D(2026, 9, 15), D(2026, 11, 27), bookings, days, reports, null);

        Assert.Equal(new[] { D(2026, 9, 1), D(2026, 10, 1), D(2026, 11, 1) }, s.Months.Select(m => m.Month));
        Assert.Equal(new int?[] { 1, 1, 1 }, s.Months.Select(m => m.Bookings));
        Assert.Equal(new int?[] { 0, 1, 0 }, s.Months.Select(m => m.DaysCharged));
        Assert.Equal(new int?[] { 0, 1, null }, s.Months.Select(m => m.Reports));
        Assert.Equal(new[] { D(2026, 11, 1) }, s.MonthsAwaitingReports);
        Assert.Equal(3, s.BookingsTotal);
        Assert.Equal(1, s.ReportsTotal);
    }

    [Fact]
    public void An_unavailable_source_is_never_shown_as_zero()
    {
        var s = InspectionsSummary.Build(D(2026, 6, 1), D(2026, 6, 30),
            InspectionSource.Missing("Bookings unavailable: no sign-in."),
            InspectionSource.Of(new[] { new ProjectDay("31187", D(2026, 6, 4)) }),
            new ReportsSource(Array.Empty<ProjectDay>(), null, D(2026, 6, 1)), null);
        Assert.Null(s.BookingsTotal);
        Assert.Equal(1, s.DaysChargedTotal);
        Assert.Null(s.Months.Single().Bookings);
        var row = s.Projects.Single();
        Assert.Null(row.Bookings);
        Assert.Null(row.Gap);
        Assert.Equal(string.Empty, row.Flag);   // a flag needs both counts
    }

    // ---------- Flags and order ----------

    [Theory]
    [InlineData("31084", 0, 23, InspectionCountRules.FlagNeverBooked)]
    [InlineData("99999", 0, 10, InspectionCountRules.FlagChargedTo99999)]
    [InlineData("99999", 2, 2, InspectionCountRules.FlagChargedTo99999)]
    [InlineData("30996", 77, 67, InspectionCountRules.FlagMoreBookings)]
    [InlineData("30953", 12, 9, InspectionCountRules.FlagMoreBookings)]
    [InlineData("31178", 27, 30, InspectionCountRules.FlagMoreDays)]
    [InlineData("31000", 10, 8, "")]      // a gap of 2 is within tolerance
    [InlineData("31000", 8, 10, "")]
    [InlineData("31000", 3, 0, InspectionCountRules.FlagMoreBookings)]
    [InlineData("31000", 0, 0, "")]
    public void Flags(string project, int bookings, int days, string flag)
        => Assert.Equal(flag, InspectionCountRules.Flag(project, bookings, days));

    [Fact]
    public void Projects_are_sorted_by_the_size_of_the_gap_either_way()
    {
        var b = new List<ProjectDay>();
        var d = new List<ProjectDay>();
        void Add(List<ProjectDay> list, string p, int n) { for (var i = 0; i < n; i++) list.Add(new ProjectDay(p, D(2026, 6, 1).AddDays(i))); }
        Add(b, "30996", 77); Add(d, "30996", 67);   // +10
        Add(d, "31084", 23);                         // -23
        Add(b, "31178", 27); Add(d, "31178", 30);   // -3
        Add(b, "31000", 5); Add(d, "31000", 5);     // 0
        var s = InspectionsSummary.Build(D(2026, 6, 1), D(2026, 12, 31), InspectionSource.Of(b), InspectionSource.Of(d),
            new ReportsSource(Array.Empty<ProjectDay>(), null, D(2026, 12, 1)), new Dictionary<string, string> { ["31084"] = "6th & Palm, San Diego" });
        Assert.Equal(new[] { "31084", "30996", "31178", "31000" }, s.Projects.Select(p => p.Project));
        Assert.Equal(-23, s.Projects[0].Gap);
        Assert.Equal("6th & Palm, San Diego", s.Projects[0].Name);
        Assert.Equal(3, s.Flagged.Count);
    }

    [Fact]
    public void Repeat_bookings_on_one_project_and_day_are_counted()
    {
        var s = InspectionsSummary.Build(D(2026, 6, 1), D(2026, 6, 30),
            InspectionSource.Of(new[] { new ProjectDay("1", D(2026, 6, 1)), new ProjectDay("1", D(2026, 6, 1)), new ProjectDay("1", D(2026, 6, 2)) }),
            InspectionSource.Of(Array.Empty<ProjectDay>()), new ReportsSource(Array.Empty<ProjectDay>(), null, D(2026, 6, 1)), null);
        Assert.Equal(1, s.SameDayRepeatBookings);
    }

    // ---------- The PDF ----------

    [Fact]
    public void The_pdf_carries_figures_and_no_technical_background()
    {
        var s = FixtureSummary();
        var html = InspectionsPdfDocument.BuildHtml(s, new DateTime(2026, 11, 27));
        foreach (var banned in new[] { "tkDetail", "KorInspections", "LaborCode", "Bookings table", "SELECT", "SQL", ".csv", "Move_Reports", "KOR-FS01", @"\\", "ODBC", "WBS1", "StartUtc" })
            Assert.False(html.Contains(banned, StringComparison.OrdinalIgnoreCase), $"The PDF must carry no technical background; it contains '{banned}'.");
        Assert.Contains("<strong>953 bookings</strong>", html);
        Assert.Contains("978 days of inspection time charged in Deltek", html);
        Assert.Contains("947 reports issued", html);
        Assert.Contains("Inspected but never booked", html);
        Assert.Contains("31084 6th &amp; Palm, San Diego", html);
        Assert.Contains(InspectionsPdfStyle.Template, html);   // the template block, verbatim
    }

    [Theory]
    [InlineData(1117, 1102, 2)]   // 1.3% -> "within 2%", as the reference says
    [InlineData(953, 978, 3)]
    [InlineData(10, 10, 0)]
    [InlineData(0, 0, 0)]
    public void Percent_apart_rounds_up(int a, int b, int pct)
        => Assert.Equal(pct, InspectionsPdfDocument.Pct(a, b));

    /// <summary>A small summary shaped like 1 June to 31 October 2026: totals 953 / 978 / 947 and a few flagged projects.</summary>
    internal static InspectionsSummary FixtureSummary()
    {
        var from = D(2026, 6, 1);
        var to = D(2026, 10, 31);
        var b = new List<ProjectDay>();
        var d = new List<ProjectDay>();
        var r = new List<ProjectDay>();
        var monthBookings = new[] { 198, 193, 166, 189, 207 };
        var monthDays = new[] { 220, 204, 170, 183, 201 };
        var monthReports = new[] { 205, 206, 166, 167, 203 };
        var projects = new[] { "30816", "31098", "31056", "31007", "30869", "30878", "31039", "30986", "31059", "31178", "30996" };
        for (var m = 0; m < 5; m++)
        {
            var month = from.AddMonths(m);
            for (var i = 0; i < monthBookings[m]; i++) b.Add(new ProjectDay(projects[i % projects.Length], month.AddDays(i % 28)));
            for (var i = 0; i < monthDays[m]; i++) d.Add(new ProjectDay(projects[i % projects.Length], month.AddDays(i % 28)));
            for (var i = 0; i < monthReports[m]; i++) r.Add(new ProjectDay(projects[i % projects.Length], month.AddDays(i % 28)));
        }
        // Move some days onto never-booked projects and Vacation so the flags show.
        for (var i = 0; i < 23; i++) d[i] = new ProjectDay("31084", d[i].Date);
        for (var i = 23; i < 33; i++) d[i] = new ProjectDay("99999", d[i].Date);
        var names = new Dictionary<string, string>
        {
            ["31084"] = "6th & Palm, San Diego", ["99999"] = "Vacation", ["30816"] = "M Residences, Burnaby",
            ["30996"] = "Gardena South Unit 408", ["31178"] = "3792 W 4th Ave, Vancouver",
        };
        return InspectionsSummary.Build(from, to, InspectionSource.Of(b), InspectionSource.Of(d), new ReportsSource(r, null, D(2026, 10, 1)), names);
    }
}
