using System;
using System.IO;
using System.Linq;
using Kor.Operations.StandardDetails;
using Xunit;

namespace Kor.Operations.EngineeringTools.Tests.StandardDetails;

/// <summary>
/// Covers local replacement preserving the old bytes, retaining five backups for this master only,
/// and first publish without a backup. Does not cover SMB, Revit, or an OS crash during replacement.
/// A same-class fault this would not catch: PublishAsync reporting a different backup path to the UI.
/// </summary>
public sealed class MasterPublisherArchiveTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "kor-master-archive-" + Guid.NewGuid().ToString("N"));

    public MasterPublisherArchiveTests() => Directory.CreateDirectory(_folder);

    [Fact]
    public void Replacement_archives_previous_bytes_and_keeps_newest_five_for_this_master()
    {
        var master = Path.Combine(_folder, "MASTER.rvt");
        var temp = Path.Combine(_folder, "temp.rvt");
        var archive = Path.Combine(_folder, "_archive");
        Directory.CreateDirectory(archive);
        for (var day = 1; day <= 7; day++)
        {
            File.WriteAllText(Path.Combine(archive, $"MASTER.200001{day:D2}-000000.rvt"), "older");
        }

        var unrelated = Path.Combine(archive, "OTHER.20000101-000000.rvt");
        File.WriteAllText(unrelated, "other master");
        File.WriteAllText(master, "last good master");
        File.WriteAllText(temp, "new master");

        var backup = MasterPublisher.ReplaceMaster(temp, master);
        // F26: the replace prunes nothing (its backup is what a failed commit restores); the publish prunes after the record.
        Assert.Equal(8, Directory.GetFiles(archive, "MASTER.*.rvt").Length);
        MasterPublisher.PruneMasterBackups(archive, "MASTER", keep: backup!);

        Assert.NotNull(backup);
        Assert.Equal("last good master", File.ReadAllText(backup));
        Assert.Equal("new master", File.ReadAllText(master));
        Assert.False(File.Exists(temp));
        var expected = Enumerable.Range(4, 4).Select(day => $"MASTER.200001{day:D2}-000000.rvt")
            .Append(Path.GetFileName(backup)).OrderBy(name => name).ToArray();
        Assert.Equal(expected, Directory.GetFiles(archive, "MASTER.*.rvt").Select(Path.GetFileName).OrderBy(name => name).ToArray());
        Assert.Equal("other master", File.ReadAllText(unrelated));
    }

    /// <summary>F26: five later-named backups (a clock put right) never cost the backup the publish just made.</summary>
    [Fact]
    public void The_prune_keeps_the_named_backup_even_when_five_later_named_ones_exist()
    {
        var archive = Path.Combine(_folder, "_archive");
        Directory.CreateDirectory(archive);
        for (var day = 1; day <= 5; day++) File.WriteAllText(Path.Combine(archive, $"MASTER.209901{day:D2}-000000.rvt"), "later");
        var mine = Path.Combine(archive, "MASTER.20261218-120000.rvt");
        File.WriteAllText(mine, "the backup a failed commit restores");

        MasterPublisher.PruneMasterBackups(archive, "MASTER", keep: mine);

        Assert.True(File.Exists(mine));
        Assert.Equal(5, Directory.GetFiles(archive, "MASTER.*.rvt").Length);
        Assert.False(File.Exists(Path.Combine(archive, "MASTER.20990101-000000.rvt"))); // the oldest of the others goes
    }

    /// <summary>F25: an "unrecorded" lock holds the next publish until a later build is recorded; other phases do not.</summary>
    [Fact]
    public void An_unrecorded_lock_holds_the_next_publish_until_a_later_build_is_recorded()
    {
        var master = Path.Combine(_folder, "MASTER.rvt");
        using (var held = MasterPublisher.AcquirePublishLock(master, out _))
            MasterPublisher.WritePublishLock(held, MasterPublisher.Unrecorded, "candidate.rvt", "backup.rvt", unrecordedAfterBuild: 9);
        byte[] previous;
        using (MasterPublisher.AcquirePublishLock(master, out previous)) { } // Add detail, Open PDF and Save layout are not stopped

        static OfficeBuild Build(int id) => new(id, "publish", "MASTER.rvt", "t", DateTimeOffset.UtcNow, Array.Empty<OfficeBuildPlacement>());
        var error = Assert.Throws<InvalidOperationException>(() => MasterPublisher.RequireRecordedSinceLastPublish(previous, Build(9)));
        Assert.Contains("Use Save layout", error.Message);
        MasterPublisher.RequireRecordedSinceLastPublish(previous, Build(10));
        MasterPublisher.RequireRecordedSinceLastPublish("{\"phase\":\"complete\"}"u8.ToArray(), Build(1));
        MasterPublisher.RequireRecordedSinceLastPublish(Array.Empty<byte>(), Build(1));
    }

    [Fact]
    public void Interrupted_commit_preserves_recovery_record_and_refuses_another_publish()
    {
        var master = Path.Combine(_folder, "MASTER.rvt");
        using (var held = MasterPublisher.AcquirePublishLock(master, out _))
            MasterPublisher.WritePublishLock(held, "committing", "candidate.rvt", "last-good.rvt");
        var before = File.ReadAllText(master + ".publish.lock");

        var error = Assert.Throws<InvalidOperationException>(() => MasterPublisher.AcquirePublishLock(master, out _));

        Assert.Contains("previous publish stopped", error.Message);
        Assert.Equal(before, File.ReadAllText(master + ".publish.lock"));
    }

    [Fact]
    public void Failed_publication_restores_previous_master_and_preserves_both_copies()
    {
        var master = Path.Combine(_folder, "MASTER.rvt");
        var temp = Path.Combine(_folder, "temp.rvt");
        File.WriteAllText(master, "last good master");
        File.WriteAllText(temp, "candidate");
        var backup = MasterPublisher.ReplaceMaster(temp, master);

        MasterPublisher.RestoreMaster(master, backup);

        Assert.Equal("last good master", File.ReadAllText(master));
        Assert.Equal("last good master", File.ReadAllText(backup!));
        Assert.Equal("candidate", File.ReadAllText(Assert.Single(Directory.GetFiles(_folder, "*.failed.*.rvt"))));
    }

    [Fact]
    public void First_publish_moves_the_file_without_an_archive()
    {
        var master = Path.Combine(_folder, "MASTER.rvt");
        var temp = Path.Combine(_folder, "temp.rvt");
        File.WriteAllText(temp, "first master");

        Assert.Null(MasterPublisher.ReplaceMaster(temp, master));

        Assert.Equal("first master", File.ReadAllText(master));
        Assert.False(Directory.Exists(Path.Combine(_folder, "_archive")));
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);
}
