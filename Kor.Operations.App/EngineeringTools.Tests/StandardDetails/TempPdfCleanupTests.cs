#nullable enable
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using Kor.Operations.StandardDetails;
using Xunit;

namespace Kor.Operations.EngineeringTools.Tests.StandardDetails;

/// <summary>
/// A PDF someone marked up in the app's temp folder is never deleted (Ian, 16 Dec: "fix both"). Covers: which files may go, by name
/// and last-write time, with the hour the clocks repeat and the hour they skip; the cleanup of a real folder, with a file saved
/// in place and one saved by replacement; a new PDF never takes the name of one that is there.
/// Does not cover: what Bluebeam does when it saves. Same-class faults it would NOT catch: a viewer that puts the old
/// last-write time back on the file it saves, or a change saved within 3 seconds of the PDF being made.
/// </summary>
public sealed class TempPdfCleanupTests
{
    private static readonly TimeZoneInfo Pacific = Zone();

    // Made up, not read from this PC: BC stopped changing its clocks in Nov 2026, but a PC elsewhere still does. Back at 2:00 on 1 Nov 2026, forward at 2:00 on 8 Mar.
    private static TimeZoneInfo Zone()
    {
        var two = new DateTime(1, 1, 1, 2, 0, 0);
        return TimeZoneInfo.CreateCustomTimeZone("test", TimeSpan.FromHours(-8), "test", "test", "test summer", new[]
        {
            TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(new DateTime(2007, 1, 1), DateTime.MaxValue.Date, TimeSpan.FromHours(1),
                TimeZoneInfo.TransitionTime.CreateFloatingDateRule(two, 3, 2, DayOfWeek.Sunday), TimeZoneInfo.TransitionTime.CreateFloatingDateRule(two, 11, 1, DayOfWeek.Sunday)),
        });
    }

    [Theory]
    [InlineData("KOR-D-01001-20261210-120000.pdf", "2026-12-10T20:00:00", true)]  // as it was written
    [InlineData("KOR-D-01001-20261210-120000.pdf", "2026-12-10T20:00:03", true)]
    [InlineData("KOR-D-01001-20261210-120000.pdf", "2026-12-10T20:00:04", false)] // changed
    [InlineData("KOR-D-01001-20261210-120000.pdf", "2026-12-12T09:00:00", false)] // changed days later, and old again
    [InlineData("KOR-D-01001-20261210-120000.pdf", "2026-12-10T19:00:00", false)] // written before it was made: cannot tell
    [InlineData("KOR-D-01001-20261215-195900.pdf", "2026-12-16T03:59:00", true)]  // a day and a minute
    [InlineData("KOR-D-01001-20261215-200000.pdf", "2026-12-16T04:00:00", false)] // a day exactly
    [InlineData("KOR-D-01001-20261216-190000.pdf", "2026-12-17T03:00:00", false)] // recent
    [InlineData("KOR-D-01001.pdf", "2026-12-10T20:00:00", false)]
    [InlineData("KOR-D-01001-20261210-120000 (1).pdf", "2026-12-10T20:00:00", false)]
    [InlineData("KOR-D-01001-20261210-120000 - Copy.pdf", "2026-12-10T20:00:00", false)]
    [InlineData("KOR-D-01001-20261210-120000.pdf.pdf", "2026-12-10T20:00:00", false)]
    [InlineData("KOR-D-01001-20261399-120000.pdf", "2026-12-10T20:00:00", false)]
    [InlineData("KOR-D-01001-20261101-005959.pdf", "2026-11-01T07:59:59", true)]  // just before the repeated hour: one meaning
    [InlineData("KOR-D-01001-20261101-005959.pdf", "2026-11-01T09:10:00", false)] // and changed after the clocks went back
    [InlineData("KOR-D-01001-20261101-013000.pdf", "2026-11-01T08:30:00", true)]  // 1:30 the first time, untouched
    [InlineData("KOR-D-01001-20261101-013000.pdf", "2026-11-01T09:30:00", false)] // the second time untouched, or the first time and changed: stays
    [InlineData("KOR-D-01001-20260308-015959.pdf", "2026-03-08T09:59:59", true)]  // just before the skipped hour
    [InlineData("KOR-D-01001-20260308-015959.pdf", "2026-03-08T10:05:00", false)]
    [InlineData("KOR-D-01001-20260308-023000.pdf", "2026-03-08T10:30:00", false)] // a time that never was
    public void Only_an_old_pdf_nobody_changed_may_go(string name, string writtenUtc, bool goes)
        => Assert.Equal(goes, StandardDetailsSheetComposer.MayDelete(name, Utc(writtenUtc), Utc("2026-12-17T04:00:00"), Pacific));

    [Fact]
    public void A_real_folder_keeps_what_was_saved_into_it()
    {
        var folder = Directory.CreateTempSubdirectory("kor-sd-clean-").FullName;
        try
        {
            var made = DateTime.Today.AddDays(-3).AddHours(12);
            string Make(string name, DateTime at, DateTime written)
            {
                var path = StandardDetailsSheetComposer.FreeTempPath(folder, name, at);
                File.WriteAllText(path, name);
                File.SetLastWriteTime(path, written);
                return Path.GetFileName(path);
            }

            Make("untouched", made, made.AddSeconds(1));
            var kept = new[]
            {
                Make("saved-in-place", made, made.AddMinutes(20)),
                Make("replaced", made, made.AddSeconds(1)),
                Make("swapped", made, made.AddSeconds(1)),
                Make("recent", DateTime.Now, DateTime.Now),
            };

            // As a viewer does it: the new version is written beside the file, then moved over it or swapped with it.
            var beside = Path.Combine(folder, "save.tmp");
            foreach (var (name, swap) in new[] { (kept[1], false), (kept[2], true) })
            {
                File.WriteAllText(beside, "marked up");
                File.SetLastWriteTime(beside, made.AddMinutes(20));
                if (swap) File.Replace(beside, Path.Combine(folder, name), null);
                else File.Move(beside, Path.Combine(folder, name), overwrite: true);
            }

            StandardDetailsSheetComposer.CleanOldTempPdfs(folder);
            Assert.Equal(kept.OrderBy(x => x), Directory.GetFiles(folder).Select(Path.GetFileName).OrderBy(x => x));
            Assert.Equal("marked up", File.ReadAllText(Path.Combine(folder, kept[1])));
            Assert.Equal("marked up", File.ReadAllText(Path.Combine(folder, kept[2])));

            // The same second again: the file that is there keeps its name.
            var next = StandardDetailsSheetComposer.FreeTempPath(folder, "saved-in-place", made);
            Assert.EndsWith("-120001.pdf", next);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private static DateTime Utc(string at) => DateTime.Parse(at, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
}
