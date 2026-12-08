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
/// The recorded office build on LIVE KorStandards (db 201): what Publish to Master's drift check reads and what it records.
/// Never LocalDB or a stand-in database. Skipped unless KOR_OFFICEBUILD_LIVE=1.
///
/// COVERS: KorStandardsReadRepository.LoadLastOfficeBuildAsync reads the MASTER's newest build through the app's reader login
/// (read-only) - an id, a kind, the document it was asked for, every placement with a positive size and no view twice on a
/// sheet; an unknown document reads as null (so the publish stops, never skips the check); and
/// KorStandardsPromoterRepository.RecordOfficeBuildAsync through the REAL detail.RecordOfficeBuild as the promoter login,
/// inside ONE transaction that is always rolled back, on a throwaway document 'zz-test-9670-...': the build reads back
/// through vw_LastOfficeBuild with the values sent (2-place rounding, null titles kept null), and the procedure's own
/// refusal of a view listed twice comes back as the message.
/// DOES NOT COVER: the publisher calling these (MasterPublisherSheetBuildTests, offline); the record's own commit (the
/// rolled-back transaction is the caller's); the governance log row (not readable as standards_reader).
/// A same-class fault it would NOT catch: a build recorded under a document name that differs from the MASTER's file name only
/// by case or path - the view filters by exact name, and this test asks with the name it wrote.
/// </summary>
public sealed class OfficeBuildLiveTests
{
    private const string Master = "KOR-Standard-Details-R24.rvt";

    [LiveOfficeBuildFact]
    public async Task The_masters_last_build_reads_whole_and_an_unknown_document_reads_as_none()
    {
        var reader = new KorStandardsReadRepository(Conn("KorStandardsDb"));

        var build = await reader.LoadLastOfficeBuildAsync(Master);

        Assert.NotNull(build);
        Assert.True(build!.Id >= 1);
        Assert.Contains(build.Kind, new[] { "baseline", "publish", "save-layout" });
        Assert.Equal(Master, build.Document);
        Assert.NotEmpty(build.Placements);
        Assert.All(build.Placements, p => Assert.True(p.WidthMm > 0 && p.HeightMm > 0 && p.ViewId > 0 && p.Sheet.Length > 0));
        Assert.Equal(build.Placements.Count, build.Placements.Select(p => (p.Sheet, p.ViewId)).Distinct().Count());
        Assert.Null(await reader.LoadLastOfficeBuildAsync("zz-no-such-master-" + Guid.NewGuid().ToString("N") + ".rvt"));
    }

    /// <summary>Row 9671: SaveOfficeLayoutAsync owning its transaction - a sheet the database refuses (here a set id that does not
    /// exist) rolls the whole save back and comes back as the database's message; no 'save-layout' build is recorded. Safe on the
    /// live database: the refusal comes before any write. Does not provoke the no-confirmation-row path (no real procedure
    /// returns no row); that path shares this catch and rollback.</summary>
    [LiveOfficeBuildFact]
    public async Task Save_layout_refused_by_the_database_rolls_back_and_records_no_build()
    {
        var reader = new KorStandardsReadRepository(Conn("KorStandardsDb"));
        var promoter = new KorStandardsPromoterRepository(Conn("KorStandardsPromoterDb"));
        var before = await reader.LoadLastOfficeBuildAsync(Master);
        var sheet = new OfficeLayoutSheetSave(-9671, new ProjectSheetSave(null, "zz row 9671 test", "ZZ9671", 1066.8, 762,
            new[] { new ProjectPlacementPayload("KOR-D-01430", 10, 20, 100, 80, null, null, null, null, null, null, null) }), 1);

        var saved = await promoter.SaveOfficeLayoutAsync(new[] { sheet }, Master,
            new[] { new OfficeBuildPlacement("ZZ9671", 1, 10, 20, 100, 80, null, null, null) }, "row-9671 live test", "row-9671-test");

        Assert.False(saved.Ok);
        Assert.Null(saved.BuildId);
        Assert.False(string.IsNullOrWhiteSpace(saved.Message));
        var after = await reader.LoadLastOfficeBuildAsync(Master);
        Assert.Equal(before?.Id, after?.Id);
    }

    [LiveOfficeBuildFact]
    public async Task A_publish_build_records_and_reads_back_inside_a_rolled_back_transaction()
    {
        var document = "zz-test-9670-" + Guid.NewGuid().ToString("N")[..8] + ".rvt";
        var promoter = new KorStandardsPromoterRepository(Conn("KorStandardsPromoterDb"));
        var placements = new[]
        {
            new OfficeBuildPlacement("D1.01", 101, 10.004, 20.005, 100, 80, 1, -2, 50),
            new OfficeBuildPlacement("D1.01", 102, 120, 20, 90, 60, null, null, null),
        };

        await using (var cn = new SqlConnection(Conn("KorStandardsPromoterDb")))
        {
            await cn.OpenAsync();
            await using var tx = (SqlTransaction)await cn.BeginTransactionAsync();
            try
            {
                var recorded = await promoter.RecordOfficeBuildAsync("publish", document, placements, "row-9670 live test", "row-9670-test", cn, tx);
                Assert.True(recorded.Ok, recorded.Message);

                await using var read = new SqlCommand(
                    "SELECT OfficeBuildId, Kind, ViewElementId, LeftMm, TopMm, LabelOffsetXmm, LabelLineMm FROM detail.vw_LastOfficeBuild WHERE Document = @d ORDER BY ViewElementId", cn, tx);
                read.Parameters.AddWithValue("@d", document);
                await using (var r = await read.ExecuteReaderAsync())
                {
                    Assert.True(await r.ReadAsync());
                    Assert.Equal(recorded.BuildId, r.GetInt32(0));
                    Assert.Equal("publish", r.GetString(1));
                    Assert.Equal(101, r.GetInt64(2));
                    Assert.Equal(10.00m, r.GetDecimal(3));
                    Assert.Equal(20.01m, r.GetDecimal(4));
                    Assert.Equal(1.00m, r.GetDecimal(5));
                    Assert.True(await r.ReadAsync());
                    Assert.Equal(102, r.GetInt64(2));
                    Assert.True(r.IsDBNull(5));
                    Assert.True(r.IsDBNull(6));
                    Assert.False(await r.ReadAsync());
                }

                var twice = await promoter.RecordOfficeBuildAsync("publish", document, new[] { placements[0], placements[0] }, null, "row-9670-test", cn, tx);
                Assert.False(twice.Ok);
                Assert.Contains("listed twice", twice.Message);
            }
            finally
            {
                await tx.RollbackAsync();
            }
        }

        Assert.Null(await new KorStandardsReadRepository(Conn("KorStandardsDb")).LoadLastOfficeBuildAsync(document)); // nothing survived
    }

    private static string Conn(string name)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Kor.Operations.App.csproj"))) dir = dir.Parent;
        Assert.True(dir is not null, "Could not locate Kor.Operations.App.csproj from the test output directory.");
        return XDocument.Load(Path.Combine(dir!.FullName, "App.config")).Descendants("connectionStrings").Elements("add")
            .First(x => (string?)x.Attribute("name") == name).Attribute("connectionString")!.Value;
    }

    private sealed class LiveOfficeBuildFactAttribute : FactAttribute
    {
        public LiveOfficeBuildFactAttribute()
        {
            if (Environment.GetEnvironmentVariable("KOR_OFFICEBUILD_LIVE") != "1")
                Skip = "Reads, and writes inside a transaction that is always rolled back, live KorStandards; set KOR_OFFICEBUILD_LIVE=1 to run.";
        }
    }
}
