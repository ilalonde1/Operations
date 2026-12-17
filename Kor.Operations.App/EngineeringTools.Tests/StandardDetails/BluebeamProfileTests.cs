#nullable enable
using System;
using System.IO;
using System.Linq;
using Kor.Operations.StandardDetails;
using Xunit;

namespace Kor.Operations.EngineeringTools.Tests.StandardDetails;

/// <summary>
/// "Add KOR details to my Bluebeam": which of the four sets a person lacks, has older, or has current, read from their profile's
/// ToolSetManager the way Revu.bpx lists sets; the import arguments; the refresh copies only while Bluebeam is closed.
/// COVERS: a set not listed or listed with no file is NotAdded; a listed copy older than the office's is Older and is replaced, with the
/// office file's time, so it then reads Current; a refresh while Bluebeam runs throws and copies nothing; the Revu.exe arguments.
/// DOES NOT COVER: what Revu.exe does with /btximport (proved on KOR-302N, step 4), the window's buttons and waits.
/// A same-class fault it would NOT catch: Bluebeam writing its copy under a different title than the file's own, so the listing never
/// matches and every click imports again.
/// </summary>
public sealed class BluebeamProfileTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "kor-bb-profile-" + Guid.NewGuid().ToString("N"));
    private string Shared => Path.Combine(_root, "shared");
    private string Profile => Path.Combine(_root, "profile");

    public BluebeamProfileTests()
    {
        Directory.CreateDirectory(Shared);
        Directory.CreateDirectory(Profile);
        foreach (var d in BluebeamToolSets.Disciplines)
        {
            File.WriteAllText(Path.Combine(Shared, BluebeamToolSets.FileName(d)), "office " + d);
            File.SetLastWriteTimeUtc(Path.Combine(Shared, BluebeamToolSets.FileName(d)), new DateTime(2026, 12, 16, 22, 0, 0, DateTimeKind.Utc));
        }
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private void Profiled(params (string Title, string Path)[] sets)
        => File.WriteAllText(Path.Combine(Profile, "Revu.bpx"),
            "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<RevuProfile Version=\"1\" Name=\"Revu\">\n  <Record Key=\"ToolSetManager\">\n"
            + string.Concat(sets.Select((s, i) => $"    <ToolSet Index=\"{i}\"><Hidden>False</Hidden><Path>{s.Path}</Path><Title>{s.Title}</Title></ToolSet>\n"))
            + "  </Record>\n</RevuProfile>");

    [Fact]
    public void Sets_not_listed_or_without_a_file_are_not_added()
    {
        Profiled(("My Tools", "My Tools.btx"), ("KOR Standard Details - Steel", "KOR Standard Details - Steel.btx"));
        var states = BluebeamProfile.Compare(Shared, Profile);
        Assert.Equal(4, states.Count);
        Assert.All(states, s => Assert.Equal(BluebeamSetState.NotAdded, s.State));
    }

    [Fact]
    public void An_older_copy_is_replaced_and_then_current_and_never_while_Bluebeam_is_open()
    {
        var local = Path.Combine(Profile, "KOR Standard Details - Concrete.btx");
        File.WriteAllText(local, "old");
        File.SetLastWriteTimeUtc(local, new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc));
        var newer = Path.Combine(Profile, "KOR Standard Details - Steel.btx");
        File.WriteAllText(newer, "imported later");
        File.SetLastWriteTimeUtc(newer, new DateTime(2026, 12, 17, 0, 0, 0, DateTimeKind.Utc));
        Profiled(("KOR Standard Details - Concrete", "KOR Standard Details - Concrete.btx"), ("KOR Standard Details - Steel", newer));

        var states = BluebeamProfile.Compare(Shared, Profile);
        Assert.Equal(BluebeamSetState.Older, states.Single(s => s.Discipline == "Concrete").State);
        Assert.Equal(BluebeamSetState.Current, states.Single(s => s.Discipline == "Steel").State);

        Assert.Throws<InvalidOperationException>(() => BluebeamProfile.Refresh(states, () => true));
        Assert.Equal("old", File.ReadAllText(local));

        Assert.Equal(1, BluebeamProfile.Refresh(states, () => false));
        Assert.Equal("office Concrete", File.ReadAllText(local));
        Assert.Equal(BluebeamSetState.Current, BluebeamProfile.Compare(Shared, Profile).Single(s => s.Discipline == "Concrete").State);
    }

    [Fact]
    public void The_import_is_Bluebeams_own_switch_without_prompts()
        => Assert.Equal("/s /btximport:\"X:\\a b.btx\" /btximport:\"X:\\c.btx\"", BluebeamProfile.ImportArguments(new[] { @"X:\a b.btx", @"X:\c.btx" }));

    [Fact]
    public void The_newest_installed_Revu_with_a_profile_is_found()
    {
        var pf = Path.Combine(_root, "pf");
        var ad = Path.Combine(_root, "ad");
        foreach (var v in new[] { "2019", "21" })
        {
            Directory.CreateDirectory(Path.Combine(pf, "Bluebeam Software", "Bluebeam Revu", v, "Revu"));
            File.WriteAllText(Path.Combine(pf, "Bluebeam Software", "Bluebeam Revu", v, "Revu", "Revu.exe"), "");
        }

        Directory.CreateDirectory(Path.Combine(ad, "Bluebeam Software", "Revu", "21"));
        var found = BluebeamProfile.Find(pf, ad);
        Assert.NotNull(found);
        Assert.Equal("21", found!.Version);
    }
}
