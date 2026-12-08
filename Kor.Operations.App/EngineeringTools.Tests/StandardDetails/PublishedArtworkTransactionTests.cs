using System;
using System.IO;
using System.Threading.Tasks;
using Kor.Operations.StandardDetails;
using Microsoft.Data.SqlClient;
using Xunit;

namespace Kor.Operations.EngineeringTools.Tests.StandardDetails;

// A new, uniquely named LocalDB database only. Never opens the office catalogue or the older test database.
public sealed class PublishedArtworkTransactionTests : IAsyncLifetime
{
    private readonly string _name = "KorPublish_" + Guid.NewGuid().ToString("N");
    private const string Server = "Server=(localdb)\\MSSQLLocalDB;Integrated Security=true;TrustServerCertificate=true;";
    private string Connection => Server + "Database=" + _name;
    private bool _created;

    public async Task InitializeAsync()
    {
        await ExecuteAsync(Server + "Database=master", $"CREATE DATABASE [{_name}]");
        _created = true;
        await ExecuteAsync(Connection, "CREATE SCHEMA detail");
        await ExecuteAsync(Connection, "CREATE TABLE detail.RenderedImage (EntityKey nvarchar(410) PRIMARY KEY, Png varbinary(max), Pdf varbinary(max), Width int, Height int, Source nvarchar(64)); INSERT detail.RenderedImage VALUES ('A',0x01,0x02,1,1,'old'),('B',0x03,0x04,1,1,'old');");
        await ExecuteAsync(Connection, @"CREATE PROCEDURE detail.SetRenderedImage
            @EntityKind nvarchar(16), @EntityKey nvarchar(410), @Png varbinary(max), @Width int, @Height int,
            @Source nvarchar(64), @ChangedBy nvarchar(150), @Basis nvarchar(1000) AS
            UPDATE detail.RenderedImage SET Png=@Png,Width=@Width,Height=@Height,Source=@Source WHERE EntityKey=@EntityKey;");
        await ExecuteAsync(Connection, @"CREATE PROCEDURE detail.SetRenderedPdf
            @EntityKind nvarchar(16), @EntityKey nvarchar(410), @Pdf varbinary(max), @ChangedBy nvarchar(150), @Basis nvarchar(1000) AS
            IF @Pdf=0xFF THROW 50000,'Deliberate second-artwork failure',1;
            UPDATE detail.RenderedImage SET Pdf=@Pdf WHERE EntityKey=@EntityKey;
            RETURN @@ROWCOUNT;");
    }

    [Fact]
    public async Task Failure_on_second_drawing_rolls_back_first_drawing_and_never_replaces_master()
    {
        var replaced = false;
        await Assert.ThrowsAsync<SqlException>(() => new KorStandardsPromoterRepository(Connection).CommitPublishedDrawingsAsync(
            new[] { Art("A", 10), Art("B", 255) }, "new", "test", "verification",
            () => { replaced = true; return "backup"; }, _ => throw new Exception("No replacement should need restoring")));
        Assert.False(replaced);
        Assert.Equal("1/2/old;3/4/old", await StateAsync());
    }

    [Fact]
    public async Task File_replacement_failure_rolls_back_all_artwork()
    {
        await Assert.ThrowsAsync<IOException>(() => new KorStandardsPromoterRepository(Connection).CommitPublishedDrawingsAsync(
            new[] { Art("A", 10), Art("B", 11) }, "new", "test", "verification",
            () => throw new IOException("Destination locked"), _ => throw new Exception("No replacement should need restoring")));
        Assert.Equal("1/2/old;3/4/old", await StateAsync());
    }

    [Fact]
    public async Task Successful_replacement_commits_matching_previews_and_pdfs()
    {
        var backup = await new KorStandardsPromoterRepository(Connection).CommitPublishedDrawingsAsync(
            new[] { Art("A", 10), Art("B", 11) }, "new", "test", "verification", () => "backup", _ => throw new Exception("Unexpected restore"));
        Assert.Equal("backup", backup);
        Assert.Equal("10/10/new;11/11/new", await StateAsync());
    }

    private static PublishedDrawingCapture Art(string number, byte value) => new(number, new[] { value }, new[] { value }, 20, 10);

    private async Task<string> StateAsync()
    {
        await using var cn = new SqlConnection(Connection);
        await cn.OpenAsync();
        await using var cmd = new SqlCommand("SELECT STRING_AGG(CONCAT(CONVERT(int,Png),'/',CONVERT(int,Pdf),'/',Source),';') WITHIN GROUP (ORDER BY EntityKey) FROM detail.RenderedImage", cn);
        return (string)(await cmd.ExecuteScalarAsync())!;
    }

    private static async Task ExecuteAsync(string connection, string sql)
    {
        await using var cn = new SqlConnection(connection);
        await cn.OpenAsync();
        await using var cmd = new SqlCommand(sql, cn);
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task DisposeAsync()
    {
        if (!_created) return;
        SqlConnection.ClearAllPools();
        await ExecuteAsync(Server + "Database=master", $"ALTER DATABASE [{_name}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{_name}]");
    }
}
