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

namespace Kor.Operations.Mcp.Tests.Tools;

/// <summary>
/// Row 10464, round 3 (fin-r3i item 26): what the two P&amp;L tools answer around their totals. Each test calls the tool's
/// own public method and reads the JSON it returns; only the Deltek read is replaced by a fixed one-month result.
/// Compares, for get_billed_pnl and get_gl_pnl: the org handed to the read and returned, the currency, the margin, the
/// period, and the refusal of an empty or unknown org.
/// Does NOT compare: the services' figures or their SQL, the GL table lookup (a table number is passed), the top accounts.
/// A same-class fault it would miss: a third tool with its own org, margin or period rule.
/// </summary>
public sealed class PnLToolAnswerTests
{
    private const string Billed = "billed", Gl = "gl";

    [Theory]
    [InlineData(Billed, "usa", "USA", "USD")]
    [InlineData(Gl, "usa", "USA", "USD")]
    [InlineData(Billed, " Cad ", "CAD", "CAD")]
    [InlineData(Gl, " Cad ", "CAD", "CAD")]
    [InlineData(Billed, null, null, "CAD")]
    [InlineData(Gl, null, null, "CAD")]
    public async Task TheOrg_IsReadAndReturnedInItsOwnSpelling_WithItsCurrency(string tool, string? asked, string? org, string currency)
    {
        var (answer, read) = await Ask(tool, asked, revenue: 100m, expenses: 40m);
        Assert.Equal(org, read);
        Assert.Equal(org, answer.GetProperty("org").GetString());
        Assert.Equal(currency, answer.GetProperty("currency").GetString());
    }

    [Theory]
    [InlineData(Billed)]
    [InlineData(Gl)]
    public async Task WithNoRevenue_TheMarginIsNull_NotZero(string tool)
    {
        var (none, _) = await Ask(tool, "CAD", revenue: 0m, expenses: 40m);
        Assert.Equal(JsonValueKind.Null, none.GetProperty("totals").GetProperty("margin").ValueKind);
        var (some, _) = await Ask(tool, "CAD", revenue: 100m, expenses: 40m);
        Assert.Equal(0.6m, some.GetProperty("totals").GetProperty("margin").GetDecimal());
    }

    [Theory]
    [InlineData(Billed)]
    [InlineData(Gl)]
    public async Task ThePeriod_IsTheWholeMonthsRead_NotTheDaysAskedFor(string tool)
    {
        var (answer, _) = await Ask(tool, "CAD", revenue: 100m, expenses: 40m);   // asked for 15 March alone
        var period = answer.GetProperty("period");
        Assert.Equal("2026-03-01 to 2026-03-31", $"{period.GetProperty("start").GetString()} to {period.GetProperty("end").GetString()}");
    }

    [Theory]
    [InlineData(Billed, "")]
    [InlineData(Gl, "")]
    [InlineData(Billed, "KOR")]
    [InlineData(Gl, "KOR")]
    public async Task AnEmptyOrUnknownOrg_IsRefused_BeforeTheRead(string tool, string asked)
    {
        var (answer, read) = await Ask(tool, asked, revenue: 100m, expenses: 40m);
        Assert.Equal("Validation", answer.GetProperty("errorClass").GetString());
        Assert.Equal(NotRead, read);
    }

    /// <summary>Expenses are positive spend in both answers, a credit on an expense account is negative, and
    /// net = revenue - expenses. (The posted read holds expenses negative; its answer used to return them so.)</summary>
    [Theory]
    [InlineData(Billed)]
    [InlineData(Gl)]
    public async Task Expenses_ArePositiveSpend_TheLargestFirst_AndNetIsRevenueLessExpenses(string tool)
    {
        var (answer, _) = await Ask(tool, "CAD", revenue: 1000m, expenses: 380m);   // spends of 100 and 300, a credit of 20
        var totals = answer.GetProperty("totals");
        decimal Total(string name) => totals.GetProperty(name).GetDecimal();
        Assert.Equal((1000m, 380m, 620m, 0.62m), (Total("revenue"), Total("expenses"), Total("net"), Total("margin")));
        Assert.Equal(Total("net"), Total("revenue") - Total("expenses"));
        string Top(string list) => string.Join("; ", answer.GetProperty(list).EnumerateArray()
            .Select(a => FormattableString.Invariant($"{a.GetProperty("label").GetString()} {a.GetProperty("amount").GetDecimal()}")));
        Assert.Equal("Salaries 300; Rent 100; Refund -20", Top("topExpenseAccounts"));
        Assert.Equal("Fees 1000", Top("topRevenueAccounts"));
    }


    /// <summary>Q6 (round 3, row 10464): get_gl_pnl says what its net holds of the dividend from KOR's own US company
    /// (account 4500) and gives the net both ways, from the second net row the service adds to the grid.</summary>
    [Theory]
    [InlineData(null, "Net Income with the dividend from KOR's own US company (account 4500)", 920, false, 920, 620)]
    [InlineData("CAD", "Net Income without the dividend from KOR's own US company (account 4500)", 320, true, 620, 320)]
    public async Task GetGlPnl_GivesNetIncomeWithAndWithoutTheOwnDividend(string? org, string secondRow, int secondNet, bool inNet, int with, int without)
    {
        var result = GlResult(1000m, 380m);
        result.Table.Rows.Add("Summary", secondRow, "GrandTotal", DBNull.Value, (decimal)secondNet);
        var audit = new AuditLogger(Microsoft.Extensions.Options.Options.Create(new McpOptions()), NullLogger<AuditLogger>.Instance);
        Func<short, DateTime, DateTime, string?, CancellationToken, Task<GlProfitLossService.BuildResult>> read = (_, _, _, _, _) => Task.FromResult(result);
        var json = await Create<GlPnLTool>(read, audit, NullLogger<GlPnLTool>.Instance).GetGlPnLAsync("2026-03-15", "2026-03-15", org, null, 7, default);
        var answer = JsonDocument.Parse(json).RootElement;
        Assert.Equal(620m, answer.GetProperty("totals").GetProperty("net").GetDecimal());
        Assert.True(answer.TryGetProperty("ownDividend", out var own) && own.ValueKind == JsonValueKind.Object, "the answer does not say what its net holds of the dividend");
        Assert.Equal("4500", own.GetProperty("account").GetString());
        Assert.Equal(300m, own.GetProperty("amount").GetDecimal());
        Assert.Equal(inNet, own.GetProperty("inNet").GetBoolean());
        Assert.Equal((decimal)with, own.GetProperty("netWithDividend").GetDecimal());
        Assert.Equal((decimal)without, own.GetProperty("netWithoutDividend").GetDecimal());
        Assert.Contains("say which of the two it is", answer.GetProperty("methodology").GetString());

        // A range with no dividend: null, and the totals as before.
        var plain = await Create<GlPnLTool>((Func<short, DateTime, DateTime, string?, CancellationToken, Task<GlProfitLossService.BuildResult>>)((_, _, _, _, _) => Task.FromResult(GlResult(1000m, 380m))),
            audit, NullLogger<GlPnLTool>.Instance).GetGlPnLAsync("2026-03-15", "2026-03-15", org, null, 7, default);
        Assert.Equal(JsonValueKind.Null, JsonDocument.Parse(plain).RootElement.GetProperty("ownDividend").ValueKind);
    }

    /// <summary>Third review, 1-44c: the billed answer says the US dollar rate it used, as get_gl_pnl does; one org converts nothing.</summary>
    [Fact]
    public async Task TheBilledAnswer_GivesTheRateNote()
    {
        var note = (await Ask(Billed, null, 1000m, 400m)).Answer.GetProperty("usdToCadRateNote").GetString();
        Assert.Equal("US dollars at the 2026 average rate: 1.39 (provisional: 1 daily rate to 2 Jun 2026).", note);
        Assert.Equal(JsonValueKind.Null, (await Ask(Billed, "CAD", 1000m, 400m)).Answer.GetProperty("usdToCadRateNote").ValueKind);
    }

    private const string NotRead = "(not read)";

    /// <summary>The tool's answer for 15 March 2026, and the org its read was given.</summary>
    private static async Task<(JsonElement Answer, string? OrgRead)> Ask(string tool, string? org, decimal revenue, decimal expenses)
    {
        string? orgRead = NotRead;
        var audit = new AuditLogger(Microsoft.Extensions.Options.Options.Create(new McpOptions()), NullLogger<AuditLogger>.Instance);
        const string day = "2026-03-15";
        string json;
        if (tool == Billed)
        {
            Func<DateTime, DateTime, string?, CancellationToken, Task<BilledFinancialsResult>> read =
                (_, _, o, _) => { orgRead = o; return Task.FromResult(BilledResult(revenue, expenses)); };
            json = await Create<BilledPnLTool>(read, audit, NullLogger<BilledPnLTool>.Instance).GetBilledPnLAsync(day, day, org, null, default);
        }
        else
        {
            Func<short, DateTime, DateTime, string?, CancellationToken, Task<GlProfitLossService.BuildResult>> read =
                (_, _, _, o, _) => { orgRead = o; return Task.FromResult(GlResult(revenue, expenses)); };
            json = await Create<GlPnLTool>(read, audit, NullLogger<GlPnLTool>.Instance).GetGlPnLAsync(day, day, org, null, 7, default);
        }
        return (JsonDocument.Parse(json).RootElement, orgRead);
    }

    /// <summary>The tool's internal constructor (the public one takes the Deltek service).</summary>
    private static T Create<T>(Delegate read, AuditLogger audit, object logger)
    {
        var ctor = typeof(T).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single();
        var readType = ctor.GetParameters()[0].ParameterType;
        return (T)ctor.Invoke(new[] { Delegate.CreateDelegate(readType, read.Target, read.Method), audit, logger });
    }

    private static BilledFinancialsResult BilledResult(decimal revenue, decimal expenses)
    {
        BilledLine Total(string section, string item, decimal v) => new(section, item, "SectionTotal", 0, 0, new Dictionary<int, decimal> { [202603] = v });
        return new BilledFinancialsResult(new[] { 202603 }, new[] { "Mar-26 (202603)" },
            new[] { Total("Revenue", "Total Revenue", revenue), Total("Expenses", "Total Expenses", expenses), Total("Other Income", "Total Other Income", 0m) }
                .Concat(new[] { ("Revenue", "Fees", revenue), ("Expenses", "Rent", 100m), ("Expenses", "Refund", -20m), ("Expenses", "Salaries", 300m) }
                    .Select(d => new BilledLine(d.Item1, d.Item2, "Detail", 0, 0, new Dictionary<int, decimal> { [202603] = d.Item3 }))).ToArray(),
            Array.Empty<decimal>(), Array.Empty<decimal>(), Array.Empty<decimal>(), Array.Empty<string>(), 202603,
            new BilledPostedReconciliation(revenue, revenue, 0m, 202603))
        {
            Fx = FxRates.Build(new[] { new FxDailyRate(new DateOnly(2026, 6, 2), 1.39m) }, Array.Empty<FxYearFinalRate>(), FxConfiguredRates.From(null), new DateOnly(2026, 12, 22)),
        };
    }

    private static GlProfitLossService.BuildResult GlResult(decimal revenue, decimal expenses)
    {
        const string month = "Mar-26 (202603)";
        var dt = new DataTable();
        foreach (var c in new[] { "Section", "LineItem", "RowKind" }) dt.Columns.Add(c, typeof(string));
        dt.Columns.Add("LineGroupCode", typeof(short));
        dt.Columns.Add(month, typeof(decimal));
        dt.Columns.Add(GlProfitLossService.TotalBucketColumn, typeof(string));   // the total each line is counted in, as the service marks it
        // As the service returns it with its sign flipped: revenue positive, spend negative.
        dt.Rows.Add("Revenue", "Fees", "Detail", (short)1, revenue, "Income");
        dt.Rows.Add("Operating Expenses", "Rent", "Detail", (short)2, -100m, "Expense");
        dt.Rows.Add("Operating Expenses", "Refund", "Detail", (short)3, 20m, "Expense");
        dt.Rows.Add("Operating Expenses", "Salaries", "Detail", (short)4, -300m, "Expense");
        dt.Rows.Add("Summary", "Total Revenue", "GrandTotal", DBNull.Value, revenue);
        dt.Rows.Add("Summary", "Total Expenses", "GrandTotal", DBNull.Value, -expenses);
        dt.Rows.Add("Summary", "Net Income", "GrandTotal", DBNull.Value, revenue - expenses);
        return new GlProfitLossService.BuildResult(dt, new[] { 202603 }, new[] { month },
            Array.Empty<decimal>(), Array.Empty<decimal>(), Array.Empty<decimal>(), Array.Empty<string>(), 202603);
    }
}
