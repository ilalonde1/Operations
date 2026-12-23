#nullable enable
using System;
using System.Linq;
using System.Threading.Tasks;
using Kor.Operations.StandardDetails;
using Microsoft.Data.SqlClient;
using Xunit;

namespace Kor.Operations.EngineeringTools.Tests.StandardDetails;

/// <summary>
/// Cleanup row 57 (22 Dec 2026; reviews 6205-6206): the catalogue's mark (KorStandardsReadRepository.LoadCatalogueStampAsync, what an open
/// window reads each minute to know it must read the list again) now also reads the subject-group memberships. The groups change by
/// migration only, which writes no catalogue-history line, so before this nothing in the mark moved with them.
/// A differential on the LIVE catalogue, read only: the mark is read with the real view, and with the same view less one membership,
/// with a group renamed, with a group reordered - each must give a different mark - and with a source that does not exist, which is what
/// a database before db 212 answers (error 208): the mark is then the one read without the groups.
/// COMPARES: the hash half of the mark (after the '|'). DOES NOT: change a real membership (only sa may write the group tables, and no
/// test login is sa), run against a database that really lacks 212 (none exists since 21 Dec 20:49), or prove the window re-reads its
/// groups when the mark moves (StandardDetailsWindow's own re-read). A same-class fault it would NOT catch: a new thing the list shows
/// that is in neither the history nor one of the four views the mark reads - the mark's summary lists what it reads.
/// The history half is left out of the compare so a history line written by someone else between two reads cannot fail it; a decision
/// made between two reads still could (the test would then say the marks differ where it expects them equal).
/// </summary>
public sealed class CatalogueStampGroupsTests
{
    private const string View = KorStandardsReadRepository.DetailGroupSource;

    [LiveReadFact]
    public async Task The_mark_moves_with_a_group_membership_and_is_read_without_the_groups_before_212()
    {
        var connection = SourceAppConfig.ConnectionString("KorStandardsDb");
        var catalogue = new KorStandardsReadRepository(connection);
        var groups = await catalogue.LoadDetailGroupsAsync();
        Assert.NotEmpty(groups); // db 212 is applied: the list is grouped
        var one = groups[0];

        var whole = await catalogue.LoadCatalogueStampAsync();
        Assert.Matches("^[0-9]+\\|[0-9A-F]{64}$", whole);
        Assert.Equal(Hash(whole), Hash(await catalogue.LoadCatalogueStampAsync(View))); // the same read twice holds still

        var number = one.DetailNumber.Replace("'", "''");
        var name = one.GroupName.Replace("'", "''");
        var lessOne = await catalogue.LoadCatalogueStampAsync(
            $"(SELECT DetailNumber, GroupName, GroupSortOrder FROM {View} WHERE NOT (DetailNumber = N'{number}' AND GroupName = N'{name}'))");
        var renamed = await catalogue.LoadCatalogueStampAsync(
            $"(SELECT DetailNumber, CASE WHEN GroupName = N'{name}' THEN GroupName + N' (renamed)' ELSE GroupName END AS GroupName, GroupSortOrder FROM {View})");
        var reordered = await catalogue.LoadCatalogueStampAsync(
            $"(SELECT DetailNumber, GroupName, CASE WHEN GroupName = N'{name}' THEN GroupSortOrder + 1 ELSE GroupSortOrder END AS GroupSortOrder FROM {View})");
        var before212 = await catalogue.LoadCatalogueStampAsync("detail.NoSuchViewBefore212");
        Assert.Matches("^[0-9]+\\|[0-9A-F]{64}$", before212);

        var marks = new[] { Hash(whole), Hash(lessOne), Hash(renamed), Hash(reordered), Hash(before212) };
        Assert.Equal(marks.Length, marks.Distinct(StringComparer.Ordinal).Count()); // each change is a different mark

        // Before 212 the mark is exactly the one read with no groups, and that query never names the view.
        var noGroups = KorStandardsReadRepository.CatalogueStampSql(null);
        Assert.DoesNotContain("DetailGroup", noGroups, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(View, KorStandardsReadRepository.CatalogueStampSql(View), StringComparison.Ordinal);
        await using var cn = new SqlConnection(connection);
        await cn.OpenAsync();
        await using var cmd = new SqlCommand(noGroups, cn);
        Assert.Equal(Hash(before212), Hash((string)(await cmd.ExecuteScalarAsync())!));

        // Any other error is not swallowed: a missing column (207) is the caller's.
        var other = await Assert.ThrowsAsync<SqlException>(() => catalogue.LoadCatalogueStampAsync(
            $"(SELECT DetailNumber, NoSuchColumn AS GroupName, GroupSortOrder FROM {View})"));
        Assert.Equal(KorStandardsReadRepository.InvalidColumnName, other.Number);
    }

    private static string Hash(string mark) => mark[(mark.IndexOf('|') + 1)..];

    private sealed class LiveReadFactAttribute : FactAttribute
    {
        public LiveReadFactAttribute()
        {
            if (Environment.GetEnvironmentVariable("KOR_PROJECTSET_LIVE") != "1")
                Skip = "Reads the live KorStandards catalogue (read only); set KOR_PROJECTSET_LIVE=1 to run, as the pre-merge command does.";
        }
    }
}
