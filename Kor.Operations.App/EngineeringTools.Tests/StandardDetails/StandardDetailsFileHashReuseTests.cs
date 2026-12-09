#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Kor.Operations.StandardDetails;
using Xunit;

namespace Kor.Operations.EngineeringTools.Tests.StandardDetails;

/// <summary>
/// The publish's hash reuse (board row 9674, KorStandards db 205): StandardDetailsFileStore.Sha256OfFileUnlessUnchangedAsync
/// reads only a file's size and write time, and reuses the hash recorded beside them when both are equal.
/// COVERS, through a fake that counts content opens and stat calls: equal size and time reuse the recorded hash with zero
/// content reads; a different size, a different time (one 100 ns tick), no recorded stamp, or no recorded hash each read the
/// content and return its real hash; a file that changes while it is read gives no stamp; a missing file throws (the publisher
/// counts it as changed); a time read back from the database (Kind unspecified) equals the share's.
/// DOES NOT COVER: the SMB share itself (the fake stands in for it), or the publisher's wiring (MasterPublisherSheetBuildTests).
/// SAME-CLASS FAULT IT WOULD NOT CATCH: a file rewritten with other bytes but the same size and time - the reuse is by design blind
/// to it (StandardDetailsFileStore names it and why it is accepted).
/// </summary>
public sealed class StandardDetailsFileHashReuseTests
{
    private const string Path = @"\\share\MASTER.rvt";
    private static readonly DateTime Written = new DateTime(2026, 12, 8, 19, 41, 7, DateTimeKind.Utc).AddTicks(1234567);

    private sealed class CountingFiles : IStandardDetailsFiles
    {
        internal byte[] Content = Encoding.UTF8.GetBytes("the master as saved");
        internal FileStamp? StampNow;
        internal Action? DuringRead;
        internal int ContentReads;
        internal int Stats;

        public FileStamp? Stamp(string path) { Stats++; return StampNow; }

        public Stream OpenContent(string path)
        {
            ContentReads++;
            DuringRead?.Invoke();
            return new MemoryStream(Content, writable: false);
        }
    }

    private static string Sha(byte[] bytes) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));

    private static readonly string Recorded = new('F', 64); // deliberately NOT the content's hash: only a reuse can return it

    [Fact]
    public async Task Equal_size_and_write_time_reuse_the_recorded_hash_without_reading_the_content()
    {
        var files = new CountingFiles { StampNow = new FileStamp(19, Written) };

        var read = await StandardDetailsFileStore.Sha256OfFileUnlessUnchangedAsync(Path, Recorded, new FileStamp(19, Written), files);

        Assert.True(read.Reused);
        Assert.Equal(Recorded, read.Sha256);
        Assert.Equal(0, files.ContentReads);
        Assert.Equal(1, files.Stats); // one stat, no content
        Assert.Equal(new FileStamp(19, Written), read.Stamp);
    }

    [Theory]
    [InlineData("size")]
    [InlineData("write time one tick later")]
    [InlineData("no recorded stamp (NULL)")]
    [InlineData("no recorded hash (NULL)")]
    public async Task Any_difference_or_unknown_reads_the_content_and_returns_its_real_hash(string why)
    {
        var (recordedSha, recordedStamp) = why switch
        {
            "size" => (Recorded, (FileStamp?)new FileStamp(20, Written)),
            "write time one tick later" => (Recorded, new FileStamp(19, Written.AddTicks(1))),
            "no recorded stamp (NULL)" => (Recorded, null),
            _ => ((string?)null, new FileStamp(19, Written)),
        };
        var files = new CountingFiles { StampNow = new FileStamp(19, Written) };

        var read = await StandardDetailsFileStore.Sha256OfFileUnlessUnchangedAsync(Path, recordedSha, recordedStamp, files);

        Assert.False(read.Reused, why);
        Assert.Equal(1, files.ContentReads);
        Assert.Equal(Sha(files.Content), read.Sha256);
        Assert.Equal(new FileStamp(19, Written), read.Stamp);
    }

    [Fact]
    public async Task A_file_written_while_it_is_read_gives_no_stamp_so_its_hash_is_never_reused()
    {
        var files = new CountingFiles { StampNow = new FileStamp(19, Written) };
        files.DuringRead = () => files.StampNow = new FileStamp(19, Written.AddSeconds(1));

        var read = await StandardDetailsFileStore.Sha256OfFileUnlessUnchangedAsync(Path, null, null, files);

        Assert.Null(read.Stamp);
    }

    [Fact]
    public async Task A_missing_file_throws_an_io_exception_the_publisher_counts_as_changed()
    {
        var files = new CountingFiles { StampNow = null };

        await Assert.ThrowsAsync<FileNotFoundException>(() => StandardDetailsFileStore.Sha256OfFileUnlessUnchangedAsync(Path, Recorded, new FileStamp(19, Written), files));
        Assert.Equal(0, files.ContentReads);
    }

    [Fact]
    public void A_write_time_read_back_from_the_database_equals_the_shares()
    {
        var fromDb = DateTime.SpecifyKind(Written, DateTimeKind.Unspecified); // datetime2(7) through SqlDataReader.GetDateTime
        Assert.Equal(new FileStamp(19, Written), new FileStamp(19, fromDb));
        Assert.True(Equals((FileStamp?)new FileStamp(19, Written), (FileStamp?)new FileStamp(19, fromDb)));
    }
}
