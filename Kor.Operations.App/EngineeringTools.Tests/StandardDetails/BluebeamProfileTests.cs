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

        Assert.Throws<BluebeamOpenException>(() => BluebeamProfile.Refresh(states, () => true));
        Assert.Empty(Directory.GetFiles(Profile, "*.kor-new"));
        Assert.Equal("old", File.ReadAllText(local));

        Assert.Equal(1, BluebeamProfile.Refresh(states, () => false));
        Assert.Equal("office Concrete", File.ReadAllText(local));
        Assert.Equal(BluebeamSetState.Current, BluebeamProfile.Compare(Shared, Profile).Single(s => s.Discipline == "Concrete").State);
    }

    // ---- the automatic refresh (Ian, 16 Dec about 22:33: "yes make it automatic") ----

    private string Local(string discipline) => Path.Combine(Profile, BluebeamToolSets.FileName(discipline));

    private void Have(string discipline, string text, DateTime written)
    {
        File.WriteAllText(Local(discipline), text);
        File.SetLastWriteTimeUtc(Local(discipline), written);
    }

    private void ProfiledAll() => Profiled(BluebeamToolSets.Disciplines.Select(d => (BluebeamToolSets.SetTitle(d), BluebeamToolSets.FileName(d))).ToArray());

    [Fact]
    public void Auto_refresh_replaces_an_older_copy_while_Bluebeam_is_closed()
    {
        ProfiledAll();
        foreach (var d in BluebeamToolSets.Disciplines) Have(d, "old " + d, new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc));
        Assert.Equal(4, BluebeamProfile.AutoRefresh(Shared, Profile, () => false));
        Assert.All(BluebeamToolSets.Disciplines, d => Assert.Equal("office " + d, File.ReadAllText(Local(d))));
        Assert.Empty(Directory.GetFiles(Profile, "*.kor-new"));
        Assert.Equal(0, BluebeamProfile.AutoRefresh(Shared, Profile, () => false));   // then current: nothing to do
    }

    [Fact]
    public void Auto_refresh_skips_while_Bluebeam_is_open_and_if_it_opens_before_the_swap()
    {
        ProfiledAll();
        Have("Concrete", "old", new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc));
        Assert.Equal(0, BluebeamProfile.AutoRefresh(Shared, Profile, () => true));
        Assert.Equal("old", File.ReadAllText(Local("Concrete")));

        var calls = 0;   // closed at the start, open by the time the copy is ready to swap in
        Assert.Equal(0, BluebeamProfile.AutoRefresh(Shared, Profile, () => ++calls > 1));
        Assert.Equal("old", File.ReadAllText(Local("Concrete")));
        Assert.Empty(Directory.GetFiles(Profile, "*.kor-new"));
    }

    [Fact]
    public void Auto_refresh_never_adds_a_set_the_person_has_not_added()
    {
        Profiled(("My Tools", "My Tools.btx"));
        Assert.Equal(0, BluebeamProfile.AutoRefresh(Shared, Profile, () => false));
        Assert.DoesNotContain(Directory.GetFiles(Profile), f => f.EndsWith(".btx", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Auto_refresh_leaves_a_copy_with_the_same_date()
    {
        ProfiledAll();
        Have("Steel", "mine", new DateTime(2026, 12, 16, 22, 0, 0, DateTimeKind.Utc));
        Assert.Equal(0, BluebeamProfile.AutoRefresh(Shared, Profile, () => false));
        Assert.Equal("mine", File.ReadAllText(Local("Steel")));
    }

    // Ian, 16 Dec about 22:45: "once the master gets republished we close and reopen bluebeam and it automatically updates? Right?"
    private int Poll(BluebeamCloseWatch watch, bool running)
        => BluebeamCloseWatch.OnPoll(watch, running, () => BluebeamProfile.AutoRefresh(Shared, Profile, () => running));

    [Fact]
    public void A_close_seen_while_a_round_is_busy_stays_due_until_a_round_starts()
    {
        ProfiledAll();
        Have("Concrete", "old", new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc));
        var watch = new BluebeamCloseWatch();
        Assert.Equal(0, BluebeamCloseWatch.OnPoll(watch, true, () => throw new InvalidOperationException("not while open")));
        Assert.Equal(0, BluebeamCloseWatch.OnPoll(watch, false, () => null));   // closed, but a 30-min round is copying: not started
        Assert.Equal("old", File.ReadAllText(Local("Concrete")));
        Assert.Equal(1, Poll(watch, running: false));                           // the next poll runs it
        Assert.Equal("office Concrete", File.ReadAllText(Local("Concrete")));

        Have("Concrete", "old again", new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc));
        Assert.Equal(0, BluebeamCloseWatch.OnPoll(watch, true, () => throw new InvalidOperationException("not while open")));
        Assert.Equal(0, BluebeamCloseWatch.OnPoll(watch, false, () => null));
        Assert.Equal(0, BluebeamCloseWatch.OnPoll(watch, true, () => throw new InvalidOperationException("reopened: dropped")));
        Assert.Equal(0, Poll(watch, running: true));
        Assert.Equal("old again", File.ReadAllText(Local("Concrete")));
    }

    [Fact]
    public void Closing_Bluebeam_after_a_newer_office_file_refreshes_at_once()
    {
        ProfiledAll();
        Have("Concrete", "old", new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc));
        var watch = new BluebeamCloseWatch();
        Assert.Equal(0, Poll(watch, running: true));
        Assert.Equal(0, Poll(watch, running: true));
        Assert.Equal("old", File.ReadAllText(Local("Concrete")));
        Assert.Equal(1, Poll(watch, running: false));   // the poll that sees it closed
        Assert.Equal("office Concrete", File.ReadAllText(Local("Concrete")));
        Assert.Equal(0, Poll(watch, running: false));   // closed and current: nothing more
    }

    [Fact]
    public void While_Bluebeam_stays_open_or_was_never_open_the_close_watch_does_nothing()
    {
        ProfiledAll();
        Have("Concrete", "old", new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc));
        var open = new BluebeamCloseWatch();
        for (var i = 0; i < 5; i++) Assert.Equal(0, Poll(open, running: true));
        var closed = new BluebeamCloseWatch();
        for (var i = 0; i < 3; i++) Assert.Equal(0, Poll(closed, running: false));   // no close seen: the start and 30-min rounds cover it
        Assert.Equal("old", File.ReadAllText(Local("Concrete")));
    }

    [Fact]
    public void Running_is_a_process_named_Revu_and_installed_is_RevuExe_with_a_profile()
    {
        Assert.Equal("Revu", BluebeamProfile.RevuProcessName);   // Revu.exe, the process the trial's windows belonged to on KOR-302N
        Assert.True(BluebeamProfile.IsRunning(name => name == "Revu" ? 1 : 0));
        Assert.False(BluebeamProfile.IsRunning(_ => 0));
        Assert.Null(BluebeamProfile.Find(Path.Combine(_root, "no-pf"), Path.Combine(_root, "no-ad")));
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
        Directory.CreateDirectory(Path.Combine(ad, "Bluebeam Software", "Revu", "2019"));   // both, as on KOR-302N: 21 is the newer
        var found = BluebeamProfile.Find(pf, ad);
        Assert.NotNull(found);
        Assert.Equal("21", found!.Version);
    }
}
