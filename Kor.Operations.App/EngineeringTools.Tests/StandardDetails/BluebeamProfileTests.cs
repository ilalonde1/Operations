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
/// office file's time, so it then reads Current; a refresh while Bluebeam runs throws and copies nothing; the Revu.exe arguments; the close
/// watch; AddMissing: only while closed (also just before the swap), the entries in the shipped form with every other character kept, the
/// backup and its pruning to three, the undo byte for byte on a bad read-back or a write that throws, the profile Bluebeam saved last.
/// DOES NOT COVER: what Bluebeam does with the result (proved by hand on KOR-302N, 17 Dec 00:36, on this code's own output); the
/// timers and busy guard in BluebeamAutoRefresh; the window's buttons. The live test passes doing nothing without its %TEMP% inputs.
/// F12: compare and write read the one active profile (the newest .bpx), so a set listed only in an older, inactive profile is added.
/// A same-class fault it would NOT catch: Bluebeam's active profile is not the newest .bpx (a profile touched by another program after
/// Bluebeam closed) - both compare and write then use that file.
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

    /// <summary>The proof file for KOR-302N: AddMissing run on a fresh copy of a real profile (%TEMP%\kor-bluebeam-live\app-profile-in\Revu.bpx,
    /// copied from KOR-302N) in %TEMP%\kor-bluebeam-live\app-profile, emptied first, with the real sets (%TEMP%\kor-bluebeam-live\sets).
    /// Passes doing nothing when they are not there.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void Live_AddMissing_on_a_copy_of_a_real_profile()
    {
        var live = Path.Combine(Path.GetTempPath(), "kor-bluebeam-live");
        var input = Path.Combine(live, "app-profile-in", "Revu.bpx");
        var profile = Path.Combine(live, "app-profile");
        if (!File.Exists(input) || !Directory.Exists(Path.Combine(live, "sets"))) return;
        if (Directory.Exists(profile)) Directory.Delete(profile, recursive: true);
        Directory.CreateDirectory(profile);
        File.Copy(input, Path.Combine(profile, "Revu.bpx"));
        var added = BluebeamProfile.AddMissing(Path.Combine(live, "sets"), profile, () => false, DateTime.UtcNow);
        Assert.True(added.Failure is null, added.Failure);
        Assert.Equal(BluebeamToolSets.Disciplines, added.Added);
    }

    // ---- adding the sets with no click (Ian, 17 Dec about 00:14: "I want you to automatically push them to bluebeam") ----

    private static readonly DateTime Now = new(2026, 12, 17, 0, 30, 0, DateTimeKind.Utc);
    private string Bpx => Path.Combine(Profile, "Revu.bpx");

    private static string WithoutKorEntries(string bpx)
        => System.Text.RegularExpressions.Regex.Replace(bpx, "    <ToolSet Index=\"\\d+\">\r\n(      <[^\r\n]*\r\n)*?      <Title>KOR Standard Details - [^<]+</Title>\r\n(      <[^\r\n]*\r\n)*?    </ToolSet>\r\n", "");

    [Fact]
    public void Missing_sets_are_listed_in_the_profile_with_Bluebeam_closed_after_a_backup_and_nothing_else_changes()
    {
        Profiled(("My Tools", "My Tools.btx"), ("KOR Standard Details - Steel", "KOR Standard Details - Steel.btx"));
        Have("Steel", "office Steel", new DateTime(2026, 12, 16, 22, 0, 0, DateTimeKind.Utc));
        var before = File.ReadAllText(Bpx);

        var added = BluebeamProfile.AddMissing(Shared, Profile, () => false, Now);

        Assert.Null(added.Failure);
        Assert.Equal(new[] { "Concrete", "General", "Wood Frame" }, added.Added);
        Assert.All(BluebeamProfile.Compare(Shared, Profile), s => Assert.NotEqual(BluebeamSetState.NotAdded, s.State));
        var after = File.ReadAllText(Bpx);
        Assert.Contains("    <ToolSet Index=\"2\">\r\n      <Hidden>False</Hidden>\r\n      <Path>KOR Standard Details - Concrete.btx</Path>\r\n      <Title>KOR Standard Details - Concrete</Title>\r\n      <Collapsed>False</Collapsed>\r\n      <ViewSymbol>True</ViewSymbol>\r\n    </ToolSet>\r\n", after);
        Assert.Contains("<ToolSet Index=\"4\">", after);
        Assert.Equal(before, WithoutKorEntries(after));                                  // every other character as it was
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, File.ReadAllBytes(Bpx).Take(3));   // UTF-8 with BOM, as Bluebeam writes it
        Assert.Equal("office Concrete", File.ReadAllText(Local("Concrete")));
        Assert.Equal(File.GetLastWriteTimeUtc(Path.Combine(Shared, BluebeamToolSets.FileName("Concrete"))), File.GetLastWriteTimeUtc(Local("Concrete")));
        var backup = Assert.Single(Directory.GetFiles(Profile, "Revu.bpx.kor-backup-*"));
        Assert.EndsWith("Revu.bpx.kor-backup-20261217-003000", backup);
        Assert.Equal(before, File.ReadAllText(backup));
        Assert.Empty(Directory.GetFiles(Profile, "*.kor-new"));
    }

    [Fact]
    public void Nothing_is_added_while_Bluebeam_is_open_or_if_it_opens_just_before_the_swap()
    {
        Profiled(("My Tools", "My Tools.btx"));
        var before = File.ReadAllBytes(Bpx);
        Assert.Empty(BluebeamProfile.AddMissing(Shared, Profile, () => true, Now).Added);
        var calls = 0;
        Assert.Empty(BluebeamProfile.AddMissing(Shared, Profile, () => ++calls > 1, Now).Added);
        Assert.Equal(before, File.ReadAllBytes(Bpx));
        Assert.DoesNotContain(Directory.GetFiles(Profile), f => Path.GetFileName(f).StartsWith("KOR Standard Details", StringComparison.Ordinal));
    }

    [Fact]
    public void A_profile_that_does_not_read_back_is_put_back_byte_for_byte()
    {
        Profiled(("My Tools", "My Tools.btx"));
        var before = File.ReadAllBytes(Bpx);
        var added = BluebeamProfile.AddMissing(Shared, Profile, () => false, Now, afterWrite: bpx => File.WriteAllText(bpx, "<RevuProfile Version=\"1\" />"));
        Assert.NotNull(added.Failure);
        Assert.Empty(added.Added);
        Assert.Equal(before, File.ReadAllBytes(Bpx));
        Assert.DoesNotContain(Directory.GetFiles(Profile), f => Path.GetFileName(f).StartsWith("KOR Standard Details", StringComparison.Ordinal));
    }

    // ---------------------------------------------------------------- audit 18 Dec F12: the person's own KOR-named file

    /// <summary>F12: a KOR-named set file no profile lists (the person's own, perhaps customised) is backed up before the office's
    /// goes in, and the backup kept.</summary>
    [Fact]
    public void An_unlisted_kor_named_file_already_there_is_backed_up_before_it_is_replaced()
    {
        Profiled(("My Tools", "My Tools.btx"));
        File.WriteAllText(Local("Concrete"), "my customised Concrete");

        var added = BluebeamProfile.AddMissing(Shared, Profile, () => false, Now);

        Assert.Null(added.Failure);
        Assert.Equal("office Concrete", File.ReadAllText(Local("Concrete")));
        Assert.Equal("my customised Concrete", File.ReadAllText(Local("Concrete") + ".kor-backup-20261217-003000"));
    }

    /// <summary>F12: a rollback puts the person's own file back as it was; it is not deleted with the files this call added.</summary>
    [Fact]
    public void A_rollback_puts_the_persons_own_file_back_and_removes_only_what_it_added()
    {
        Profiled(("My Tools", "My Tools.btx"));
        File.WriteAllText(Local("Concrete"), "my customised Concrete");

        var added = BluebeamProfile.AddMissing(Shared, Profile, () => false, Now, afterWrite: _ => throw new IOException("disk full"));

        Assert.Contains("disk full", added.Failure);
        Assert.Equal("my customised Concrete", File.ReadAllText(Local("Concrete")));
        Assert.False(File.Exists(Local("Steel")));
    }

    /// <summary>F12: a move that fails part way: what was moved in is taken out, and the file the loop never reached - the person's,
    /// read-only here so the move over it fails - is left exactly as it was.</summary>
    [Fact]
    public void A_move_that_fails_part_way_leaves_the_file_it_never_reached()
    {
        Profiled(("My Tools", "My Tools.btx"));
        var order = BluebeamProfile.Compare(Shared, Profile).Select(s => s.Discipline).ToList();
        var second = order[1];
        File.WriteAllText(Local(second), "my own " + second);
        File.SetAttributes(Local(second), FileAttributes.ReadOnly);
        try
        {
            var added = BluebeamProfile.AddMissing(Shared, Profile, () => false, Now);

            Assert.NotNull(added.Failure);
            Assert.Equal("my own " + second, File.ReadAllText(Local(second)));
            Assert.False(File.Exists(Local(order[0])));
        }
        finally
        {
            foreach (var file in Directory.GetFiles(Profile)) File.SetAttributes(file, FileAttributes.Normal); // its backup copies the flag
        }
    }

    [Fact]
    public void A_write_that_fails_part_way_is_put_back_too()
    {
        Profiled(("My Tools", "My Tools.btx"));
        var before = File.ReadAllBytes(Bpx);
        var added = BluebeamProfile.AddMissing(Shared, Profile, () => false, Now, afterWrite: _ => throw new IOException("disk full"));
        Assert.Contains("disk full", added.Failure);
        Assert.Equal(before, File.ReadAllBytes(Bpx));
        Assert.DoesNotContain(Directory.GetFiles(Profile), f => Path.GetFileName(f).StartsWith("KOR Standard Details", StringComparison.Ordinal));
    }

    [Fact]
    public void Only_the_newest_three_backups_are_kept()
    {
        Profiled(("My Tools", "My Tools.btx"));
        foreach (var stamp in new[] { "20261201-000000", "20261202-000000", "20261203-000000", "20261204-000000" })
            File.WriteAllText(Bpx + ".kor-backup-" + stamp, stamp);
        Assert.Equal(4, BluebeamProfile.AddMissing(Shared, Profile, () => false, Now).Added.Count);
        Assert.Equal(new[] { "20261203-000000", "20261204-000000", "20261217-003000" },
            Directory.GetFiles(Profile, "Revu.bpx.kor-backup-*").Select(f => f[^15..]).OrderBy(x => x, StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public void Nothing_to_add_writes_nothing_and_backs_up_nothing()
    {
        ProfiledAll();
        foreach (var d in BluebeamToolSets.Disciplines) Have(d, "x", new DateTime(2026, 12, 16, 22, 0, 0, DateTimeKind.Utc));
        var before = File.ReadAllBytes(Bpx);
        Assert.Empty(BluebeamProfile.AddMissing(Shared, Profile, () => false, Now).Added);
        Assert.Equal(before, File.ReadAllBytes(Bpx));
        Assert.Empty(Directory.GetFiles(Profile, "*.kor-backup-*"));
    }

    [Fact]
    public void A_set_listed_without_its_file_gets_the_file_and_no_second_entry()
    {
        ProfiledAll();
        foreach (var d in new[] { "Steel", "General", "Wood Frame" }) Have(d, "x", new DateTime(2026, 12, 16, 22, 0, 0, DateTimeKind.Utc));
        var added = BluebeamProfile.AddMissing(Shared, Profile, () => false, Now);
        Assert.Equal(new[] { "Concrete" }, added.Added);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(Bpx), "<Title>KOR Standard Details - Concrete</Title>"));
        Assert.Equal("office Concrete", File.ReadAllText(Local("Concrete")));
    }

    /// <summary>F12 (O-A leftover, 18 Dec): compare and write read the same profile. Sets listed only in an older, inactive profile are not
    /// added in the one Bluebeam uses, so they are added there; the inactive profile is left byte for byte.</summary>
    [Fact]
    public void A_set_listed_only_in_an_older_inactive_profile_is_added_to_the_active_one()
    {
        ProfiledAll();
        var inactive = Path.Combine(Profile, "Revu Old.bpx");
        File.Move(Bpx, inactive);
        File.SetLastWriteTimeUtc(inactive, new DateTime(2025, 6, 12, 0, 0, 0, DateTimeKind.Utc));
        foreach (var d in BluebeamToolSets.Disciplines) Have(d, "office " + d, new DateTime(2026, 12, 16, 22, 0, 0, DateTimeKind.Utc));
        Profiled(("My Tools", "My Tools.btx"));
        File.SetLastWriteTimeUtc(Bpx, new DateTime(2026, 12, 16, 23, 2, 0, DateTimeKind.Utc));
        var inactiveBefore = File.ReadAllBytes(inactive);

        Assert.All(BluebeamProfile.Compare(Shared, Profile), s => Assert.Equal(BluebeamSetState.NotAdded, s.State));
        var added = BluebeamProfile.AddMissing(Shared, Profile, () => false, Now);

        Assert.Null(added.Failure);
        Assert.Equal(4, added.Added.Count);
        Assert.All(BluebeamToolSets.Disciplines, d => Assert.Contains($"<Title>{BluebeamToolSets.SetTitle(d)}</Title>", File.ReadAllText(Bpx)));
        Assert.Equal(inactiveBefore, File.ReadAllBytes(inactive));
    }

    [Fact]
    public void The_sets_go_into_the_profile_Bluebeam_saved_last()
    {
        Profiled(("My Tools", "My Tools.btx"));
        var other = Path.Combine(Profile, "Revu Advanced.bpx");
        File.Copy(Bpx, other);
        File.SetLastWriteTimeUtc(other, new DateTime(2025, 6, 12, 0, 0, 0, DateTimeKind.Utc));
        File.SetLastWriteTimeUtc(Bpx, new DateTime(2026, 12, 16, 23, 2, 0, DateTimeKind.Utc));
        var otherBefore = File.ReadAllBytes(other);
        Assert.Equal(4, BluebeamProfile.AddMissing(Shared, Profile, () => false, Now).Added.Count);
        Assert.Contains("KOR Standard Details - Steel", File.ReadAllText(Bpx));
        Assert.Equal(otherBefore, File.ReadAllBytes(other));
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
