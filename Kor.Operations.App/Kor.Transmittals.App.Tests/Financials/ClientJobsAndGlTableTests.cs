#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Kor.Operations.Financials;
using Xunit;

namespace Kor.Operations.App.Tests.Financials;

/// <summary>
/// Row 10464 (Codex's DATA questions E7/E13 and P5, answered live 21 Dec 2026), on made-up rows.
/// COVERS: intercompany, staff, partner and overhead jobs left out of the Revenue Forecast history, get_earned_vs_invoiced /
/// get_collection_exposure and get_wip; one default Income Statement table for the GL P&amp;L tab, the Net Income tile and
/// get_gl_pnl; an account in two detail groups counted once when only one of its sections is shown; and that no PRSummaryMain
/// read sums the firm with no rule on WBS1: in its SQL, or by PrSummaryPeriod.IsClientJob in the file that reads it per job (a
/// file that calls it for one read and forgets another would pass). DOES NOT COVER: the SQL itself (CodexDataQuestionsLiveTests.LiveScreenFigures
/// does, live). A same-class fault it would NOT catch: a firm-wide sum over tkDetail, or over LedgerAR by its own SQL, that takes those jobs in.
/// </summary>
public sealed class ClientJobsAndGlTableTests
{
    [Theory]
    [InlineData("31113-02", true)]
    [InlineData("01716-01", true)]
    [InlineData("90101-01", true)]   // a client job that starts with 9
    [InlineData("XICRV-CA", false)]
    [InlineData("staff-01", false)]
    [InlineData("9OHVA-00", false)]
    [InlineData("99999-00", false)]
    [InlineData(" ", false)]
    [InlineData(null, false)]
    public void IsClientJob_FollowsTheSnapshotsRule(string? wbs1, bool expected)
        => Assert.Equal(expected, PrSummaryPeriod.IsClientJob(wbs1));

    [Fact]
    public void ForecastHistory_LeavesOutIntercompanyJobs()
    {
        var byPeriod = FinancialsService.ClientRevenueByPeriod(new[]
        {
            ("202605", "31113-02", "CAD", 300_000.0),
            ("202605", "60067-01", "USA", 10_000.0),
            ("202605", "XICRV-CA", "CAD", 200_000.0),
            ("202604", "STAFF-01", "CAD", 500.0),
        }, usdToCadRate: 1.36);

        Assert.Equal(313_600, byPeriod["202605"], 6);
        Assert.False(byPeriod.ContainsKey("202604"));
    }

    [Fact]
    public void RecentBilled_LeavesOutIntercompanyJobs()
    {
        var sums = RecentBilledService.SumByPeriod(new[]
        {
            ("202611", "31113-02", "CAD", 1_000.0, 900.0),
            ("202611", "31237-01", "CAD", 500.0, 500.0),
            ("202611", "XICAP-US", "USA", 0.0, -7_000.0),
            ("202611", "PRTNR-01", "CAD", 528.5, 528.5),
        });

        Assert.Equal((1_500.0, 1_400.0), sums[("202611", "CAD")]);
        Assert.False(sums.ContainsKey(("202611", "USA")));
    }

    [Fact]
    public void FirmWip_LeavesOutIntercompanyJobs()
    {
        var wip = WipFinancialsService.SumFirmWip(new[]
        {
            ("60067-01", "USA", 100.0),
            ("30862-01", "CAD", -40.0),
            ("XICRV-CA", "CAD", 2_938_252.65),
            ("9OHVA-00", "CAD", 239_106.89),
            ("XICAP-US", "USA", -2_048_707.55),
        }, usdToCadRate: 1.36);

        Assert.Equal(136, wip.Earned, 6);
        Assert.Equal(40, wip.Overbilled, 6);
        Assert.Equal(96, wip.Net, 6);
    }

    /// <summary>Deltek's own seven Income Statement tables, in the order it returns them.</summary>
    [Fact]
    public void DefaultTable_IsTheGroupedExpensesStatement_NotTheFirst()
    {
        var tables = new[]
        {
            (1001, "Income Statement Partnership WIP"), (1010, "Income Statement DMCL"), (1012, "Income Statement KOR vs KS V2"),
            (1500, "Income Statement Grouped Expenses"), (8001, "USA Income Statement & Retained Earnings"),
            (11111, "Income Statement DMCL-ADJ JCV"), (32767, "Income Statement Kerry Smithies"),
        }.Select(t => new GlTableInfo { TableNo = (short)t.Item1, TableName = t.Item2 }).ToList();

        Assert.Equal((short)1500, GlProfitLossService.DefaultTable(tables)!.TableNo);
        Assert.Null(GlProfitLossService.DefaultTable(Array.Empty<GlTableInfo>()));
        Assert.Equal((short)7, GlProfitLossService.DefaultTable(new[] { new GlTableInfo { TableNo = 7, TableName = "Trial" } })!.TableNo);
    }

    /// <summary>Groups 68 and 120 hold the same accounts; 68 sits only in section 9, which the statement does not show.</summary>
    [Fact]
    public void Totals_CountOnlyTheSectionsShown()
    {
        var totals = GlProfitLossService.SumShownSections(
            new[] { ((short)1, (short)4), ((short)2, (short)7) },
            new[] { ((short)56, (short?)1), ((short)120, (short?)1), ((short)41, (short?)2), ((short)68, (short?)9) },
            new Dictionary<short, decimal> { [56] = 1_000m, [120] = 10m, [41] = -600m, [68] = 10m },
            new HashSet<short> { 4, 8 }, new HashSet<short> { 5, 6, 7 });

        Assert.Equal((1_010m, -600m), totals);
    }

    /// <summary>The class: a PRSummaryMain read with nothing on WBS1 (no key, list or rule) takes intercompany money in.</summary>
    [Fact]
    public void NoPrSummaryRead_SumsTheFirmWithoutARuleOnTheJob()
    {
        var root = Kor.Operations.App.Tests.XamlStaticResourceOrderTests.GetRepoRoot();
        // Probes that ask whether a column is used at all; neither shows an amount.
        var probes = new[] { "WHERE ABS(COALESCE(Unbilled,0)) > 0.01", "GROUP BY Period\r\nORDER BY Period DESC", "WHERE Period IN (" };
        var literals = new Regex("\\$?@?\\$?\"(?:[^\"]|\"\")*dbo\\.PRSummaryMain(?:[^\"]|\"\")*\"", RegexOptions.CultureInvariant);
        var found = 0;
        var bare = new List<string>();
        foreach (var folder in new[] { "Kor.Operations.App/Financials", "Kor.Operations.App/PMTools", "Kor.Operations.Business", "Kor.Operations.Mcp/Tools" })
            foreach (var file in Directory.EnumerateFiles(Path.Combine(root, folder), "*.cs", SearchOption.AllDirectories))
            {
                if (file.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal)) continue;
                var text = File.ReadAllText(file);
                // Grouping by job leaves nothing out: such a read passes only where its file drops the other jobs in code
                // (ClientJobs tests above run the two reducers), or where it is a builder whose callers are looked at below.
                var dropsInCode = text.Contains("PrSummaryPeriod.IsClientJob(", StringComparison.Ordinal);
                var builder = Path.GetFileName(file) is "BillingSql.cs" or "JobCostSql.cs";
                if (!builder && !dropsInCode && text.Contains("BillingSql.BilledPerPeriodAndWbs1(", StringComparison.Ordinal))
                    bare.Add($"{Path.GetFileName(file)}: BillingSql.BilledPerPeriodAndWbs1 with no rule on the job");
                foreach (Match m in literals.Matches(text))
                {
                    found++;
                    var sql = m.Value.Replace("\r\n", "\n").Replace("\n", "\r\n");
                    if (probes.Any(p => sql.Contains(p, StringComparison.Ordinal)) && Path.GetFileName(file) == "WipFinancialsService.cs") continue;
                    if (!Regex.IsMatch(sql, @"WBS1\s*(IN\s*\(|NOT LIKE|=\s*\?)")
                        && !((dropsInCode || builder) && Regex.IsMatch(sql, @"GROUP BY[^;]*WBS1|SELECT WBS1, SUM\(")))
                        bare.Add($"{Path.GetFileName(file)}: {Regex.Replace(sql, @"\s+", " ")[..Math.Min(120, Regex.Replace(sql, @"\s+", " ").Length)]}");
                }
            }
        Assert.True(found >= 6, $"only {found} PRSummaryMain queries found; the scan reads the wrong text");
        Assert.True(bare.Count == 0, $"{bare.Count} of {found} PRSummaryMain queries sum the firm with no rule on WBS1 (use PrSummaryPeriod.IsClientJob):\n" + string.Join("\n", bare));
    }
}
