#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Xml.Linq;
using Kor.Operations.StandardDetails;
using Microsoft.Data.SqlClient;
using Xunit;

namespace Kor.Operations.EngineeringTools.Tests.StandardDetails;

/// <summary>
/// Project detail sets in the composer (board row 9666; db 197/198/200).
///
/// COVERS: the combined PDF of a set (every sheet in order, each followed by its own instruction pages, every instruction
/// in the text); the @Placements JSON carrying exactly the twelve names the procedure's OPENJSON reads; who may use job and
/// office sets, and the save/combine states with the reason shown when blocked; the stored-frame to composer-frame
/// conversion (centre vs corner) and the office frame (panel outside the shell, nothing clamped or refused for overlap);
/// and, only with KOR_PROJECTSET_LIVE=1, the five procedures on the live KorStandards inside ONE transaction that is
/// always rolled back (create set, two sheets, reorder, remove, an unapproved detail refused whole, the refusal's own words).
/// DOES NOT COVER: role lookup (SecurityGroupAccess), WPF event wiring, the canvas after Open (rendered separately and
/// looked at), the SaveFileDialog, or the Revit side of an office sheet (publish is row 9670).
/// A same-class fault it would NOT catch: a placement the composer moves by a rounding of its centre text (e.g. a drag that
/// snaps) before save - the frame test checks the arithmetic, not what the canvas does to the numbers between open and save.
/// </summary>
public sealed class ProjectSetTests
{
    private static readonly DateTime Generated = new(2026, 12, 7, 20, 0, 0, DateTimeKind.Utc);

    private static CustomSheetSpec Sheet(string number, string name, double width, params CustomSheetPlacementSpec[] placements)
        => new(width, 609.6, number, name, "tester", Generated, placements, "30816-02", "Set-wide: use the project's own grid lines.");

    [Fact]
    public void Combining_two_sheets_gives_each_sheet_then_its_instructions_in_order_with_every_instruction()
    {
        var a = Sheet("P-01", "Foundations", 914.4,
            new CustomSheetPlacementSpec("KOR-D-01004", null, 20, 20, 200, 120, "Footing", "Widen the footing to 900 at grid C."),
            new CustomSheetPlacementSpec("KOR-D-01014", null, 260, 20, 200, 120, "Pile cap", "Use four piles, not three."));
        var b = Sheet("P-02", "Slab edges", 914.4,
            new CustomSheetPlacementSpec("KOR-D-01362", null, 20, 20, 200, 120, "Slab edge", "Drop the edge 50 mm at the lobby."));

        var result = CustomPdfSheetComposer.BuildSetWithReport(new[] { a, b });

        using var pdf = UglyToad.PdfPig.PdfDocument.Open(result.Pdf);
        Assert.Equal(4, pdf.NumberOfPages); // sheet A, its instructions, sheet B, its instructions
        Assert.Contains("Foundations", pdf.GetPage(1).Text);
        Assert.Contains("Widen the footing to 900 at grid C.", pdf.GetPage(2).Text);
        Assert.Contains("Use four piles, not three.", pdf.GetPage(2).Text);
        Assert.Contains("Slab edges", pdf.GetPage(3).Text);
        Assert.Contains("Drop the edge 50 mm at the lobby.", pdf.GetPage(4).Text);
        Assert.DoesNotContain("Drop the edge", pdf.GetPage(2).Text);
        Assert.Contains("Set-wide: use the project's own grid lines.", pdf.GetPage(2).Text);
        Assert.Contains("Set-wide: use the project's own grid lines.", pdf.GetPage(4).Text);
        // Sheet pages are sheet-sized, instruction pages A4.
        Assert.Equal(914.4 * 72 / 25.4, pdf.GetPage(1).Width, 1);
        Assert.Equal(595, pdf.GetPage(2).Width, 0);
        // No art captured: each detail is reported once, named with its sheet.
        Assert.Equal(3, result.ArtIssues.Count);
        Assert.Contains(result.ArtIssues, i => i.DetailNumber == "P-02 Slab edges: KOR-D-01362");
    }

    [Fact]
    public void A_single_sheet_still_builds_as_before()
    {
        var a = Sheet("P-01", "Foundations", 914.4, new CustomSheetPlacementSpec("KOR-D-01004", null, 20, 20, 200, 120, "Footing", "Widen it."));
        var single = CustomPdfSheetComposer.BuildWithReport(a);
        using var pdf = UglyToad.PdfPig.PdfDocument.Open(single.Pdf);
        Assert.Equal(2, pdf.NumberOfPages);
        Assert.Equal("KOR-D-01004", Assert.Single(single.ArtIssues).DetailNumber);
    }

    [Fact]
    public void An_office_sheet_prints_its_viewports_as_they_are_and_a_job_sheet_still_refuses_an_overlap()
    {
        // Shapes from the live office sets (7 Dec): a viewport 13 mm above the top edge, two overlapping, one across the
        // composer's 185 mm strip. The office page is the shell plus the panel beside it.
        var frame = new ProjectSheetFrame(914.4, 609.6, Office: true);
        var placements = new[]
        {
            new CustomSheetPlacementSpec("KOR-D-01362", null, 254.71, -13.12, 172.5, 86.99),
            new CustomSheetPlacementSpec("KOR-D-01430", null, 300, 40, 171.92, 80.07),
            new CustomSheetPlacementSpec("KOR-D-01301", null, 800, 100, 100, 100),
        };
        var office = new CustomSheetSpec(frame.PaperWidthMm, frame.PaperHeightMm, "D1.01", "GENERAL NOTES", "gatekeeper", Generated,
            placements, "office", "", CheckLayout: false);
        using (var pdf = UglyToad.PdfPig.PdfDocument.Open(CustomPdfSheetComposer.BuildSetWithReport(new[] { office }).Pdf))
        {
            Assert.Equal((914.4 + 185) * 72 / 25.4, pdf.GetPage(1).Width, 1);
        }

        var job = office with { SheetWidthMm = 914.4, CheckLayout = true };
        var refused = Assert.Throws<InvalidOperationException>(() => CustomPdfSheetComposer.BuildSetWithReport(new[] { job }));
        Assert.Contains("KOR-D-01362", refused.Message);
    }

    [Fact]
    public void The_placements_json_carries_exactly_the_procedure_field_names()
    {
        var occurrence = Guid.Parse("6f1d3c52-8b7a-4f43-9a51-6a2b3c4d5e6f");
        var json = ProjectSetPayload.BuildPlacementsJson(new[]
        {
            new ProjectPlacementPayload("KOR-D-01004", 20.5m, 30.25m, 200m, 150m, "Bar size to suit the schedule", occurrence, 96, 131.04m, -9.55m, 96.92m, "## - Detail Title - General"),
            new ProjectPlacementPayload("KOR-D-01014", 240m, 20m, 200m, 150m, null, null, null, null, null, null, null),
        });

        using var doc = JsonDocument.Parse(json);
        Assert.Equal(JsonValueKind.Array, doc.RootElement.ValueKind);
        var expected = new[] { "detailNumber", "leftMm", "topMm", "widthMm", "heightMm", "instructions", "occurrenceId", "scale",
            "labelOffsetXmm", "labelOffsetYmm", "labelLineMm", "viewportType", "jobTitle" }; // jobTitle: db 213, always written (null = none)
        foreach (var element in doc.RootElement.EnumerateArray())
        {
            Assert.Equal(expected, element.EnumerateObject().Select(p => p.Name).ToArray());
        }

        var first = doc.RootElement[0];
        Assert.Equal("KOR-D-01004", first.GetProperty("detailNumber").GetString());
        Assert.Equal(30.25m, first.GetProperty("topMm").GetDecimal());
        Assert.Equal(occurrence, first.GetProperty("occurrenceId").GetGuid());
        Assert.Equal(96, first.GetProperty("scale").GetInt32());
        Assert.Equal(-9.55m, first.GetProperty("labelOffsetYmm").GetDecimal());
        Assert.Equal(JsonValueKind.Null, doc.RootElement[1].GetProperty("instructions").ValueKind);
        Assert.Equal("[12,7,30]", ProjectSetPayload.BuildSheetOrderJson(new[] { 12, 7, 30 }));
    }

    [Theory]
    //          owner     contribute publish  allowed
    [InlineData("office", true,      false,   false)]
    [InlineData("office", false,     false,   false)]
    [InlineData("office", true,      true,    true)]
    [InlineData("job",    true,      false,   true)]
    [InlineData("job",    false,     true,    true)]
    [InlineData("job",    false,     false,   false)]
    public void Office_sets_are_the_gatekeepers_and_job_sets_need_a_contributor(string owner, bool canContribute, bool canPublish, bool allowed)
    {
        var refusal = ProjectSetAccess.Refusal(owner, canContribute, canPublish);
        Assert.Equal(allowed, refusal is null);
        if (!allowed) Assert.False(string.IsNullOrWhiteSpace(refusal));
        if (owner == "office" && !allowed) Assert.Contains("gatekeeper", refusal);
        Assert.Equal(canPublish, ProjectSetAccess.CanSeeOfficeSets(canPublish));
    }

    [Fact]
    public void A_blocked_project_set_action_says_why()
    {
        var ready = new ProjectSetUiState(false, false, true, true, false, true, 2, false, 3, 1);
        Assert.True(ready.CanSave);
        Assert.True(ready.CanCombine);
        Assert.True(ready.CanMoveUp);
        Assert.True(ready.CanMoveDown);

        Assert.StartsWith("Ready:", ready.Describe());
        // The button's label and every status text come from one state.
        var update = ready with { IsUpdate = true };
        Assert.Equal("Update in set", update.SaveLabel);
        Assert.Equal("Ready: Update in set replaces this sheet; Combine PDF prints the set.", update.Describe());
        Assert.Equal("To update in the set: finish the sheet (see the step at the top).", (update with { PlacementCount = 0 }).SaveReason());
        Assert.Equal("Add to set", ready.SaveLabel);
        // The office sheet's next step, the guide's sentence.
        var office0 = ready with { Office = true, HasChosenSet = false, HasShellNumber = false };
        Assert.Equal("Office sheet: pick an office set (Find sets), or name a new one.", office0.OfficeNextStep());
        Assert.Equal("Office sheet: enter its shell sheet #.", (office0 with { HasChosenSet = true }).OfficeNextStep());
        Assert.Equal("Office sheet ready: Add to set stores it in the office set.", (office0 with { HasChosenSet = true, HasShellNumber = true }).OfficeNextStep());
        Assert.Null(ready.SaveReason());
        Assert.Null(ready.CombineReason());

        var office = ready with { Office = true, HasShellNumber = false };
        Assert.False(office.CanSave);
        Assert.Equal("To add to a set: enter the shell sheet #.", office.Describe());

        Assert.Equal("To add to a set: enter the Project #, then Find sets.", (ready with { HasJobNumber = false }).SaveReason());

        // Both greyed: both say why, one line each (the 7 Dec render had Combine PDF greyed with no reason).
        var newSet = ready with { HasChosenSet = false, SheetCount = 0, SelectedSheetIndex = -1 };
        Assert.False(newSet.CanCombine);
        // Griffin 3.1 (row 10472): a job's new set needs no name (it is "Details"); an office set still does.
        Assert.Equal("To combine: pick a set that has saved sheets.", newSet.Describe());
        Assert.True(newSet.CanSave);
        var officeNew = newSet with { Office = true, HasShellNumber = true };
        Assert.False(officeNew.CanSave);
        Assert.Equal("To add to a set: pick a set, or name a new one." + Environment.NewLine + "To combine: pick a set that has saved sheets.", officeNew.Describe());
        Assert.True((officeNew with { HasNewSetName = true }).CanSave);
        Assert.Equal("To combine: add a sheet to this set first.", (ready with { SheetCount = 0, SelectedSheetIndex = -1 }).Describe());

        // A missing detail or name is said once, by the guide; the panel only points to it.
        Assert.Equal("To add to a set: finish the sheet (see the step at the top).", (ready with { PlacementCount = 0 }).SaveReason());
        Assert.Equal("To add to a set: finish the sheet (see the step at the top).", (ready with { HasSheetName = false }).SaveReason());
        Assert.False((ready with { SelectedSheetIndex = 0 }).CanMoveUp);
        Assert.False((ready with { SelectedSheetIndex = 2 }).CanMoveDown);
        Assert.False((ready with { Busy = true }).CanSave);
    }

    [Fact]
    public void The_stored_frame_is_the_composer_frame_held_by_its_corner()
    {
        // A live office placement (Concrete tower - D, D1.01, KOR-D-01362): LeftMm 254.71, TopMm 8.17, 172.50 x 86.99.
        var (cx, cy) = ProjectSheetFrame.FromStored(254.71, 8.17, 172.5, 86.99);
        Assert.Equal(340.96, cx, 6);
        Assert.Equal(51.665, cy, 6);
        var (left, top) = ProjectSheetFrame.ToStored(cx, cy, 172.5, 86.99);
        Assert.Equal(254.71, left, 6);
        Assert.Equal(8.17, top, 6);
        Assert.Equal(254.71m, ProjectSetPayload.Mm(left));

        var job = ProjectSheetFrame.DefaultJob;
        Assert.Equal(914.4, job.PaperWidthMm);
        Assert.Equal(914.4 - 185, job.DrawingWidthMm, 6);
        Assert.True(job.Clamps);

        var office = new ProjectSheetFrame(1066.8, 762, Office: true);
        Assert.Equal(1066.8 + 185, office.PaperWidthMm, 6);
        Assert.Equal(1066.8, office.DrawingWidthMm, 6); // the whole shell is drawing area
        Assert.Equal(1066.8, office.ShellWidthMm);       // and the shell's size is what is saved
        Assert.False(office.Clamps);
    }

    // ------------------------------------------------------------------ retiring a set (row 9672)

    [Theory]
    //          owner     contribute publish allowed
    [InlineData("job",    true,      false,  true)]
    [InlineData("job",    false,     true,   true)]
    [InlineData("job",    false,     false,  false)]
    [InlineData("office", true,      false,  false)]
    [InlineData("office", false,     true,   true)]
    [InlineData("office", true,      true,   true)]
    public void Retiring_a_set_follows_the_sets_owner(string owner, bool canContribute, bool canPublish, bool allowed)
    {
        var set = new ProjectSetRow(9, owner, owner == "office" ? "office" : "30816-02", "Any set", "", 2);
        Assert.Equal(allowed, ProjectSetAccess.RetireRefusal(set, canContribute, canPublish) is null);
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData("too short", false)]
    [InlineData("nineteen characters", false)]           // 19
    [InlineData("   nineteen characters   ", false)]     // padding does not count, as in the procedure
    [InlineData("twenty characters ok", true)]           // 20
    [InlineData("Saved under the wrong project number.", true)]
    public void A_set_is_retired_only_with_a_reason_of_twenty_characters(string reason, bool accepted)
        => Assert.Equal(accepted, RetireDetailWindow.ReasonRefusal(reason, ProjectSetPayload.MinRetireReason) is null);

    [Fact]
    public void An_empty_reason_names_what_is_being_retired_and_the_detail_wording_is_unchanged()
    {
        Assert.Equal("A reason is required. A detail that vanishes with no reason cannot be defended to the engineer who used it.",
            RetireDetailWindow.ReasonRefusal("  ", 1));
        Assert.StartsWith("A reason is required. A set that vanishes", RetireDetailWindow.ReasonRefusal("", 20, "A set"));
    }

    [Fact]
    public void Retire_set_needs_a_saved_set_chosen_and_an_idle_window()
    {
        ProjectSetUiState State(bool busy, bool chosen) => new(busy, false, true, chosen, false, true, 1, false, 1, -1);
        Assert.True(State(busy: false, chosen: true).CanRetire);
        Assert.False(State(busy: true, chosen: true).CanRetire);
        Assert.False(State(busy: false, chosen: false).CanRetire);
    }

    // ------------------------------------------------------------------ live, rolled back (KOR_PROJECTSET_LIVE=1)

    [SkippableLiveFact]
    public async Task The_procedures_round_trip_on_KorStandards_inside_a_rolled_back_transaction()
    {
        var reader = new KorStandardsReadRepository(Conn("KorStandardsDb"));
        var approved = (await reader.LoadApprovedDetailNumbersAsync()).OrderBy(x => x, StringComparer.Ordinal).Take(2).ToArray();
        Assert.Equal(2, approved.Length);
        var job = "zz-test-9666-" + Guid.NewGuid().ToString("N")[..8];
        var promoter = new KorStandardsPromoterRepository(Conn("KorStandardsPromoterDb"));

        await using (var cn = new SqlConnection(Conn("KorStandardsPromoterDb")))
        {
            await cn.OpenAsync();
            await using var tx = (SqlTransaction)await cn.BeginTransactionAsync();
            try
            {
                ProjectPlacementPayload P(string number, string? instruction) =>
                    new(number, 20m, 20m, 200m, 150m, instruction, null, null, null, null, null, null);

                var a = await promoter.SaveSetAndSheetAsync(new ProjectSetSave(null, job, "Typical details", "Whole-job note", "job"), null,
                    new ProjectSheetSave(null, "Sheet A", null, 914.4, 609.6, new[] { P(approved[0], "Bar size to suit the schedule") }), "row-9666-test", cn, tx);
                Assert.True(a.Ok, a.Message);
                var b = await promoter.SaveSetAndSheetAsync(null, a.ProjectSetId,
                    new ProjectSheetSave(null, "Sheet B", null, 914.4, 609.6, new[] { P(approved[1], null) }), "row-9666-test", cn, tx);
                Assert.True(b.Ok, b.Message);

                var reorder = await promoter.ReorderProjectSheetsAsync(a.ProjectSetId!.Value, new[] { b.ProjectSheetId!.Value, a.ProjectSheetId!.Value }, "row-9666-test", cn, tx);
                Assert.True(reorder.ok, reorder.message);
                var partial = await promoter.ReorderProjectSheetsAsync(a.ProjectSetId!.Value, new[] { b.ProjectSheetId!.Value }, "row-9666-test", cn, tx);
                Assert.False(partial.ok);
                Assert.Contains("every live sheet", partial.message);

                // An unapproved detail refuses the WHOLE sheet, in the database's own words.
                var refused = await promoter.SaveSetAndSheetAsync(null, a.ProjectSetId,
                    new ProjectSheetSave(null, "Sheet C", null, 914.4, 609.6, new[] { P(approved[0], null), P("KOR-D-99999", null) }), "row-9666-test", cn, tx);
                Assert.False(refused.Ok);
                Assert.Contains("not approved: KOR-D-99999", refused.Message);

                var removed = await promoter.RemoveProjectSheetAsync(a.ProjectSheetId!.Value, "row-9666-test", cn, tx);
                Assert.True(removed.ok, removed.message);
                var shortReason = await promoter.RetireProjectSetAsync(a.ProjectSetId!.Value, "too short", "row-9666-test", cn, tx);
                Assert.False(shortReason.ok);
                Assert.Contains("20 characters", shortReason.message);

                // Row 9672: what Retire set sends - a reason of 20+ characters - retires it; after that the set is gone from the
                // live sets (a second retire and a new sheet are both refused), all inside this rolled-back transaction.
                var retired = await promoter.RetireProjectSetAsync(a.ProjectSetId!.Value, "Saved under the wrong project number.", "row-9672-test", cn, tx);
                Assert.True(retired.ok, retired.message);
                var again = await promoter.RetireProjectSetAsync(a.ProjectSetId!.Value, "Saved under the wrong project number.", "row-9672-test", cn, tx);
                Assert.False(again.ok);
                Assert.Contains("already retired", again.message);
                var intoRetired = await promoter.SaveSetAndSheetAsync(null, a.ProjectSetId,
                    new ProjectSheetSave(null, "Sheet D", null, 914.4, 609.6, new[] { P(approved[0], null) }), "row-9672-test", cn, tx);
                Assert.False(intoRetired.Ok);
                Assert.Contains("retired", intoRetired.Message);
            }
            finally
            {
                await tx.RollbackAsync();
            }
        }

        Assert.Empty(await reader.LoadProjectSetsAsync(job, "job")); // nothing survived the rollback
        var office = await reader.LoadProjectSetsAsync("office", "office");
        Assert.NotEmpty(office);
        var content = await reader.LoadProjectSetContentAsync(office[0].Id);
        Assert.NotEmpty(content.Sheets);
        Assert.All(content.Placements, p => Assert.NotNull(p.OccurrenceId));
    }

    /// <summary>Row 10472 (Ian 22 Dec #159021; db 213), on the live KorStandards inside ONE transaction that is always rolled back: a job
    /// sheet saved with a job title on one detail is read back (as the composer's reopen reads it) with numbers 1, 2 in the saved order,
    /// the title on its own detail and the master's Title beside it; saved again in the other order the numbers follow the list and the
    /// title follows its detail; the procedure counts the titles it stored; and detail.Detail is byte-for-byte what it was (CHECKSUM_AGG
    /// over every detail's number and title, before and after) - the master is never renamed.
    /// DOES NOT: commit anything, or test an office sheet's refusal (db 213 probes 8 and 9 do).
    /// Same-class fault it would miss: a change to a detail.Detail column other than DetailNumber and Title.</summary>
    [SkippableLiveFact]
    public async Task A_job_title_is_stored_with_its_placement_and_the_master_is_never_renamed()
    {
        var reader = new KorStandardsReadRepository(Conn("KorStandardsDb"));
        var approved = (await reader.LoadApprovedDetailNumbersAsync()).OrderBy(x => x, StringComparer.Ordinal).Take(2).ToArray();
        Assert.Equal(2, approved.Length);
        var job = "zz-test-10472-" + Guid.NewGuid().ToString("N")[..8];
        var promoter = new KorStandardsPromoterRepository(Conn("KorStandardsPromoterDb"));
        const string masterSql = "SELECT CONCAT(COUNT(*), N'|', CHECKSUM_AGG(CHECKSUM(DetailNumber, Title))) FROM detail.Detail";

        // Read as the app's reader login on its own connection, READ UNCOMMITTED: the promoter login may not read the view (SELECT denied),
        // and the reader must see what the open transaction has written before it is rolled back.
        async Task<string> Scalar(SqlConnection cn, SqlTransaction? tx, string sql)
        {
            await using var cmd = new SqlCommand("SET TRANSACTION ISOLATION LEVEL READ UNCOMMITTED; " + sql, cn, tx);
            return Convert.ToString(await cmd.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture) ?? "";
        }

        string masterBefore;
        await using (var plain = new SqlConnection(Conn("KorStandardsDb")))
        {
            await plain.OpenAsync();
            masterBefore = await Scalar(plain, null, masterSql);
        }

        await using (var cn = new SqlConnection(Conn("KorStandardsPromoterDb")))
        {
            await cn.OpenAsync();
            await using var tx = (SqlTransaction)await cn.BeginTransactionAsync();
            await using var dirty = new SqlConnection(Conn("KorStandardsDb"));
            await dirty.OpenAsync();
            try
            {
                ProjectPlacementPayload P(string number, decimal left, string? title) =>
                    new(number, left, 20m, 200m, 150m, null, null, null, null, null, null, null, title);
                string Read(int sheet) => $@"SELECT STRING_AGG(CONCAT(PlacementOrder, N' ', DetailNumber, N' [', ISNULL(JobTitle, N'-'), N'] master ', CASE WHEN Title = JobTitle THEN N'RENAMED' ELSE N'kept' END), N' | ')
                    WITHIN GROUP (ORDER BY PlacementOrder) FROM detail.vw_ProjectSetDetails WHERE ProjectSheetId = {sheet}";

                var a = await promoter.SaveSetAndSheetAsync(new ProjectSetSave(null, job, "Details", "", "job"), null,
                    new ProjectSheetSave(null, "Numbers", null, 914.4, 609.6, new[] { P(approved[0], 20m, "  FOOTING AT GRID A  "), P(approved[1], 240m, null) }), "row-10472-test", cn, tx);
                Assert.True(a.Ok, a.Message);
                Assert.Equal(1, a.JobTitles);
                Assert.Equal($"1 {approved[0]} [FOOTING AT GRID A] master kept | 2 {approved[1]} [-] master kept", await Scalar(dirty, null, Read(a.ProjectSheetId!.Value)));

                var b = await promoter.SaveSetAndSheetAsync(null, a.ProjectSetId,
                    new ProjectSheetSave(a.ProjectSheetId, "Numbers", null, 914.4, 609.6, new[] { P(approved[1], 240m, "SLAB EDGE AT LEVEL 2"), P(approved[0], 20m, "FOOTING AT GRID A") },
                        a.RowVersion), "row-10472-test", cn, tx);
                Assert.True(b.Ok, b.Message);
                Assert.Equal(2, b.JobTitles);
                Assert.Equal($"1 {approved[1]} [SLAB EDGE AT LEVEL 2] master kept | 2 {approved[0]} [FOOTING AT GRID A] master kept", await Scalar(dirty, null, Read(a.ProjectSheetId!.Value)));

                // jobTitle null clears it: the master's title stands again.
                var c = await promoter.SaveSetAndSheetAsync(null, a.ProjectSetId,
                    new ProjectSheetSave(a.ProjectSheetId, "Numbers", null, 914.4, 609.6, new[] { P(approved[1], 240m, null), P(approved[0], 20m, "FOOTING AT GRID A") },
                        b.RowVersion), "row-10472-test", cn, tx);
                Assert.True(c.Ok, c.Message);
                Assert.Equal(1, c.JobTitles);

                Assert.Equal(masterBefore, await Scalar(dirty, null, masterSql)); // with the titles saved and not yet rolled back
            }
            finally
            {
                await tx.RollbackAsync();
            }
        }

        Assert.Empty(await reader.LoadProjectSetsAsync(job, "job")); // nothing survived the rollback
        await using (var plain = new SqlConnection(Conn("KorStandardsDb")))
        {
            await plain.OpenAsync();
            Assert.Equal(masterBefore, await Scalar(plain, null, masterSql));
        }

        // The composer's own read, on what is live (the office sets: the one data every database has): each sheet's placements come back
        // numbered 1..N, JobTitle is read (no fallback), and an office sheet has none.
        var officeSets = await reader.LoadProjectSetsAsync("office", "office");
        Assert.NotEmpty(officeSets);
        foreach (var set in officeSets)
        {
            var content = await reader.LoadProjectSetContentAsync(set.Id);
            Assert.True(content.JobTitlesStored, "db 213 is applied: the read must not have fallen back");
            Assert.All(content.Sheets, sh => Assert.Equal(Enumerable.Range(1, content.PlacementsOf(sh.Id).Count), content.PlacementsOf(sh.Id).Select(p => p.PlacementOrder)));
            Assert.All(content.Placements, p => Assert.Null(p.JobTitle)); // an office sheet has none
        }
    }

    /// <summary>Cleanup row 36 (22 Dec): the flag the read sets is USED - a set read from a database without db 213 gives Compose Sheet a
    /// line for its status when a job sheet is opened; a set read with job titles gives none, and neither does an office set (its sheets
    /// carry no job titles on any database). DOES NOT: prove the window shows the line (SheetComposerWindow's open-sheet handler adds it).</summary>
    [Fact]
    public void A_set_read_without_job_titles_says_so_for_a_job_sheet_only()
    {
        var held = new ProjectSetContent(Array.Empty<ProjectSheetRow>(), Array.Empty<ProjectPlacementRow>());
        Assert.True(held.JobTitlesStored);
        Assert.Null(held.JobTitlesNote(office: false));
        Assert.Null(held.JobTitlesNote(office: true));

        var notHeld = held with { JobTitlesStored = false };
        Assert.Equal(ProjectSetContent.JobTitlesNotHeld, notHeld.JobTitlesNote(office: false));
        Assert.Null(notHeld.JobTitlesNote(office: true));
        Assert.Contains("does not hold job titles yet", ProjectSetContent.JobTitlesNotHeld);
        Assert.Contains("Tell the Standard Details gatekeeper", ProjectSetContent.JobTitlesNotHeld);
    }

    /// <summary>Cold look 22 Dec: the read's fallback for a database WITHOUT db 213, driven with a real missing column on the live view (a
    /// name that does not exist stands in for JobTitle): SQL Server's error is the 207 the fallback catches, the read is run again without
    /// it, and the exact query the app uses before 213 (PlacementsSqlHead + PlacementsSqlTail) runs on the live view. Any other error is
    /// not swallowed. DOES NOT: run against a database that really lacks 213 (none exists since 22 Dec 09:42).</summary>
    [SkippableLiveFact]
    public async Task A_database_without_the_job_title_column_is_read_as_before_it()
    {
        await using var cn = new SqlConnection(Conn("KorStandardsDb"));
        await cn.OpenAsync();
        var ran = new List<string>();
        var with = await KorStandardsReadRepository.WithJobTitlesElseWithoutAsync(async titles =>
        {
            ran.Add(titles ? "with" : "without");
            await using var cmd = new SqlCommand(KorStandardsReadRepository.PlacementsSqlHead + (titles ? ", NoSuchColumnBefore213" : "") + KorStandardsReadRepository.PlacementsSqlTail, cn);
            cmd.Parameters.Add("@set", System.Data.SqlDbType.Int).Value = 0;
            await using var r = await cmd.ExecuteReaderAsync();
            Assert.Equal(titles ? 17 : 16, r.FieldCount);
        });
        Assert.False(with);
        Assert.Equal(new[] { "with", "without" }, ran);

        var other = await Assert.ThrowsAsync<SqlException>(() => KorStandardsReadRepository.WithJobTitlesElseWithoutAsync(async _ =>
        {
            await using var cmd = new SqlCommand("SELECT 1 FROM detail.NoSuchObjectAtAll", cn);
            await cmd.ExecuteScalarAsync();
        }));
        Assert.NotEqual(KorStandardsReadRepository.InvalidColumnName, other.Number);
    }

    private static string Conn(string name)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Kor.Operations.App.csproj"))) dir = dir.Parent;
        Assert.True(dir is not null, "Could not locate Kor.Operations.App.csproj from the test output directory.");
        return XDocument.Load(Path.Combine(dir!.FullName, "App.config")).Descendants("connectionStrings").Elements("add")
            .First(x => (string?)x.Attribute("name") == name).Attribute("connectionString")!.Value;
    }

    private sealed class SkippableLiveFactAttribute : FactAttribute
    {
        public SkippableLiveFactAttribute()
        {
            if (Environment.GetEnvironmentVariable("KOR_PROJECTSET_LIVE") != "1")
                Skip = "Writes KorStandards inside a transaction that is always rolled back; set KOR_PROJECTSET_LIVE=1 to run.";
        }
    }
}
