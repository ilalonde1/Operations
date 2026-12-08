#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Xml.Linq;
using Kor.Operations.StandardDetails;
using Microsoft.Data.SqlClient;
using Xunit;

namespace Kor.Operations.EngineeringTools.Tests.StandardDetails;

/// <summary>
/// Publish's artwork write (KorStandardsPromoterRepository.CommitPublishedDrawingsAsync) through the REAL
/// detail.SetRenderedImage / detail.SetRenderedPdf on live KorStandards - never LocalDB or a stand-in database (office rule;
/// review 4873/4874 replaced the LocalDB stand-in this file held). Every test runs inside ONE transaction that is always rolled
/// back, and writes only throwaway keys 'zz-test-art-...': the procedures upsert by (EntityKind, EntityKey) with no link to
/// detail.Detail (db 182), so no real detail's art can be touched. Skipped unless KOR_PUBLISHART_LIVE=1.
///
/// COVERS: the real procedures accept what the method sends and SetRenderedPdf reports the PDF stored; a failing second drawing
/// (an empty image, refused by the procedure) and a failing MASTER replacement both surface and never call the restore; nothing
/// survives (RenderedImage row count and throwaway keys checked after, as standards_reader).
/// DOES NOT COVER: the method's OWN commit and rollback (that path cannot run on live data without committing); the MASTER file
/// swap; the governance log rows (not readable as standards_reader).
/// A same-class fault it would NOT catch: a commit-time failure in the method's own transaction, which only a real publish meets.
/// </summary>
public sealed class PublishedArtworkTransactionTests
{
    private readonly string _key = "zz-test-art-" + Guid.NewGuid().ToString("N")[..8];

    [LiveArtFact]
    public async Task Real_procedures_store_both_drawings_and_the_master_swap_runs_last()
    {
        var before = await CountAsync();
        var replaced = false;
        await InRolledBackTransactionAsync(async (repo, cn, tx) =>
        {
            var backup = await repo.CommitPublishedDrawingsAsync(new[] { Art("A", 10), Art("B", 11) }, "row-9666-test", "row-9666-test",
                "live rolled-back test", () => { replaced = true; return "backup"; }, _ => throw new Exception("No restore expected"), cn, tx);
            Assert.Equal("backup", backup);
        });
        Assert.True(replaced);
        Assert.Equal(before, await CountAsync());
    }

    [LiveArtFact]
    public async Task A_refused_second_drawing_stops_before_the_master_swap()
    {
        var before = await CountAsync();
        var replaced = false;
        await InRolledBackTransactionAsync(async (repo, cn, tx) =>
        {
            var refused = await Assert.ThrowsAsync<SqlException>(() => repo.CommitPublishedDrawingsAsync(
                new[] { Art("A", 10), new PublishedDrawingCapture(_key + "-B", new byte[] { 1 }, Array.Empty<byte>(), 20, 10) },
                "row-9666-test", "row-9666-test", "live rolled-back test",
                () => { replaced = true; return "backup"; }, _ => throw new Exception("No restore expected"), cn, tx));
            Assert.Contains("image is empty", refused.Message);
        });
        Assert.False(replaced);
        Assert.Equal(before, await CountAsync());
    }

    [LiveArtFact]
    public async Task A_failed_master_swap_surfaces_and_restores_nothing()
    {
        var before = await CountAsync();
        await InRolledBackTransactionAsync(async (repo, cn, tx) =>
            await Assert.ThrowsAsync<IOException>(() => repo.CommitPublishedDrawingsAsync(new[] { Art("A", 10), Art("B", 11) },
                "row-9666-test", "row-9666-test", "live rolled-back test",
                () => throw new IOException("Destination locked"), _ => throw new Exception("No restore expected"), cn, tx)));
        Assert.Equal(before, await CountAsync());
    }

    private PublishedDrawingCapture Art(string suffix, byte value) => new(_key + "-" + suffix, new[] { value }, new[] { value }, 20, 10);

    private static async Task InRolledBackTransactionAsync(Func<KorStandardsPromoterRepository, SqlConnection, SqlTransaction, Task> body)
    {
        var connection = Conn("KorStandardsPromoterDb");
        await using var cn = new SqlConnection(connection);
        await cn.OpenAsync();
        await using var tx = (SqlTransaction)await cn.BeginTransactionAsync();
        try
        {
            await body(new KorStandardsPromoterRepository(connection), cn, tx);
        }
        finally
        {
            await tx.RollbackAsync();
        }
    }

    /// <summary>(all RenderedImage rows, throwaway test rows) as standards_reader: both must be as they were.</summary>
    private static async Task<(int All, int Test)> CountAsync()
    {
        await using var cn = new SqlConnection(Conn("KorStandardsDb"));
        await cn.OpenAsync();
        await using var cmd = new SqlCommand(
            "SELECT COUNT(*), SUM(CASE WHEN EntityKey LIKE N'zz-test-art-%' THEN 1 ELSE 0 END) FROM detail.RenderedImage", cn);
        await using var r = await cmd.ExecuteReaderAsync();
        await r.ReadAsync();
        return (r.GetInt32(0), r.IsDBNull(1) ? 0 : r.GetInt32(1));
    }

    private static string Conn(string name)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Kor.Operations.App.csproj"))) dir = dir.Parent;
        Assert.True(dir is not null, "Could not locate Kor.Operations.App.csproj from the test output directory.");
        return XDocument.Load(Path.Combine(dir!.FullName, "App.config")).Descendants("connectionStrings").Elements("add")
            .First(x => (string?)x.Attribute("name") == name).Attribute("connectionString")!.Value;
    }

    private sealed class LiveArtFactAttribute : FactAttribute
    {
        public LiveArtFactAttribute()
        {
            if (Environment.GetEnvironmentVariable("KOR_PUBLISHART_LIVE") != "1")
                Skip = "Writes throwaway art keys to live KorStandards inside a transaction that is always rolled back; set KOR_PUBLISHART_LIVE=1 to run.";
        }
    }
}
