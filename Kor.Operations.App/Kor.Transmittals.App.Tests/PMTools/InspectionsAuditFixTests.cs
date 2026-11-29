#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Kor.Operations.App.BusinessDevelopment.Briefs;
using Kor.Operations.PMTools.Inspections;
using Xunit;

namespace Kor.Operations.App.Tests.PMTools;

/// <summary>
/// The V34 audit's Inspections findings (docs/codex/CODEX-V34-PMTOOLS-INSPECTIONS-AUDIT-RESPONSE.md; board row 2453),
/// one test or more per finding, each on the behaviour the code at 97139f40 got wrong (most use APIs the fix added,
/// so they cannot be compiled against that code; the T02 count, 3 there, is 2 here).
///
/// Covers: I01 a Failed or WouldMove row is not an issued report, older lists without Status still count; I02 coverage
/// is per list, a missing list or one without a FileName header makes ITS month n/a (never a number, never "not yet"
/// unless it is the current month), and the total leaves it out; I03 only PDFs count; I04 a stale PDF at the target is
/// never taken for a fresh render, and a locked target is a save failure; D04 save and open failures are told apart;
/// D05 the lists parse through the app's CsvParser (quoted commas, a quoted line break); D14 the window and the PDF
/// draw each series in the one descriptor's colour; N3 days charged and used-to-date derive from one set of lines;
/// T08 fixture folders with a missing list and a list without a FileName header, read by the real folder reader.
/// Does NOT cover: real Edge printing (the live render test), the live share, the FileSync knob read against SQL.
/// A same-class fault it would NOT catch: a list present and well-formed but cut short by a crash mid-write; its
/// month reads as listed with fewer reports.
/// </summary>
public sealed class InspectionsAuditFixTests
{
    private static DateOnly D(int y, int m, int d) => new(y, m, d);

    private const string NewHeader = "Project,FileName,Destination,Time,Status,Note,Simulated";

    private static string Row(string file, string status = "Moved", string simulated = "False")
        => $"{file[..8]} (Site),{file},x/{file},2026-11-01 00:09:42,{status},,{simulated}";

    // ---------- I01 / T02 ----------

    [Theory]
    [InlineData(null, true)]        // older lists have no Status column
    [InlineData("", true)]
    [InlineData("Moved", true)]
    [InlineData(" moved ", true)]
    [InlineData("Failed", false)]
    [InlineData("WouldMove", false)]
    public void Only_a_moved_or_blank_status_is_an_issued_report(string? status, bool issued)
        => Assert.Equal(issued, InspectionCountRules.IsIssued(status));

    [Fact]
    public void A_failed_move_is_not_counted()
    {
        var rows = new[]
        {
            new ReportListRow("31000-01", "31000-01 CRM 2026-10-20 Report 01.pdf", "False", "Moved"),
            new ReportListRow("31000-01", "31000-01 CRM 2026-10-20 Report 02.pdf", "False", "Failed"),
            new ReportListRow("31000-01", "31000-01 CRM 2026-10-20 Report 03.pdf", "False", null),
        };
        Assert.Equal(2, InspectionCountRules.CountReports(rows, D(2026, 10, 1), D(2026, 10, 31)).Count);
    }

    // ---------- I03 ----------

    [Theory]
    [InlineData("31098-01 CRM 2026-08-11 Report 03.pdf", true)]
    [InlineData("31098-01 CRM 2026-08-11 Report 03.PDF", true)]
    [InlineData("31098-01 CRM 2026-08-11 Report 03.heic", false)]
    [InlineData("30864-01 CRM 2026-09-08 Report 01.jpg", false)]
    [InlineData("30864-01 CRM 2026-09-08 Report 01.jpeg", false)]
    [InlineData("30864-01 CRM 2026-09-08 Report 01.png", false)]
    [InlineData("30864-01 CRM 2026-09-08 Notes.txt", false)]
    [InlineData("31187-01 CRM 2026-10-20 Report 01.docx", false)]
    public void Only_a_pdf_is_a_report(string file, bool report)
    {
        Assert.Equal(report, InspectionCountRules.IsReportFile(file));
        var counted = InspectionCountRules.CountReports(new[] { new ReportListRow(file[..8], file, "False", "Moved") }, D(2026, 1, 1), D(2026, 12, 31));
        Assert.Equal(report ? 1 : 0, counted.Count);
    }

    // ---------- D05 ----------

    [Fact]
    public void A_list_parses_through_the_shared_csv_parser_including_a_quoted_line_break()
    {
        var text = NewHeader + "\r\n"
                   + "\"31000-01 (A, B and C)\",31000-01 CRM 2026-10-20 Report 02.pdf,x,t,Moved,\"two\r\nlines\",False\r\n"
                   + "\r\n"
                   + Row("31001-01 CRM 2026-10-21 Report 01.pdf") + "\r\n";
        Assert.True(InspectionCountRules.TryParseReportList(text, out var rows));
        Assert.Equal(2, rows.Count);
        Assert.Equal("31000-01 (A, B and C)", rows[0].Project);
        Assert.Equal("Moved", rows[1].Status);
    }

    // ---------- I02 / T08 ----------

    [Fact]
    public void A_list_with_no_FileName_header_is_unreadable()
    {
        Assert.False(InspectionCountRules.TryParseReportList("Project,Name,Destination\r\n31000-01,31000-01 CRM 2026-10-20 Report 01.pdf,x\r\n", out _));
        Assert.False(InspectionCountRules.TryParseReportList(string.Empty, out _));
    }

    [Fact]
    public void Coverage_is_per_list_a_missing_month_is_na_and_only_the_current_month_is_not_yet()
    {
        var cov = new ReportListCoverage(new HashSet<DateOnly> { D(2025, 7, 1), D(2025, 9, 1), D(2025, 10, 1) }, new HashSet<DateOnly>(), Today: D(2026, 11, 27));
        Assert.Equal(ReportsMonthState.Listed, cov.StateOf(D(2025, 7, 1)));
        Assert.Equal(ReportsMonthState.Missing, cov.StateOf(D(2025, 8, 1)));      // a later list does not vouch for it
        Assert.Equal(ReportsMonthState.Missing, cov.StateOf(D(2026, 10, 1)));     // due on 1 Nov, absent: n/a, not "not yet"
        Assert.Equal(ReportsMonthState.NotYetDue, cov.StateOf(D(2026, 11, 1)));   // the current month only
    }

    [Fact]
    public void A_month_without_its_list_shows_na_and_is_left_out_of_the_total()
    {
        // August 2025's list (named 09-2025) is missing; ten August reports were listed late in September's list.
        var items = Enumerable.Range(0, 10).Select(i => new ProjectDay("31000", D(2025, 8, 20)))
            .Concat(Enumerable.Range(0, 150).Select(i => new ProjectDay("31000", D(2025, 7, 10))))
            .Concat(Enumerable.Range(0, 140).Select(i => new ProjectDay("31001", D(2025, 9, 10))))
            .Concat(Enumerable.Range(0, 145).Select(i => new ProjectDay("31001", D(2025, 10, 10))))
            .ToList();
        var reports = new ReportsSource(items, null,
            new ReportListCoverage(new HashSet<DateOnly> { D(2025, 7, 1), D(2025, 9, 1), D(2025, 10, 1) }, new HashSet<DateOnly>(), D(2026, 11, 27)));
        var s = InspectionsSummary.Build(D(2025, 7, 1), D(2025, 10, 31),
            InspectionSource.Of(Array.Empty<ProjectDay>()), InspectionSource.Of(Array.Empty<ProjectDay>()), reports, null);

        Assert.Equal(new[] { "150", "n/a", "140", "145" }, s.Months.Select(m => m.ReportsText));
        Assert.Null(s.Months[1].Reports);
        Assert.False(s.Months[1].ReportsNotYetListed);
        Assert.Equal(435, s.ReportsTotal);
        Assert.Equal(150, s.Projects.Single(p => p.Project == "31000").Reports);   // the late-listed August ten are out
        Assert.Equal(new[] { D(2025, 8, 1) }, s.MonthsWithoutReportsList);
        Assert.Contains("August is missing", s.ReportsCoverageNote);

        var html = InspectionsPdfDocument.BuildHtml(s, new DateTime(2026, 11, 27));
        Assert.Contains("<td>August</td><td>0</td><td>0</td><td>n/a</td>", html);
        Assert.Contains("For July, September and October, the months with a reports list", html);
        Assert.Contains("August is missing", html);
    }

    [Fact]
    public void The_folder_reader_marks_a_missing_list_and_a_headerless_list_na_and_counts_the_rest()
    {
        var dir = Path.Combine(Path.GetTempPath(), "kor-inspections-lists-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            // July 2026 (list 08-2026): good. August (09-2026): no list at all. September (10-2026): no FileName header.
            // October (11-2026): good. November: the current month.
            File.WriteAllText(Path.Combine(dir, "Move_Reports_Audit_08-2026.csv"),
                "\uFEFF" + NewHeader + "\r\n" + Row("31000-01 CRM 2026-07-10 Report 01.pdf") + "\r\n" + Row("31000-01 CRM 2026-07-11 Report 02.pdf", "Failed") + "\r\n");
            File.WriteAllText(Path.Combine(dir, "Move_Reports_Audit_10-2026.csv"),
                "Project,Name,Destination\r\n31000-01,31000-01 CRM 2026-09-10 Report 01.pdf,x\r\n");
            File.WriteAllText(Path.Combine(dir, "Move_Reports_Audit_11-2026.csv"),
                NewHeader + "\r\n" + Row("31001-01 CRM 2026-10-10 Report 01.pdf") + "\r\n" + Row("31001-01 CRM 2026-10-10 Photo.heic") + "\r\n"
                + Row("31001-01 CRM 2026-08-30 Report 09.pdf") + "\r\n");   // an August report listed late
            File.WriteAllText(Path.Combine(dir, "Move_ToSend_Audit_11-2026.csv"), NewHeader + "\r\n" + Row("39999-01 CRM 2026-10-10 Report 01.pdf") + "\r\n");

            var src = InspectionsDataService.ReadReportLists(dir, D(2026, 7, 1), D(2026, 11, 27), D(2026, 11, 27), CancellationToken.None);
            Assert.True(src.IsAvailable);
            Assert.Equal(ReportsMonthState.Listed, src.StateOf(D(2026, 7, 1)));
            Assert.Equal(ReportsMonthState.Missing, src.StateOf(D(2026, 8, 1)));
            Assert.False(src.Coverage!.IsUnreadable(D(2026, 8, 1)));
            Assert.Equal(ReportsMonthState.Missing, src.StateOf(D(2026, 9, 1)));
            Assert.True(src.Coverage.IsUnreadable(D(2026, 9, 1)));
            Assert.Equal(ReportsMonthState.Listed, src.StateOf(D(2026, 10, 1)));
            Assert.Equal(ReportsMonthState.NotYetDue, src.StateOf(D(2026, 11, 1)));

            var s = InspectionsSummary.Build(D(2026, 7, 1), D(2026, 11, 27),
                InspectionSource.Of(Array.Empty<ProjectDay>()), InspectionSource.Of(Array.Empty<ProjectDay>()), src, null);
            Assert.Equal(new[] { "1", "n/a", "n/a", "1", "not yet" }, s.Months.Select(m => m.ReportsText));
            Assert.Equal(2, s.ReportsTotal);
            Assert.DoesNotContain(s.Projects, p => p.Project == "39999");   // the ToSend lists are not report lists
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Unreachable_lists_stay_unavailable()
    {
        var src = InspectionsDataService.ReadReportLists(Path.Combine(Path.GetTempPath(), "kor-no-such-" + Guid.NewGuid().ToString("N")),
            D(2026, 6, 1), D(2026, 6, 30), D(2026, 11, 27), CancellationToken.None);
        Assert.False(src.IsAvailable);
        Assert.Null(src.StateOf(D(2026, 6, 1)));
        var s = InspectionsSummary.Build(D(2026, 6, 1), D(2026, 6, 30),
            InspectionSource.Of(Array.Empty<ProjectDay>()), InspectionSource.Of(Array.Empty<ProjectDay>()), src, null);
        Assert.Null(s.ReportsTotal);
        Assert.Equal("n/a", s.Months.Single().ReportsText);
    }

    // ---------- I04 ----------

    [Fact]
    public void A_stale_pdf_at_the_target_is_never_taken_for_a_render_that_produced_nothing()
    {
        var target = Path.Combine(Path.GetTempPath(), "kor-stale-" + Guid.NewGuid().ToString("N") + ".pdf");
        File.WriteAllText(target, "OLD PDF");
        try
        {
            var result = HtmlBriefPdfGenerator.RenderHtmlPdf("<p>new</p>", target, (html, pdf, profile) => true, out var error);
            Assert.Equal(HtmlBriefPdfGenerator.PdfRenderResult.NotProduced, result);
            Assert.NotNull(error);
            Assert.Equal("OLD PDF", File.ReadAllText(target));
        }
        finally
        {
            File.Delete(target);
        }
    }

    [Fact]
    public void A_fresh_render_replaces_the_target_and_a_locked_target_is_a_save_failure()
    {
        var target = Path.Combine(Path.GetTempPath(), "kor-target-" + Guid.NewGuid().ToString("N") + ".pdf");
        File.WriteAllText(target, "OLD PDF");
        bool Print(string html, string pdf, string profile) { File.WriteAllText(pdf, "NEW PDF"); return true; }
        try
        {
            Assert.Equal(HtmlBriefPdfGenerator.PdfRenderResult.Written, HtmlBriefPdfGenerator.RenderHtmlPdf("<p>new</p>", target, Print, out _));
            Assert.Equal("NEW PDF", File.ReadAllText(target));

            File.WriteAllText(target, "OLD PDF");
            using (new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.None))   // a viewer holding the earlier copy
            {
                var result = HtmlBriefPdfGenerator.RenderHtmlPdf("<p>new</p>", target, Print, out var error);
                Assert.Equal(HtmlBriefPdfGenerator.PdfRenderResult.ReplaceFailed, result);
                Assert.False(string.IsNullOrEmpty(error));
            }
            Assert.Equal("OLD PDF", File.ReadAllText(target));
        }
        finally
        {
            File.Delete(target);
        }
    }

    // ---------- D04 ----------

    [Fact]
    public void Saving_and_opening_fail_separately()
    {
        var s = InspectionCountRulesTests.FixtureSummary();
        var opened = new List<string>();

        Assert.Null(InspectionsPdfDocument.SaveAndOpen(s, new DateTime(2026, 11, 27), @"C:\x\a.pdf",
            _ => (HtmlBriefPdfGenerator.PdfRenderResult.Written, null), opened.Add));
        Assert.Equal(new[] { @"C:\x\a.pdf" }, opened);

        var openFailed = InspectionsPdfDocument.SaveAndOpen(s, new DateTime(2026, 11, 27), @"C:\x\a.pdf",
            _ => (HtmlBriefPdfGenerator.PdfRenderResult.Written, null), _ => throw new System.ComponentModel.Win32Exception(1155, "No application is associated"));
        Assert.StartsWith("Saved to:", openFailed);
        Assert.Contains("could not be opened", openFailed);
        Assert.DoesNotContain("could not be saved", openFailed);

        opened.Clear();
        var saveFailed = InspectionsPdfDocument.SaveAndOpen(s, new DateTime(2026, 11, 27), @"C:\x\a.pdf",
            _ => (HtmlBriefPdfGenerator.PdfRenderResult.ReplaceFailed, "The process cannot access the file"), opened.Add);
        Assert.Contains("could not be saved", saveFailed);
        Assert.Empty(opened);

        var notMade = InspectionsPdfDocument.SaveAndOpen(s, new DateTime(2026, 11, 27), @"C:\x\a.pdf",
            _ => (HtmlBriefPdfGenerator.PdfRenderResult.NotProduced, "Microsoft Edge did not produce the PDF."), opened.Add);
        Assert.Contains("could not be made", notMade);
        Assert.Empty(opened);
    }

    // ---------- D14 ----------

    [Fact]
    public void The_window_and_the_pdf_draw_each_series_in_the_one_descriptor_colour()
    {
        var s = InspectionCountRulesTests.FixtureSummary();
        var html = InspectionsPdfDocument.BuildHtml(s, new DateTime(2026, 11, 27));
        foreach (var series in InspectionSeries.All)
        {
            Assert.Contains($"stroke='{series.Hex}'", html);
            Assert.Contains(">" + series.Name + "</text>", html);
        }
        Assert.DoesNotContain("#B9C2CA", html, StringComparison.OrdinalIgnoreCase);

        var vm = new InspectionsViewModel(new NoSource(), () => D(2026, 11, 27));
        vm.Apply(s);
        var bars = vm.MonthBars.First().Bars;
        Assert.Same(InspectionSeries.Bookings.Brush, bars[0].Fill);
        Assert.Same(InspectionSeries.DaysCharged.Brush, bars[1].Fill);
        Assert.Same(InspectionSeries.Reports.Brush, bars[2].Fill);
        Assert.Equal(((System.Windows.Media.SolidColorBrush)InspectionSeries.DaysCharged.Brush).Color.ToString().Substring(3), InspectionSeries.DaysCharged.Hex.Substring(1));
    }

    [Fact]
    public void The_window_and_the_pdf_say_the_same_coverage_sentence()
    {
        var s = InspectionCountRulesTests.FixtureSummary();   // 1 June to 31 October, listed through October
        var vm = new InspectionsViewModel(new NoSource(), () => D(2026, 11, 27));
        vm.Apply(s);
        Assert.Null(s.ReportsCoverageNote);
        Assert.Equal("Field-review reports in the monthly lists", vm.ReportsNote);

        var waiting = InspectionsSummary.Build(D(2026, 10, 1), D(2026, 11, 27),
            InspectionSource.Of(Array.Empty<ProjectDay>()), InspectionSource.Of(Array.Empty<ProjectDay>()),
            InspectionCountRulesTests.Listed(Array.Empty<ProjectDay>(), D(2026, 10, 1)), null);
        vm.Apply(waiting);
        Assert.Equal(waiting.ReportsCoverageNote, vm.ReportsNote);
        Assert.Contains("November's reports are listed on 1 December", vm.ReportsNote);
        Assert.Contains(System.Net.WebUtility.HtmlEncode(waiting.ReportsCoverageNote!), InspectionsPdfDocument.BuildHtml(waiting, new DateTime(2026, 11, 27)));
    }

    // ---------- N3 ----------

    [Fact]
    public void Days_charged_and_used_to_date_come_from_one_set_of_lines()
    {
        var lines = new[]
        {
            new InspectionTimeLine("30996-01", D(2024, 3, 5), 2, "A"),     // before the range: used to date only
            new InspectionTimeLine("30996-01", D(2026, 6, 10), 2, null),   // in the range: both
            new InspectionTimeLine("30996-02", D(2026, 6, 10), 3, null),   // same job, same day: one day
            new InspectionTimeLine("30996-01", D(2026, 7, 2), 4, "R"),     // rejected: neither
        };
        var d = DeltekInspections.From(lines, new[] { new AllowanceRow("30996-01", 5m, "N") }, null,
            new Dictionary<string, string>(), D(2026, 6, 1), D(2026, 6, 30), D(2026, 11, 27));
        Assert.Equal(new[] { new ProjectDay("30996", D(2026, 6, 10)) }, d.DaysCharged.Items);
        Assert.Equal(2, d.Allowances.UsedToDate!["30996"]);
        Assert.Equal(InspectionCountRules.CountDaysCharged(lines, D(2026, 6, 1), D(2026, 6, 30), D(2026, 11, 27)), d.DaysCharged.Items);

        var noFee = DeltekInspections.From(lines, null, "Inspection allowances unavailable: x.", new Dictionary<string, string>(), D(2026, 6, 1), D(2026, 6, 30), D(2026, 11, 27));
        Assert.True(noFee.DaysCharged.IsAvailable);
        Assert.False(noFee.Allowances.IsAvailable);

        var none = DeltekInspections.Missing("Deltek could not be read (x).");
        Assert.False(none.DaysCharged.IsAvailable);
        Assert.False(none.Allowances.IsAvailable);
    }

    private sealed class NoSource : IInspectionsDataSource
    {
        public System.Threading.Tasks.Task<InspectionSource> LoadBookingsAsync(DateOnly from, DateOnly to, CancellationToken ct) => throw new InvalidOperationException("fixture only");
        public System.Threading.Tasks.Task<DeltekInspections> LoadDeltekAsync(DateOnly from, DateOnly to, DateOnly today, CancellationToken ct) => throw new InvalidOperationException("fixture only");
        public System.Threading.Tasks.Task<ReportsSource> LoadReportsAsync(DateOnly from, DateOnly to, DateOnly today, CancellationToken ct) => throw new InvalidOperationException("fixture only");
    }
}
