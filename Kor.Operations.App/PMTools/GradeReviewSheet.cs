#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Kor.Operations.App.BusinessDevelopment.Briefs;

namespace Kor.Operations.PMTools
{
    /// <summary>
    /// A review sheet per person for a review conversation (Ian 20 Dec, #157092: "Kevin ... is going to demand an explanation";
    /// "yes" to a sheet per person). Built only from the person's Performance Summary row - the same grade, reasons,
    /// actions, trend and working the screen shows - on the house brief page (HtmlBriefPdfGenerator.HtmlDoc), printed by
    /// the app's one HTML-to-PDF route. Nothing on it is computed here except formatting.
    /// </summary>
    internal static class GradeReviewSheet
    {
        /// <summary>The page's HTML for one graded (or not graded) person.</summary>
        /// <param name="warning">3-3: what the reader must be told about the load behind the grade (the approved-ID list was not read);
        /// empty when there is nothing to say.</param>
        public static string Html(EmployeeSummaryRow r, DateTime asOf, string warning = "")
        {
            var doc = new HtmlBriefPdfGenerator.HtmlDoc($"Review sheet - {r.EmployeeName}");
            var facts = new List<(string, string)>
            {
                (Kor.Operations.Financials.FinancialCaveats.OwnWorkGrade, r.HasGrade ? $"{r.ProductivityGrade} ({r.ProductivityScore:0})" : "n/a"),
                ("Likely range", r.HasGrade ? $"{r.ScoreLow:0} to {r.ScoreHigh:0}" : "-"),
                ("Compared with", r.HasGrade ? $"Typical {(r.GradeRole == "Drafting" ? "drafter" : "engineer")} ({r.RoleGroupSize} graded)" : r.NoGradeReason),
                ("Period", $"Billable time: the last {EmployeePerformanceService.ReviewWindowMonths} months to {asOf:d MMM yyyy}. Value of work: jobs since 2020, older ones counting less"),
                // 3-25 (third review, 23 Dec): why there is none; it was a bare dash for a read that failed, was not in, or found too little.
                ("Trend (not scored)", string.IsNullOrEmpty(r.BillableTrend) ? $"None: {r.NoTrendReason}" : r.BillableTrendDisplay),
            };
            doc.Hero("KOR Structural · Performance review sheet", r.EmployeeName, r.Synopsis, facts);
            if (warning.Length > 0) doc.ParagraphSection("Read this first", warning);

            if (!r.HasGrade)
            {
                // D38 (Codex 20 Dec): a sheet without a grade makes no claims about a grade (the trust points were printed here).
                doc.ParagraphSection("No grade", $"No grade is given: {r.NoGradeReason}.");
                return doc.Finish();
            }

            doc.BulletSection("The grade in plain words", Lines(r.Reasoning));
            doc.BulletSection("How the score is made", new[]
            {
                $"Typical for the role on both measures scores {PerformanceScoring.TypicalScore:0}. Above that is better than typical; below has room to improve.",
                $"Billable time (the share of available hours, leave taken out, spent on project work; business development and marketing count at {Pct(EmployeePerformanceService.BdCreditWeight)} of a project hour): {r.BillablePct.ToString("0%", CultureInfo.InvariantCulture)}, which is {r.BillableRateScore:0} against the typical person's 100. Weight {Pct(PerformanceScoring.BillableWeight)}.",
                $"Value of work (the person's estimated effect on what jobs bill per hour, against jobs of the same fee size and with teammates accounted for; not the jobs' own rate): {r.EfficiencyScore:0} against the typical person's 100. Weight {Pct(PerformanceScoring.EfficiencyWeight)}.",
                EmployeePerformanceService.PeriodRule,
                ScoreLine(r),
            });
            if (!string.IsNullOrWhiteSpace(r.Actions)) doc.BulletSection("Actions to improve", Lines(r.Actions));
            if (!string.IsNullOrEmpty(r.BillableTrend)) doc.ParagraphSection($"Trend: {r.BillableTrend} (not part of the score)", r.BillableTrendExplained);

            // Rounded once, so the parts printed add up to the total printed.
            var available = Math.Round(r.TotalAllHrs);
            var leave = Math.Round(r.LeaveHrs);
            var evidence = new List<string>
            {
                $"{r.ProjectCount} projects with this person's engineering or drafting hours in the last {EmployeePerformanceService.ReviewWindowMonths} months; {r.TotalEngHrs + r.TotalDraftHrs:N0} production hours.",
                $"{available:N0} available hours ({available + leave:N0} in all, {leave:N0} of leave and office closures taken out).",
                $"Billed fee credited to this person's hours: {r.AttributedFee.ToString("$#,##0", CultureInfo.InvariantCulture)}, over {r.RatedProductionHrs:N0} h on jobs that have a rate"
                    + (r.UnratedProductionHrs > 0 ? $" ({r.UnratedProductionHrs:N0} h are on jobs that have none)." : "."),
            };
            var worked = r.WorkedLines;
            evidence.AddRange(worked.Take(8).Select(w => w.HoursIncomplete
                ? $"{w.Wbs1} {w.ProjectName}: {w.Hours:N0} h, not rated."
                : !w.HasIndex ? $"{w.Wbs1} {w.ProjectName}: {w.Hours:N0} h; no typical rate to compare with (no eligible jobs in this band, {w.FeeBand})."
                : $"{w.Wbs1} {w.ProjectName}: {w.Hours:N0} h; the job earns {w.ProjectIndex.ToString("0.00", CultureInfo.InvariantCulture)} × the typical rate for its size ({w.FeeBand})."));
            // The panel's rule, once, when a job listed is not rated (its placeholder index of 1.00 was printed as a rate).
            if (worked.Take(8).Any(w => w.HoursIncomplete)) evidence.Add("Not rated: " + HistoricalProjectRow.HoursIncompleteRule);
            // D38: no promise the app does not keep (its detail lists the 25 largest).
            if (worked.Count > 8) evidence.Add($"…and {worked.Count - 8} more projects ({worked.Skip(8).Sum(w => w.Hours):N0} h).");
            if (r.NetCorrectionLines is { Count: > 0 } net)
                evidence.Add($"Not counted as projects: {net.Count} {(net.Count == 1 ? "job" : "jobs")} whose time corrections net to {net.Sum(w => w.Hours):N0} h (in the hours above).");
            evidence.Add(HistoricalAnalyticsViewModel.EarlierJobsNote);
            doc.BulletSection("The evidence behind it (largest jobs first)", evidence);

            doc.BulletSection(GradeTrust.Heading, GradeTrust.Points.Append(GradeTrust.MeasuredOn));
            return doc.Finish();
        }

        /// <summary>Writes the person's sheet as a PDF; returns the path, or null with the reason.</summary>
        /// <param name="dataAsOf">When the row's data was read from Deltek: the sheet's period ends there, not today (a window
        /// can stay open for days). Not given: now. The file name always carries the time it was written.</param>
        /// <param name="warning">See <see cref="Html"/>.</param>
        public static string? WritePdf(EmployeeSummaryRow r, string folder, out string? error, DateTime? dataAsOf = null, string warning = "")
        {
            var now = DateTime.Now;
            string path;
            try { path = ReserveSheetPath(folder, r, now); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { error = ex.Message; return null; }
            var written = false;
            try
            {
                written = HtmlBriefPdfGenerator.RenderHtmlPdf(Html(r, dataAsOf ?? now, warning), path, out error) == HtmlBriefPdfGenerator.PdfRenderResult.Written;
                return written ? path : null;
            }
            finally
            {
                // The empty file that held the name does not stay behind as a sheet.
                if (!written) { try { File.Delete(path); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Serilog.Log.Warning(ex, "An unwritten review sheet's empty file stays behind."); } }
            }
        }

        /// <summary>D37 (third review, 23 Dec): a path no sheet has yet, taken by creating the empty file, which only one writer can do. Two
        /// clicks in one minute both saw the name free, and the second sheet replaced the first.</summary>
        internal static string ReserveSheetPath(string folder, EmployeeSummaryRow r, DateTime now)
        {
            Directory.CreateDirectory(folder);
            while (true)
            {
                var path = NewSheetPath(folder, r, now);
                try { using (new FileStream(path, FileMode.CreateNew)) { } return path; }
                catch (IOException) when (File.Exists(path)) { /* another writer took it: the next free name */ }
            }
        }

        /// <summary>A path no sheet has yet: a second sheet in the same minute gets " (2)", never the first one's file.</summary>
        internal static string NewSheetPath(string folder, EmployeeSummaryRow r, DateTime now)
        {
            var path = Path.Combine(folder, FileName(r.EmployeeName, r.EmployeeId, now));
            var stem = path[..^".pdf".Length];
            for (var n = 2; File.Exists(path); n++) path = $"{stem} ({n}).pdf";
            return path;
        }

        /// <summary>The score as points that add up to the score printed (review 5815): billable time's points rounded, value
        /// of work takes the rest, so rounding and the 0-100 limit never leave the sum one point off.</summary>
        internal static string ScoreLine(EmployeeSummaryRow r)
        {
            var score = Math.Round(r.ProductivityScore);
            var billablePts = Math.Round(PerformanceScoring.BillableWeight * PerformanceScoring.Spread * (r.BillableRateScore - 100)) + 0.0;   // + 0.0: never "-0" (review 5816)
            var raw = PerformanceScoring.UnclampedFromParts(r.BillableRateScore, r.EfficiencyScore);   // the one formula (review 5817)
            var clamped = Math.Abs(raw - r.ProductivityScore) > 0.5;
            // Unclamped: value of work takes what is left after rounding, so the line adds up. Clamped: both parts as
            // worked out, and the line says the score is held within 0-100 (review 5816).
            var valuePts = clamped ? Math.Round(PerformanceScoring.EfficiencyWeight * PerformanceScoring.Spread * (r.EfficiencyScore - 100)) + 0.0
                                   : score - PerformanceScoring.TypicalScore - billablePts + 0.0;
            static string Signed(double v) => v < 0 ? $"− {-v:0}" : $"+ {v:0}";
            static string Num(double v) => v < 0 ? $"−{-v:0}" : $"{v:0}";
            return $"Score = {PerformanceScoring.TypicalScore:0} {Signed(billablePts)} for billable time {Signed(valuePts)} for value of work" +
                   (clamped ? $" = {Num(PerformanceScoring.TypicalScore + billablePts + valuePts)}, held within 0 to 100 at {score:0}." : $" = {score:0}.");
        }

        /// <summary>The sheet's file name: the person's name with characters Windows refuses replaced.</summary>
        /// D37 (Codex 20 Dec): the Deltek ID and the time are in the name, so two people with the same printable name,
        /// or two sheets on one day, never overwrite each other.
        internal static string FileName(string employeeName, string employeeId, DateTime asOf)
        {
            static string Safe(string s) => string.Concat((s ?? "").Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).Trim();
            var name = Safe(employeeName);
            var id = Safe(employeeId);
            return $"Review sheet - {(name.Length > 0 ? name : "unnamed")}{(id.Length > 0 ? $" ({id})" : "")} - {asOf:yyyy-MM-dd HHmm}.pdf";
        }

        /// <summary>The bullet lines of a reasons / actions block, without their "• " marks.</summary>
        internal static IEnumerable<string> Lines(string text) =>
            (text ?? "").Split('\n').Select(l => l.Trim().TrimStart('•').Trim()).Where(l => l.Length > 0);

        private static string Pct(double share) => share.ToString("0%", CultureInfo.InvariantCulture);
    }
}
