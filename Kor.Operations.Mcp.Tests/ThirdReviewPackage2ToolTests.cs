#nullable enable
using System.Data;
using System.Reflection;
using System.Text.Json;
using Kor.Operations.Financials;
using Kor.Operations.Mcp.Audit;
using Kor.Operations.Mcp.Options;
using Kor.Operations.Mcp.Tools;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Kor.Operations.Mcp.Tests;

/// <summary>
/// Third Codex review, package 2, the two rows of get_gl_pnl (23 Dec 2026).
/// COMPARES: the top lists with the totals of the same answer (a line is under the total it is counted in), and the rate note, both read
/// off the tool's own answer; only the Deltek read is replaced.
/// DOES NOT COMPARE: the figures as Deltek holds them. Would NOT catch: another tool that sorts lines by their section's name.
/// </summary>
public sealed class ThirdReviewPackage2ToolTests
{
    private const string Month = "Nov-26 (202611)";

    private static async Task<JsonElement> Ask(string? org)
    {
        var dt = new DataTable();
        foreach (var c in new[] { "Section", "LineItem", "RowKind" }) dt.Columns.Add(c, typeof(string));
        dt.Columns.Add("LineGroupCode", typeof(short));
        dt.Columns.Add(Month, typeof(decimal));
        dt.Columns.Add(GlProfitLossService.TotalBucketColumn, typeof(string));
        dt.Rows.Add("Fees", "Consulting", "Detail", (short)1, 900m, "Income");                          // no "Revenue" in the name
        dt.Rows.Add("Income Tax Expense", "Income tax", "Detail", (short)2, -60m, "Expense");          // both words in the name
        dt.Rows.Add("Direct Cost Recoveries", "Recovered", "Detail", (short)3, 40m, "Income");         // "Cost", counted as income
        dt.Rows.Add(GlProfitLossService.LeftOutSection, "Dividend", "Detail", (short)-4500, 300m, DBNull.Value);
        dt.Rows.Add("Summary", "Total Revenue", "GrandTotal", DBNull.Value, 940m);
        dt.Rows.Add("Summary", "Total Expenses", "GrandTotal", DBNull.Value, -60m);
        dt.Rows.Add("Summary", "Net Income", "GrandTotal", DBNull.Value, 880m);
        var fx = FxRates.Build(new[] { new FxDailyRate(new DateOnly(2025, 6, 2), 1.40m), new FxDailyRate(new DateOnly(2026, 6, 2), 1.39m) },
            new[] { new FxYearFinalRate(2025, 1.3985m, "test") }, FxConfiguredRates.From(null), new DateOnly(2026, 12, 22));
        var result = new GlProfitLossService.BuildResult(dt, new[] { 202511, 202611 }, new[] { Month }, Array.Empty<decimal>(), Array.Empty<decimal>(), Array.Empty<decimal>(), Array.Empty<string>(), 202611) { Fx = fx };
        var audit = new AuditLogger(Microsoft.Extensions.Options.Options.Create(new McpOptions()), NullLogger<AuditLogger>.Instance);
        Func<short, DateTime, DateTime, string?, CancellationToken, Task<GlProfitLossService.BuildResult>> read = (_, _, _, _, _) => Task.FromResult(result);
        // The tool's internal constructor (the public one takes the Deltek service), as PnLToolAnswerTests calls it.
        var ctor = typeof(GlPnLTool).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single();
        var tool = (GlPnLTool)ctor.Invoke(new object[] { Delegate.CreateDelegate(ctor.GetParameters()[0].ParameterType, read.Target, read.Method), audit, NullLogger<GlPnLTool>.Instance });
        var json = await tool.GetGlPnLAsync("2025-11-01", "2026-11-30", org, null, 7, default);
        return JsonDocument.Parse(json).RootElement;
    }

    [Fact]
    public async Task GlPnLTool_TopLists_FollowTotalBucket()   // 1-19c
    {
        var answer = await Ask("CAD");
        string[] Labels(string list) => answer.GetProperty(list).EnumerateArray().Select(a => a.GetProperty("label").GetString()!).ToArray();
        decimal Sum(string list) => answer.GetProperty(list).EnumerateArray().Sum(a => a.GetProperty("amount").GetDecimal());
        Assert.Equal(new[] { "Consulting", "Recovered" }, Labels("topRevenueAccounts"));
        Assert.Equal(new[] { "Income tax" }, Labels("topExpenseAccounts"));
        Assert.Equal(new[] { "Dividend" }, Labels("leftOut"));
        Assert.Equal((answer.GetProperty("totals").GetProperty("revenue").GetDecimal(), answer.GetProperty("totals").GetProperty("expenses").GetDecimal()), (Sum("topRevenueAccounts"), Sum("topExpenseAccounts")));
    }

    [Fact]
    public async Task GlPnLTool_GivesTheRateNote()   // 1-44c
    {
        var note = (await Ask(null)).GetProperty("usdToCadRateNote").GetString();
        Assert.Contains("2025 1.3985 (" + FinancialCaveats.UsRateAwaitingShort, note, StringComparison.Ordinal);
        Assert.Contains("2026 1.39 (provisional", note, StringComparison.Ordinal);
        Assert.Equal(JsonValueKind.Null, (await Ask("CAD")).GetProperty("usdToCadRateNote").ValueKind);   // one org: nothing is converted
    }
}
