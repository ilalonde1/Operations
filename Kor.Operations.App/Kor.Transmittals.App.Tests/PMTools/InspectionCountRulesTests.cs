#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Kor.Operations.PMTools;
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
        var older = Lines(
            "﻿\"Project\",\"FileName\",\"Destination\",\"Time\",\"Simulated\"",
            "\"01668-01 (536 E 30 Ave Vancouver)\",\"01668-01 CRM 2026-05-09 Report 01.pdf\",\"_FIELD REVIEWS TO INITIAL/CatchAll\",\"2026-06-01 00:13:19\",\"False\"");
        var newer = Lines(
            "Project,FileName,Destination,Time,Status,Note,Simulated",
            "01783-01 (Bean Around the World North Vancouver),01783-01 CRM 2026-10-14 Report 01.pdf,_FIELD REVIEWS TO INITIAL/CatchAll/01783-01 CRM 2026-10-14 Report 01.pdf,2026-11-01 00:09:42,Moved,,False",
            "\"31000-01 (A, B and C)\",31000-01 CRM 2026-10-20 Report 02.pdf,x,2026-11-01 00:09:42,Failed,\"EOR folder unresolved\",False",
            "31001-01 (Shadow),31001-01 CRM 2026-10-21 Report 01.pdf,x,2026-11-01 00:09:42,WouldMove,,True");
        Assert.True(InspectionCountRules.TryParseReportList(older, out var olderRows));
        Assert.True(InspectionCountRules.TryParseReportList(newer, out var newerRows));
        var rows = olderRows.Concat(newerRows).ToList();
        Assert.Equal(4, rows.Count);
        Assert.Equal("31000-01 (A, B and C)", rows[2].Project);
        Assert.Null(rows[0].Status);          // the older layout has no Status column
        Assert.Equal("Failed", rows[2].Status);
        var reports = InspectionCountRules.CountReports(rows, D(2026, 5, 1), D(2026, 10, 31));
        // T02: the older-layout row and the Moved row; the Failed move and the simulated row are not issued reports.
        Assert.True(reports.Count == 2, $"EXPECTED 2 reports (the Failed and the simulated rows dropped); ACTUAL {reports.Count}");
        Assert.DoesNotContain(reports, r => r.Project == "31001");
        Assert.DoesNotContain(reports, r => r.Project == "31000");
    }

    private static string Lines(params string[] lines) => string.Join("\r\n", lines) + "\r\n";

    [Fact]
    public void A_reports_list_is_named_for_the_month_after_the_reports_it_holds()
    {
        Assert.True(InspectionCountRules.TryParseListMonth("Move_Reports_Audit_11-2026.csv", out var nov));
        Assert.Equal(D(2026, 11, 1), nov);
        Assert.False(InspectionCountRules.TryParseListMonth("Move_ToSend_Audit_11-2026.csv", out _));
        Assert.False(InspectionCountRules.TryParseListMonth("Move_Reports_Audit_13-2026.csv", out _));
        Assert.Equal(D(2026, 10, 1), InspectionCountRules.ReportsMonthOf(nov));
        Assert.Equal(D(2025, 12, 1), InspectionCountRules.ReportsMonthOf(D(2026, 1, 1)));
    }

    /// <summary>
    /// Coverage that lists every month from 2020 through <paramref name="listedThrough"/>, judged on a day in the month
    /// after it (so that month is the current one, not yet due): what the old "listed through" fixtures meant.
    /// </summary>
    internal static ReportsSource Listed(IReadOnlyList<ProjectDay> items, DateOnly listedThrough)
    {
        var months = new HashSet<DateOnly>();
        for (var m = D(2020, 1, 1); m <= listedThrough; m = m.AddMonths(1)) months.Add(m);
        return new ReportsSource(items, null, new ReportListCoverage(months, new HashSet<DateOnly>(), listedThrough.AddMonths(1).AddDays(14)));
    }

    // ---------- Months ----------

    [Fact]
    public void Counts_are_bucketed_by_calendar_month_and_months_not_yet_listed_have_no_report_count()
    {
        var bookings = InspectionSource.Of(new[] { new ProjectDay("31187", D(2026, 9, 30)), new ProjectDay("31187", D(2026, 10, 1)), new ProjectDay("31187", D(2026, 11, 2)) });
        var days = InspectionSource.Of(new[] { new ProjectDay("31187", D(2026, 10, 1)) });
        // A report written 2 Oct for a 30 Sep visit lands in October: reports are compared by month, never by day.
        var reports = Listed(new[] { new ProjectDay("31187", D(2026, 10, 2)) }, D(2026, 10, 1));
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
            Listed(Array.Empty<ProjectDay>(), D(2026, 6, 1)), null);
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
            Listed(Array.Empty<ProjectDay>(), D(2026, 12, 1)), new Dictionary<string, string> { ["31084"] = "6th & Palm, San Diego" });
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
            InspectionSource.Of(Array.Empty<ProjectDay>()), Listed(Array.Empty<ProjectDay>(), D(2026, 6, 1)), null);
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
        // Allowances shaped like the live ones on 27 Nov: 30996 has 288 in the fee and 317 used (over), 30816 is unlimited.
        var allowances = AllowanceSource.Of(
            new Dictionary<string, InspectionAllowance>
            {
                ["30996"] = new(AllowanceKind.Number, 288m, false),
                ["31007"] = new(AllowanceKind.Number, 200m, true),
                ["30816"] = new(AllowanceKind.Unlimited, 0m, false),
                ["31178"] = new(AllowanceKind.NotSet, 0m, false),
            },
            new Dictionary<string, int> { ["30996"] = 317, ["31007"] = 150, ["30816"] = 400, ["31178"] = 30 });
        return InspectionsSummary.Build(from, to, InspectionSource.Of(b), InspectionSource.Of(d), Listed(r, D(2026, 10, 1)), names, allowances);
    }

    // ---------- Inspection allowance (row 2452) ----------

    [Fact]
    public void Any_row_at_99999_makes_the_job_unlimited()
    {
        var a = InspectionCountRules.Allowances(new[]
        {
            new AllowanceRow("30816-01", 99999m, "N"),
            new AllowanceRow("30816-02", 12m, "N"),
        });
        Assert.Equal(AllowanceKind.Unlimited, a["30816"].Kind);
        Assert.Null(InspectionAllowanceRules.Left(a["30816"], 400));
        Assert.False(InspectionAllowanceRules.IsOverAllowance(a["30816"], 400));
    }

    [Fact]
    public void Several_rows_under_one_key_sum_their_positive_numbers()
    {
        var a = InspectionCountRules.Allowances(new[]
        {
            new AllowanceRow("31007-01", 200m, "Y"),
            new AllowanceRow("31007-02", 40m, "N"),
            new AllowanceRow("31007-03", 0m, "N"),
            new AllowanceRow("31007-04", null, null),
        });
        Assert.Equal(new InspectionAllowance(AllowanceKind.Number, 240m, true), a["31007"]);
        Assert.Single(a);
    }

    [Fact]
    public void A_job_with_only_zero_or_empty_rows_is_not_set()
    {
        var a = InspectionCountRules.Allowances(new[] { new AllowanceRow("31178-01", 0m, "N"), new AllowanceRow("31178-02", null, null) });
        Assert.Equal(AllowanceKind.NotSet, a["31178"].Kind);
        Assert.Null(InspectionAllowanceRules.Left(a["31178"], 30));
        Assert.False(InspectionAllowanceRules.IsOverAllowance(a["31178"], 30));
    }

    [Theory]
    [InlineData(288, 317, -29, true)]
    [InlineData(200, 202, -2, true)]
    [InlineData(200, 200, 0, false)]    // using exactly the allowance is not over it
    [InlineData(200, 150, 50, false)]
    public void Left_is_included_minus_used_and_over_means_more_used_than_included(int included, int used, int left, bool over)
    {
        var a = new InspectionAllowance(AllowanceKind.Number, included, false);
        Assert.Equal(left, InspectionAllowanceRules.Left(a, used));
        Assert.Equal(over, InspectionAllowanceRules.IsOverAllowance(a, used));
    }

    [Fact]
    public void Used_to_date_counts_the_whole_job_not_the_window_range()
    {
        var lines = new[]
        {
            new InspectionTimeLine("30996-01", D(2024, 3, 5), 2, "A"),     // years before any window
            new InspectionTimeLine("30996-01", D(2024, 3, 5), 3, "A"),     // second inspector, same day: one day
            new InspectionTimeLine("30996-02", D(2026, 6, 10), 2, null),   // another phase, same job
            new InspectionTimeLine("30996-01", D(2026, 7, 1), 0, "A"),     // no hours
            new InspectionTimeLine("30996-01", D(2026, 7, 2), 4, "R"),     // rejected
            new InspectionTimeLine("30996-01", D(2026, 11, 28), 4, "A"),   // after today
        };
        var used = InspectionCountRules.UsedToDate(lines, D(2026, 11, 27));
        Assert.Equal(2, used["30996"]);

        // The window for June only sees one of those days, and still shows the whole-life figure.
        var s = InspectionsSummary.Build(D(2026, 6, 1), D(2026, 6, 30),
            InspectionSource.Of(new[] { new ProjectDay("30996", D(2026, 6, 10)) }),
            InspectionSource.Of(InspectionCountRules.CountDaysCharged(lines, D(2026, 6, 1), D(2026, 6, 30), D(2026, 11, 27))),
            Listed(Array.Empty<ProjectDay>(), D(2026, 6, 1)), null,
            AllowanceSource.Of(InspectionCountRules.Allowances(new[] { new AllowanceRow("30996-01", 1m, "N") }), used));
        var row = s.Projects.Single();
        Assert.Equal(1, row.DaysCharged);
        Assert.Equal(2, row.UsedToDate);
        Assert.Equal("1", row.IncludedText);
        Assert.Equal("2", row.UsedText);
        Assert.Equal("-1", row.LeftText);
        Assert.Equal(InspectionCountRules.FlagOverAllowance, row.Flag);
        Assert.Equal(1, s.OverAllowanceCount);
    }

    [Fact]
    public void A_project_can_carry_a_gap_flag_and_over_allowance_together()
    {
        var s = FixtureSummary();
        var p30996 = s.Projects.Single(p => p.Project == "30996");
        Assert.True(p30996.IsOverAllowance);
        Assert.Contains(InspectionCountRules.FlagOverAllowance, p30996.Flags);
        Assert.Equal("288", p30996.IncludedText);
        Assert.Equal("317", p30996.UsedText);
        Assert.Equal("-29", p30996.LeftText);

        Assert.Equal("Unlimited", s.Projects.Single(p => p.Project == "30816").IncludedText);
        Assert.Equal(string.Empty, s.Projects.Single(p => p.Project == "30816").LeftText);
        Assert.Equal("Not set", s.Projects.Single(p => p.Project == "31178").IncludedText);
        Assert.Equal(string.Empty, s.Projects.Single(p => p.Project == "31178").LeftText);
        Assert.Equal(1, s.OverAllowanceCount);
        Assert.Equal("1 job over its inspection allowance", InspectionsViewModel.OverAllowanceLine(s));

        // Two flags on one row: joined with "; " in the gap flag's order first, both found again by HasFlag.
        var joined = InspectionCountRules.JoinFlags(InspectionCountRules.FlagMoreBookings, InspectionCountRules.FlagOverAllowance);
        Assert.Equal("More bookings than days; Over allowance", joined);
        var row = new InspectionProjectRow("30996", "", 77, 67, 60, 10, joined, new InspectionAllowance(AllowanceKind.Number, 288m, false), 317);
        Assert.True(row.HasFlag(InspectionCountRules.FlagMoreBookings));
        Assert.True(row.HasFlag(InspectionCountRules.FlagOverAllowance));
        Assert.Equal(string.Empty, InspectionCountRules.JoinFlags("", null));

        // Over allowance alone does not put a project in "Where they differ" (bookings against days charged).
        Assert.DoesNotContain(s.Differing, p => p.Flags.SequenceEqual(new[] { InspectionCountRules.FlagOverAllowance }));
    }

    [Fact]
    public void An_unreadable_allowance_is_never_shown_as_zero_or_not_set()
    {
        var s = InspectionsSummary.Build(D(2026, 6, 1), D(2026, 6, 30),
            InspectionSource.Of(new[] { new ProjectDay("30996", D(2026, 6, 4)) }),
            InspectionSource.Of(new[] { new ProjectDay("30996", D(2026, 6, 4)) }),
            Listed(Array.Empty<ProjectDay>(), D(2026, 6, 1)), null,
            AllowanceSource.Missing("Inspection allowances unavailable: Deltek could not be read."));
        var row = s.Projects.Single();
        Assert.Equal("n/a", row.IncludedText);
        Assert.Equal("n/a", row.UsedText);
        Assert.Equal(string.Empty, row.LeftText);
        Assert.Equal(string.Empty, row.Flag);
        Assert.Null(s.OverAllowanceCount);
        Assert.DoesNotContain("0 jobs", InspectionsViewModel.OverAllowanceLine(s));
    }

    [Fact]
    public void The_pdf_carries_the_allowance_columns_and_the_over_allowance_group()
    {
        var html = InspectionsPdfDocument.BuildHtml(FixtureSummary(), new DateTime(2026, 11, 27));
        Assert.Contains("<th>Included</th><th>Used to date</th><th>Left</th>", html);
        Assert.Contains("Over the inspections included in the fee", html);
        Assert.Contains("<td>288</td><td>317</td><td>&minus;29</td>", html);
        Assert.Contains("<strong>1 of the", html);
    }

    // ---------- Review 3834 MINORs ----------

    [Fact]
    public void An_unreadable_reports_source_reads_na_in_the_month_table_not_not_yet()
    {
        var unread = InspectionsSummary.Build(D(2026, 6, 1), D(2026, 6, 30),
            InspectionSource.Of(Array.Empty<ProjectDay>()), InspectionSource.Of(Array.Empty<ProjectDay>()),
            new ReportsSource(null, "Reports issued unavailable: the monthly reports lists could not be reached.", null), null);
        Assert.Equal("n/a", unread.Months.Single().ReportsText);

        var waiting = InspectionsSummary.Build(D(2026, 11, 1), D(2026, 11, 27),
            InspectionSource.Of(Array.Empty<ProjectDay>()), InspectionSource.Of(Array.Empty<ProjectDay>()),
            Listed(Array.Empty<ProjectDay>(), D(2026, 10, 1)), null);
        Assert.Equal("not yet", waiting.Months.Single().ReportsText);

        var listed = InspectionsSummary.Build(D(2026, 10, 1), D(2026, 10, 31),
            InspectionSource.Of(Array.Empty<ProjectDay>()), InspectionSource.Of(Array.Empty<ProjectDay>()),
            Listed(new[] { new ProjectDay("1", D(2026, 10, 2)) }, D(2026, 10, 1)), null);
        Assert.Equal("1", listed.Months.Single().ReportsText);
    }

    [Theory]
    [InlineData(953, 978, "within 3%.")]
    [InlineData(1117, 1102, "within 2%.")]
    [InlineData(100, 60, "40% apart.")]
    [InlineData(100, 96, "4% apart.")]   // 4% is past the 3% the lede uses: never "within"
    [InlineData(10, 10, "the same number.")]
    public void The_in_short_wording_follows_the_3_percent_threshold(int bookings, int days, string phrase)
        => Assert.Equal(phrase, InspectionsPdfDocument.AgreementPhrase(bookings, days));

    [Fact]
    public void The_pdf_never_says_within_when_the_totals_are_more_than_3_percent_apart()
    {
        var s = InspectionsSummary.Build(D(2026, 6, 1), D(2026, 6, 30),
            InspectionSource.Of(Enumerable.Range(0, 10).Select(i => new ProjectDay("1", D(2026, 6, 1).AddDays(i))).ToList()),
            InspectionSource.Of(Enumerable.Range(0, 6).Select(i => new ProjectDay("1", D(2026, 6, 1).AddDays(i))).ToList()),
            Listed(Array.Empty<ProjectDay>(), D(2026, 6, 1)), null);
        var html = InspectionsPdfDocument.BuildHtml(s, new DateTime(2026, 11, 27));
        Assert.DoesNotContain("within", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("40% apart", html);
    }
}
