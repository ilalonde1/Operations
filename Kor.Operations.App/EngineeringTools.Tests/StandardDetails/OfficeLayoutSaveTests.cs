#nullable enable
using System.Collections.Generic;
using System.Linq;
using Kor.Operations.StandardDetails;
using Xunit;

namespace Kor.Operations.EngineeringTools.Tests.StandardDetails;

/// <summary>
/// Save layout's decision (board row 9671): <see cref="OfficeLayoutSave.Plan"/> matches a sheetlayout read of the MASTER with the
/// office sets by (sheet number, view id) and decides what is written - pure, no database, no Revit.
///
/// COVERS: a field within the bridge's 0.5 mm (MoveToleranceMm) is no change and one past it is (100.4 stays, 100.6 moves); a sheet number differing only in case or spaces still
/// matches; a title Revit does not state keeps the stored one, and only BOTH offsets together replace them; a view read twice on
/// a sheet, held twice by one office set, or the same sheet number AND view in two office sets (named as two sets; two sets
/// sharing a sheet number with different views are matched per set, not refused), refuses and nothing is planned; a
/// changed sheet is written whole, in placement order, other sheets not at all; the Save layout menu item is HIDDEN with no policy
/// and for a user in no Standard Details group.
/// DOES NOT COVER: the bridge or the database (MasterPublisherSheetBuildTests drives SaveLayoutAsync through a fake bridge; the
/// 302N proof runs it on copies); that a PUBLISHER sees the item (group membership comes from the installed App.config - checked
/// by looking at the installed app as a publisher, not here). A same-class fault it would NOT catch:
/// a view that the read reports on the right sheet but whose viewport the gatekeeper swapped with another of the same view.
/// </summary>
public sealed class OfficeLayoutSaveTests
{
    private static readonly IReadOnlyDictionary<long, string> Numbers = new Dictionary<long, string> { [1] = "KOR-D-00001", [2] = "KOR-D-00002", [3] = "KOR-D-00003" };

    private static OfficeLayoutRow Row(int sheetId, string sheet, int order, long view, decimal left, decimal? labelX = null, decimal? labelY = null, decimal? line = null)
        => new(1, sheetId, "Sheet " + sheet, sheet, 1066.8, 762, order, view,
            new ProjectPlacementPayload(Numbers[view], left, 10, 50, 40, null, null, null, labelX, labelY, line, null));

    private static OfficeBuildPlacement Read(string sheet, long view, double left, double? labelX = null, double? labelY = null, double? line = null)
        => new(sheet, view, left, 10, 50, 40, labelX, labelY, line);

    [Fact]
    public void Within_the_bridges_half_millimetre_is_not_a_move_past_it_is_and_the_sheet_number_matches_whatever_its_case()
    {
        var plan = OfficeLayoutSave.Plan(new[] { Row(10, "D1.01", 1, 1, 100) }, new[] { Read(" d1.01 ", 1, 100.4) }, Numbers);
        var moved = OfficeLayoutSave.Plan(new[] { Row(10, "D1.01", 1, 1, 100) }, new[] { Read("D1.01", 1, 100.6) }, Numbers);
        Assert.Equal(100.6m, Assert.Single(Assert.Single(moved.Sheets).Sheet.Placements).LeftMm); // past the bridge's 0.5 mm: a move

        Assert.Empty(plan.Refusals);
        Assert.Empty(plan.Sheets);
        Assert.Equal(0, plan.Changed);
    }

    [Fact]
    public void A_title_revit_does_not_state_keeps_the_stored_one_and_half_an_offset_is_not_taken()
    {
        var office = new[] { Row(10, "D1.01", 1, 1, 100, 3, 4, 25) };

        var none = OfficeLayoutSave.Plan(office, new[] { Read("D1.01", 1, 100) }, Numbers);
        var half = OfficeLayoutSave.Plan(office, new[] { Read("D1.01", 1, 100, labelX: 9) }, Numbers);
        var moved = OfficeLayoutSave.Plan(office, new[] { Read("D1.01", 1, 100, 9, -1, 30) }, Numbers);

        Assert.Equal(0, none.Changed);
        Assert.Equal(0, half.Changed);
        var p = Assert.Single(Assert.Single(moved.Sheets).Sheet.Placements);
        Assert.Equal((9m, -1m, 30m), (p.LabelOffsetXmm!.Value, p.LabelOffsetYmm!.Value, p.LabelLineMm!.Value));
    }

    [Fact]
    public void A_view_twice_on_a_sheet_refuses_and_nothing_is_planned()
    {
        var office = new[] { Row(10, "D1.01", 1, 1, 100), Row(10, "D1.01", 2, 2, 200) };

        var readTwice = OfficeLayoutSave.Plan(office, new[] { Read("D1.01", 1, 120), Read("D1.01", 1, 130), Read("D1.01", 2, 200) }, Numbers);
        var heldTwice = OfficeLayoutSave.Plan(office.Append(Row(10, "D1.01", 3, 1, 100)).ToArray(), new[] { Read("D1.01", 1, 120), Read("D1.01", 2, 200) }, Numbers);

        Assert.Contains("D1.01 KOR-D-00001: the MASTER shows this view twice", Assert.Single(readTwice.Refusals));
        Assert.Empty(readTwice.Sheets);
        Assert.Contains("D1.01 KOR-D-00001: the office set holds this view twice", Assert.Single(heldTwice.Refusals));
        Assert.Empty(heldTwice.Sheets);

        // The same sheet number in two office sets is named as two sets, not as one sheet holding the view twice.
        var twoSets = OfficeLayoutSave.Plan(office.Append(Row(30, "D1.01", 1, 1, 100) with { SetId = 2 }).ToArray(),
            new[] { Read("D1.01", 1, 120), Read("D1.01", 2, 200) }, Numbers);
        Assert.Contains("two office sets (ids 1 and 2) both hold sheet D1.01", Assert.Single(twoSets.Refusals));
        Assert.Empty(twoSets.Sheets);
    }

    [Fact]
    public void A_changed_sheet_is_written_whole_in_its_order_and_an_unchanged_sheet_not_at_all()
    {
        var office = new[] { Row(10, "D1.01", 2, 2, 200), Row(10, "D1.01", 1, 1, 100), Row(20, "D1.02", 1, 3, 300) };

        var plan = OfficeLayoutSave.Plan(office, new[] { Read("D1.01", 1, 100), Read("D1.01", 2, 222.5), Read("D1.02", 3, 300) }, Numbers);

        var sheet = Assert.Single(plan.Sheets);
        Assert.Equal(10, sheet.Sheet.ProjectSheetId);
        Assert.Equal(new[] { ("KOR-D-00001", 100m), ("KOR-D-00002", 222.5m) }, sheet.Sheet.Placements.Select(p => (p.DetailNumber, p.LeftMm)).ToArray());
        Assert.Equal("D1.01 KOR-D-00002: left 200 -> 222.5 mm", Assert.Single(plan.Changes));
        Assert.Equal((3, 3), (plan.Read, plan.Office));
    }

    [Fact]
    public void Save_layout_is_hidden_without_the_publisher_role()
    {
        Assert.False(StandardDetailsWindow.CanSeeSaveLayout(null));
        Assert.False(StandardDetailsWindow.CanSeeSaveLayout(new StandardDetailsAccessPolicy("nobody-9671@example.invalid")));
    }
}
