#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Kor.Operations.App.PMTools;
using Xunit;

namespace Kor.Operations.App.Tests.PMTools;

/// <summary>
/// The end-of-meeting report (spec R17, Jim 13 Mar 1:04:10): which jobs it lists, in which
/// section, and who it is addressed to.
///
/// Covers: due / no-deadline / by-PM sections, P0 rows left out, the window edge, notes carried,
/// recipients as PM + drafting manager emails with unknown names returned apart; the name -> mailbox
/// map taking ACTIVE staff-directory rows only, so a former employee is not addressed and is named
/// in the "Not addressed" line (row 2462).
/// Does NOT cover: the staff-directory read (opportunities.BdStaff) or whether its IsActive is true
/// to Deltek (BdStaffDirectorySyncJobTests), the Outlook draft itself (OutlookDraft only displays,
/// never sends), or the window wiring. A same-class fault it would miss: a name formatted
/// differently in EMMain than in the project rows, because the email map here is hand-built; and a
/// leaver whose directory row is still active because the morning sync has not run since they left.
/// </summary>
public sealed class WorkloadMeetingReportTests
{
    private static readonly DateTime Today = new(2026, 11, 26);
    private static readonly DateTime Meeting = new(2026, 11, 30);

    private static WorkloadMeetingReport.Job Job(string wbs1, int p, string pm, string dm, DateTime? due, string notes = "")
        => new(wbs1, "Name " + wbs1, p, pm, dm, due, due is null ? "" : "Progress - 60%", notes);

    private static readonly List<WorkloadMeetingReport.Job> Jobs = new()
    {
        Job("31251-01", 1, "Conor Murtagh", "Serban Acosti", Today.AddDays(1), "Mark designing concrete"),
        Job("31184-01", 2, "Jason Stuart", "", Today.AddDays(5)),
        Job("31206-01", 1, "Rory Beirne", "Serban Acosti", Today.AddDays(19)),   // beyond 2 weeks
        Job("90110-01", 1, "John Bryson", "", null, "JB only this week"),
        Job("30000-01", 0, "Omar Alcazar", "Lee", Today.AddDays(2)),             // not prioritised
    };

    [Fact]
    public void Html_ListsDueInWindow_NoDeadlineApart_AndEveryPrioritisedJobByPm()
    {
        var html = WorkloadMeetingReport.Html(Meeting, Today, 2, Jobs, "Next meeting: 14 Dec & <later>", new[] { "John Bryson" });

        Assert.Contains("4 prioritised jobs &middot; 2 due by December 10, 2026 &middot; 1 with no deadline in Deltek", html);
        var dueStart = html.IndexOf("Due by December 10, 2026</p>", StringComparison.Ordinal);
        var byPmStart = html.IndexOf("By project manager</p>", StringComparison.Ordinal);
        var noneStart = html.IndexOf("No deadline in Deltek (1)", StringComparison.Ordinal);
        // Row 2435: the entered-data sections (due, by PM) come before "No deadline in Deltek".
        Assert.True(dueStart > 0 && byPmStart > dueStart && noneStart > byPmStart, $"section order: due {dueStart}, by PM {byPmStart}, none {noneStart}");
        var dueSection = html[dueStart..byPmStart];
        // T01 (row 2451): both present first - an absent one is -1 and would pass the order check.
        var first = dueSection.IndexOf("31251-01", StringComparison.Ordinal);
        var second = dueSection.IndexOf("31184-01", StringComparison.Ordinal);
        Assert.True(first >= 0 && second >= 0, $"both due jobs listed: {first}, {second}");
        Assert.True(first < second, "due list must be in date order");
        Assert.DoesNotContain("31206-01", dueSection);          // beyond the window: not in the due table
        Assert.Contains("JB only this week", html);
        Assert.Contains("Rory Beirne <span", html);             // still listed under its PM
        Assert.DoesNotContain("30000-01", html);                 // P0 never in the report
        Assert.Contains("Not addressed (no email in the staff directory, or two people there with the name): John Bryson", html);
        Assert.Contains("Next meeting: 14 Dec &amp; &lt;later&gt;", html);   // notes are HTML-encoded
    }

    /// <summary>Row 2435: in "By project manager" the no-PM group is the grid's label and comes after
    /// every named PM, even one whose name sorts after "(".</summary>
    [Fact]
    public void Html_ByPm_TheNoPmGroupComesLast()
    {
        var jobs = new List<WorkloadMeetingReport.Job>
        {
            Job("31000-01", 1, "", "", Today.AddDays(1)),
            Job("31001-01", 2, "Adam Able", "", Today.AddDays(2)),
            Job("31002-01", 3, "Zed Zulu", "", null),
        };
        var html = WorkloadMeetingReport.Html(Meeting, Today, 2, jobs, null);
        var byPm = html[html.IndexOf("By project manager</p>", StringComparison.Ordinal)..];
        var noPm = byPm.IndexOf(Kor.Operations.PMTools.PmToolsViewModel.NoPmLabel + " <span", StringComparison.Ordinal);
        var adam = byPm.IndexOf("Adam Able <span", StringComparison.Ordinal);
        var zed = byPm.IndexOf("Zed Zulu <span", StringComparison.Ordinal);
        // T01 (row 2451): all three groups present first - a missing one is -1 and passes "noPm > -1".
        Assert.True(noPm >= 0 && adam >= 0 && zed >= 0, $"groups listed: noPm {noPm}, Adam {adam}, Zed {zed}");
        Assert.True(noPm > adam, "no-PM group must follow Adam Able");
        Assert.True(noPm > zed, "no-PM group must follow Zed Zulu");
    }

    /// <summary>D09 (row 2451): the report and the window's top list use ONE dated partition. A next
    /// deadline dated before today (the window's deadline map was read on an earlier day) stays in the due
    /// table on both, first; the report used to drop it from every table but By PM.</summary>
    [Fact]
    public void Html_UsesTheWindowsPartition_AnOverdueCachedDeadlineStaysDue()
    {
        var jobs = new List<WorkloadMeetingReport.Job>
        {
            Job("31251-01", 1, "Conor Murtagh", "", Today.AddDays(3)),
            Job("31184-01", 2, "Jason Stuart", "", Today.AddDays(-1)),   // read yesterday as tomorrow
        };
        var html = WorkloadMeetingReport.Html(Meeting, Today, 2, jobs, null);
        var due = html[html.IndexOf("Due by December 10, 2026</p>", StringComparison.Ordinal)..html.IndexOf("By project manager</p>", StringComparison.Ordinal)];
        var overdue = due.IndexOf("31184-01", StringComparison.Ordinal);
        var later = due.IndexOf("31251-01", StringComparison.Ordinal);
        Assert.True(overdue >= 0 && later > overdue, $"overdue {overdue}, later {later}");

        var rows = jobs.Select(j => new WorkloadMeetingProjectRow
        {
            Wbs1 = j.Wbs1, ProjectName = j.Name, Priority = j.Priority,
            NextDeadline = new Kor.Operations.Financials.ProjectDeadline(j.Wbs1, j.DueDate!.Value, j.DueWhat, ""),
        });
        var window = WorkloadMeetingPanelViewModel.SplitByDeadline(rows, Today, 2);
        Assert.Equal(new[] { "31184-01", "31251-01" }, window.Due.Select(r => r.Wbs1));
    }

    /// <summary>Row 2462: only ACTIVE directory rows are mapped. The inactive row is listed FIRST here, so
    /// a map that merely let the first row win would return old@ and fail.</summary>
    [Fact]
    public void EmailsByName_FromStaffDirectory_ActiveRowWins()
    {
        // The shape read live 27 Nov: an inactive first-name row and an active EMMain row for the same person.
        var staff = new[]
        {
            new Kor.Opportunities.Data.Crm.BdStaffRow(1, "Omar", "old@example.test", "Omar Alcazar Pastrana", false, "deltek:firstname-match"),
            new Kor.Opportunities.Data.Crm.BdStaffRow(2, "omara@example.test", "omara@example.test", "Omar Alcazar Pastrana", true, "deltek:emmain"),
            new Kor.Opportunities.Data.Crm.BdStaffRow(3, "x", null, "No Mailbox", true, "deltek:emmain"),
        };
        var map = WorkloadMeetingReport.EmailsByName(staff);
        Assert.Equal("omara@example.test", map["omar alcazar pastrana"]);
        Assert.False(map.ContainsKey("No Mailbox"));
        Assert.Single(map);
    }

    /// <summary>Row 2462 (29 Nov 2026): a former employee whose name NOBODY else carries - so no active
    /// row can "win" - is not in the map, is not addressed, and is named in the report's "Not addressed"
    /// line. Before, every row with a mailbox was mapped and the draft was addressed to the leaver.
    /// Does not cover: whether the directory's IsActive is right (BdStaffDirectorySyncJob sets it), or a
    /// leaver whose row is still active because the sync has not run since they left.</summary>
    [Fact]
    public void EmailsByName_AFormerEmployeeWithAUniqueName_IsExcluded_AndReportedAsNotAddressed()
    {
        var staff = new[]
        {
            new Kor.Opportunities.Data.Crm.BdStaffRow(1, "pleaver@example.test", "pleaver@example.test", "Pat Leaver", false, "deltek:emmain"),
            new Kor.Opportunities.Data.Crm.BdStaffRow(2, "conor@example.test", "conor@example.test", "Conor Murtagh", true, "deltek:emmain"),
        };
        var map = WorkloadMeetingReport.EmailsByName(staff);
        Assert.False(map.ContainsKey("Pat Leaver"));
        Assert.DoesNotContain("pleaver@example.test", map.Values);

        var jobs = new List<WorkloadMeetingReport.Job>
        {
            Job("31251-01", 1, "Conor Murtagh", "Pat Leaver", Today.AddDays(1)),   // the leaver is still drafting manager
            Job("31184-01", 2, "Pat Leaver", "", Today.AddDays(5)),                // and still PM on another
        };
        var (to, unmatched) = WorkloadMeetingReport.Recipients(jobs, map);
        Assert.Equal(new[] { "conor@example.test" }, to);
        Assert.Equal(new[] { "Pat Leaver" }, unmatched);

        var html = WorkloadMeetingReport.Html(Meeting, Today, 2, jobs, null, unmatched);
        Assert.Contains("Not addressed (no email in the staff directory, or two people there with the name): Pat Leaver", html);
    }

    [Fact]
    public void Recipients_ArePmsAndDraftingManagers_WithUnknownNamesApart()
    {
        var emails = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Conor Murtagh"] = "conor@example.test",
            ["Serban Acosti"] = "serban@example.test",
            ["Jason Stuart"] = "jason@example.test",
            ["Omar Alcazar"] = "omar@example.test",
            ["Lee"] = "lee@example.test",
        };

        var (to, unmatched) = WorkloadMeetingReport.Recipients(Jobs, emails);

        Assert.Equal(new[] { "conor@example.test", "jason@example.test", "serban@example.test" }, to);
        Assert.Equal(new[] { "John Bryson", "Rory Beirne" }, unmatched);   // prioritised, no email on file
    }
}
