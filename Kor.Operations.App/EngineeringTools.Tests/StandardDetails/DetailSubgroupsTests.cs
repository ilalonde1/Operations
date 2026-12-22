#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Kor.Operations.StandardDetails;
using Xunit;

namespace Kor.Operations.EngineeringTools.Tests.StandardDetails;

/// <summary>
/// Row 10472 W4 (Griffin 2.1): the Details list in subject groups under each discipline (db 212). Covers: a detail is listed once in
/// every group it is in and the read row is its first line; a detail in no group is under "Other details", last of its discipline, so
/// every detail read is listed; the disciplines in the chips' order and the groups in their order; a copy is its own row (selected and
/// bound on its own) that ticks the same detail; Slabs under Concrete and Slabs under General are kept open or closed apart.
/// Does not cover: the window (StandardDetailsEngineerWalkTests walks it on the live catalogue) or the read of db 212.
/// A same-class fault it would NOT catch: a group whose name differs only in case from another's being shown as two headings.
/// </summary>
public sealed class DetailSubgroupsTests
{
    private static DocumentRow Row(string number, string discipline, DetailPicks? picks = null)
        => new() { DetailNumber = number, Discipline = discipline, Title = number + " title", IsDetail = true, Picks = picks };

    [Fact]
    public void Every_detail_is_listed_once_in_each_of_its_groups_and_once_under_Other_when_in_none()
    {
        var rows = new List<DocumentRow> { Row("D-1", "Concrete"), Row("D-2", "Concrete"), Row("D-3", "Wood Frame"), Row("D-4", "Concrete") };
        var groups = new[]
        {
            new DetailGroupMembership("D-1", "Slabs", 80), new DetailGroupMembership("D-1", "Foundations", 10),
            new DetailGroupMembership("D-2", "Slabs", 80), new DetailGroupMembership("D-3", "Stairs", 150),
        };

        var listed = DetailsBrowser.Sectioned(rows, groups);

        Assert.Equal(
            new[] { "Concrete / Foundations D-1", "Concrete / Slabs D-1", "Concrete / Slabs D-2", "Concrete / Other details D-4", "Wood Frame / Stairs D-3" },
            listed.Select(x => $"{x.Subgroup!.Key} {x.DetailNumber}"));
        Assert.All(rows, row => Assert.Contains(listed, x => ReferenceEquals(x, row))); // the rows read are all listed
        Assert.Equal(rows.Count, listed.Select(x => x.DetailNumber).Distinct().Count());
        Assert.Equal("Concrete  ·  3 details", listed[0].Section!.ToString());
        Assert.Equal("Wood Frame  ·  1 detail", listed[^1].Section!.ToString());
        // The discipline's heading is over its first group only (one level of groups: the list's columns stay as wide as the list).
        Assert.Equal(new[] { "Concrete  ·  3 details", null, null, null, "Wood Frame  ·  1 detail" }, listed.Select(x => x.Subgroup!.SectionHeading));
    }

    [Fact]
    public void A_copy_is_a_row_of_its_own_that_ticks_the_same_detail()
    {
        var picks = new DetailPicks();
        var read = Row("D-1", "Concrete", picks);
        var listed = DetailsBrowser.Sectioned(new[] { read }, new[] { new DetailGroupMembership("D-1", "Slabs", 80), new DetailGroupMembership("D-1", "Walls", 50) });

        Assert.Equal(2, listed.Count);
        Assert.Same(read, listed[0]); // Walls (50) before Slabs (80): the read row is the first group's line
        Assert.Equal("Walls", listed[0].Subgroup!.Name);
        var copy = listed[1];
        Assert.NotSame(read, copy);
        var told = new List<string?>();
        read.PropertyChanged += (_, e) => told.Add(e.PropertyName);
        copy.IsPicked = true;
        Assert.True(read.IsPicked);
        Assert.Empty(told); // the copy's change is not raised on the read row's bindings (each is told by DetailsBrowser.PicksChanged)
    }

    [Fact]
    public void Disciplines_follow_the_chips_and_a_group_is_kept_by_discipline_and_name()
    {
        var rows = new[] { Row("W-1", "Wood Frame"), Row("G-1", "General"), Row("S-1", "Steel"), Row("C-1", "Concrete") };
        var groups = rows.Select(r => new DetailGroupMembership(r.DetailNumber, "Slabs", 80)).ToList();

        var listed = DetailsBrowser.Sectioned(rows, groups);

        Assert.Equal(new[] { "Concrete", "Steel", "General", "Wood Frame" }, listed.Select(x => x.Section!.Discipline));
        Assert.Equal(4, listed.Select(x => x.Subgroup!.Key).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal("Slabs", listed[0].Subgroup!.ToString()); // the heading shows the name alone
    }
}
