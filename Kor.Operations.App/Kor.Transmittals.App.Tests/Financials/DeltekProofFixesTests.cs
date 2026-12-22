#nullable enable
using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using ClosedXML.Excel;
using Kor.Operations.Financials;
using Kor.Operations.App.Tests.PMTools;
using Kor.Operations.PMTools;
using Xunit;

namespace Kor.Operations.App.Tests.Financials;

/// <summary>
/// The causes P1, P2, P3 and P5 of docs/KOR-Financials-Deltek-Proof-2026-12-21.md, offline (row 10464). COVERS: the shape of the
/// shared SQL, the off-statement line and its place in the GL P&amp;L totals, the end of the billing history, the utilization export's
/// currency, the text on account 4500. DOES NOT COVER: that Deltek returns the right figures for that SQL; only
/// DeltekProofLiveTests and DrillSumsToParentLiveTests show that.
/// </summary>
public sealed class DeltekProofFixesTests
{
    private static string Flat(string sql) => Regex.Replace(sql, @"\s+", " ");

    [Fact]
    public void P1_BilledToDate_IsTheInvoices_AndNotDelteksPostedColumns()
    {
        var sql = Flat(BillingSql.BilledPerWbs1("CAT", "?, ?"));
        Assert.Contains("SUM(-Amount) AS InvAmt FROM [CAT].dbo.LedgerAR", sql, StringComparison.Ordinal);
        Assert.Contains("TransType = 'IN' AND LEFT(LTRIM(RTRIM(COALESCE(Account,''))), 4) IN ('4001', '4003', '4210', '4220', '4240')", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("BilledFee", sql.Replace("AS UnpostedFeeBilled", "", StringComparison.Ordinal).Replace("AS FeeBilled", "", StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.DoesNotContain("Revenue", sql, StringComparison.Ordinal);
        // Each invoice month falls in exactly one of the two parts, so the parts add up to the invoices.
        Assert.Contains("SUM(CASE WHEN posted.WBS1 IS NULL THEN 0 ELSE inv.InvAmt END) AS FeeBilled", sql, StringComparison.Ordinal);
        Assert.Contains("SUM(CASE WHEN posted.WBS1 IS NULL THEN inv.InvAmt ELSE 0 END) AS UnpostedFeeBilled", sql, StringComparison.Ordinal);
        Assert.Contains("SELECT DISTINCT WBS1, Period FROM [CAT].dbo.PRSummaryMain", sql, StringComparison.Ordinal);   // one posted row per month: no invoice repeats
        Assert.Equal(4, sql.Count(c => c == '?'));   // the job list twice
    }

    [Fact]
    public void P1_TheBillingHistory_EndsAtTheLatestInvoicedMonth()
    {
        var months = new Dictionary<DateTime, double> { [new(2026, 11, 1)] = 5, [new(2026, 12, 1)] = 1_000, [new(2027, 1, 1)] = 0 };
        Assert.Equal(new DateTime(2026, 12, 1), FinancialsService.HistoryEnd(months));
        Assert.Equal(default, FinancialsService.HistoryEnd(new Dictionary<DateTime, double>()));
    }

    [Fact]
    public void P1_AnalyticsMargin_CountsEveryInvoice()
    {
        var job = new HistoricalProjectRow { FeeBilled = 900, UnpostedFeeBilled = 100, LaborCost = 200, OverheadRate = 1.0 };
        Assert.Equal(600, job.Margin, 6);
        Assert.Equal(0.6, job.MarginPct, 6);
    }

    [Fact]
    public void P2_TheLedgerRead_TakesAllFour_AndLeavesOutWhatDeltekDoesNotPost()
    {
        var sql = Flat(LedgerSql.AllPostingLines("CAT", "'{Source}' AS Source, l.Amount", "l.Period = ?"));
        foreach (var (source, table) in new[] { ("AR", "LedgerAR"), ("AP", "LedgerAP"), ("EX", "LedgerEX"), ("Misc", "LedgerMisc") })
            Assert.Contains($"SELECT '{source}' AS Source, l.Amount FROM [CAT].dbo.{table} l WHERE l.Period = ? AND COALESCE(l.SkipGL, '') <> 'Y'", sql, StringComparison.Ordinal);
        Assert.Equal(3, Regex.Matches(sql, "UNION ALL").Count);
    }

    private static List<GlProfitLossService.OffStatementLine> Tax() => GlProfitLossService.GroupOffStatement(new[]
    {
        ("7955.00", "Income Taxes Current - California", 202605, "USA", 10_000m),
        ("7955.00", "Income Taxes Current - California", 202606, "USA", 1_000m),
        ("4999.00", "", 202605, "CAD", -50m),
        ("6999.00", "Nets to nothing", 202605, "CAD", 5m),
        ("6999.00", "Nets to nothing", 202605, "CAD", -5m),
    }, flipSign: true, convertUsaToCad: true, fx: Kor.Operations.Financials.FxRates.FixedForTests(1.36));

    [Fact]
    public void P3_AnAccountOnNoStatementLine_IsOneNamedLine_SignedAndConvertedAsTheGrid()
    {
        var lines = Tax();
        Assert.Equal(2, lines.Count);
        var tax = lines.Single(l => l.Account == "7955.00");
        Assert.Equal("Income Taxes Current - California (7955.00)", tax.LineItem);
        Assert.Equal("Expenses on no statement line", tax.Section);
        Assert.Equal((short)-7955, tax.Code);
        Assert.Equal(-13_600m, tax.ByPeriod[202605]);
        Assert.Equal(-1_360m, tax.ByPeriod[202606]);
        var income = lines.Single(l => l.Account == "4999.00");
        Assert.True(income.IsIncome);
        Assert.Equal(50m, income.ByPeriod[202605]);
    }

    [Fact]
    public void P3_TheLine_IsCountedInTheGlTotals_Once()
    {
        var dt = new DataTable();
        foreach (var (name, type) in new[] { ("Section", typeof(string)), ("LineItem", typeof(string)), ("RowKind", typeof(string)), ("LineGroupCode", typeof(short)),
                     ("SectionSort", typeof(int)), ("SectionGroupType", typeof(short)), ("LineSort", typeof(int)), ("May", typeof(decimal)), ("Jun", typeof(decimal)) })
            dt.Columns.Add(name, type);
        dt.Rows.Add("Revenue", "Fees", "Detail", (short)1, 10, (short)4, 1, 100_000m, 50_000m);
        dt.Rows.Add("Indirect Expenses", "Rent", "Detail", (short)2, 20, (short)7, 1, -20_000m, -20_000m);
        GlProfitLossService.AddOffStatementLines(dt, Tax(), new() { [202605] = "May", [202606] = "Jun" }, new() { 4, 8 }, new() { 5, 6, 7 });
        typeof(GlProfitLossService).GetMethod("AddGrandTotals", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
            .Invoke(null, new object[] { dt, new[] { "May", "Jun" }, new HashSet<short> { 4, 8 }, new HashSet<short> { 5, 6, 7 } });

        decimal Total(string item, string col) => (decimal)dt.Rows.Cast<DataRow>().Single(r => (string)r["RowKind"] == "GrandTotal" && (string)r["LineItem"] == item)[col];
        Assert.Equal(100_050m, Total("Total Revenue", "May"));
        Assert.Equal(-33_600m, Total("Total Expenses", "May"));
        Assert.Equal(66_450m, Total("Net Income", "May"));
        Assert.Equal(28_640m, Total("Net Income", "Jun"));
        // After the statement's own sections.
        Assert.All(dt.Rows.Cast<DataRow>().Where(r => r["LineGroupCode"] is short and < 0), r => Assert.True((int)r["SectionSort"] > 20));
    }

    /// <summary>Ian 21 Dec (#158121): overages past the fixed fee are part of the total fee, on every screen's row type.</summary>
    [Theory]
    [InlineData(100_000, 0, 60_000, 100_000)]       // inside the fee
    [InlineData(100_000, 5_000, 104_000, 105_000)]  // hourly work on top
    [InlineData(100_000, 5_000, 112_000, 112_000)]  // billed past both: the excess is fee, nothing unbilled
    [InlineData(0, 0, 40_000, 40_000)]              // no fee: worth what it has billed
    [InlineData(0, 0, -500, 0)]                     // only a credit
    public void P4_TotalFee_IsNeverLessThanWhatIsBilled(double fee, double hourly, double billed, double expected)
    {
        var row = new FinancialsProjectRow { Wbs1 = "1", Fee = fee, HourlyRevenue = hourly, FeeBilled = billed - 1_000, UnpostedFeeBilled = 1_000 };
        var client = new ClientProjectRow { Wbs1 = "1", Fee = fee, HourlyRevenue = hourly, FeeBilled = billed - 1_000, UnpostedFeeBilled = 1_000 };
        var past = new HistoricalProjectRow { Wbs1 = "1", Fee = fee, HourlyRevenue = hourly, FeeBilled = billed - 1_000, UnpostedFeeBilled = 1_000 };
        Assert.Equal(new[] { expected, expected, expected }, new[] { row.TotalFee, client.TotalFee, past.TotalFee });
        Assert.True(row.TotalFee - row.FeeBilledWithUnposted >= 0);
        Assert.True(row.PercentBilledWithUnposted <= 1.0);
        Assert.Equal(fee + hourly, row.FeeBeforeOverage, 6);
        // The staff grades' fee band is the one of the total fee (finding 8, 21 Dec).
        Assert.Equal(EmployeePerformanceService.FeeBandOf(new HistoricalProjectRow { Fee = expected }), EmployeePerformanceService.FeeBandOf(past));
    }

    [Fact]
    public void P4_AJobWithNoFee_HasNoBudget_AndNoRiskRating()
    {
        var row = new FinancialsProjectRow { Wbs1 = "1", FeeBilled = 40_000, EngHrs = 300, DraftHrs = 100 };
        Assert.Equal(DeliveryConfidenceLevel.NoBudget, UtilizationRow.FromProject(row).ConfidenceLevel);
        // The one place the Overview makes its budgets reads the fee before the overage, for every one of them.
        var source = File.ReadAllText(Path.Combine(XamlStaticResourceOrderTests.GetRepoRoot(), "Kor.Operations.App", "Financials", "FinancialsService.cs"));
        Assert.Equal(4, Regex.Matches(source, @"= CalcBudget\(feeBeforeOverage, ").Count);
        Assert.Equal(4, Regex.Matches(source, @"= CalcBudget\(").Count);
    }

    [Fact]
    public void P4_HourlyWork_IsInvoicesOnTasksWithNoFee_NeverOnAPhase()
    {
        var sql = Flat(BillingSql.HourlyPerWbs1("CAT", "?, ?"));
        Assert.Contains("FROM [CAT].dbo.LedgerAR l INNER JOIN [CAT].dbo.PR pr ON pr.WBS1 = l.WBS1 AND pr.WBS2 = l.WBS2 AND pr.WBS3 = l.WBS3 WHERE l.TransType = 'IN'", sql, StringComparison.Ordinal);
        Assert.Contains("AND pr.Fee = 0", sql, StringComparison.Ordinal);
        Assert.Contains("AND pr.WBS3 IS NOT NULL AND LTRIM(RTRIM(pr.WBS3)) <> ''", sql, StringComparison.Ordinal);
        Assert.Equal(2, sql.Count(c => c == '?'));
    }

    [Fact]
    public void P5_Account4500_IsDividendIncome_InTheDictionaryAndThePrompt()
    {
        var text = FinancialMetricDefinitions.Definitions["Billed_Revenue"].Description;
        Assert.Contains("Account 4500 is Dividend Income", text, StringComparison.Ordinal);
        Assert.Contains("The GL P&L includes it for CAD; over All orgs it is shown outside the totals", text, StringComparison.Ordinal);
        var prompt = File.ReadAllText(Path.Combine(XamlStaticResourceOrderTests.GetRepoRoot(), "Kor.Operations.Mcp", "Ai", "AskService.cs"));
        Assert.DoesNotContain("4500 does NOT exist", prompt, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheOverviewsUtilizationExport_WritesAUsaJobsFeeInCad(bool engineering)
    {
        FinancialsProjectRow Job(string wbs1, string org) => new() { Wbs1 = wbs1, Name = wbs1, Org = org, Fee = 100_000, EngBudget = 10, DraftBudget = 10 };
        var jobs = new[] { Job("60001-01", "USA"), Job("31001-01", "CAD") };
        var path = Path.Combine(Directory.CreateTempSubdirectory("fin-export-").FullName, "u.xlsx");
        try
        {
            FinancialsWindow.WriteUtilizationWorkbook(path, engineering ? jobs.Select(UtilizationRow.FromProject).ToList() : null,
                engineering ? null : jobs.Select(DraftUtilizationRow.FromProject).ToList(), 1.36, Kor.Operations.PMTools.PmToolsExportService.Basis(true, 2, 1.36));
            using var wb = new XLWorkbook(path);
            var ws = wb.Worksheet(1);
            double Fee(string wbs1) => ws.Cell(ws.CellsUsed().First(c => c.GetString() == wbs1).Address.RowNumber,
                ws.Row(3).CellsUsed().Single(c => c.GetString() == "Fee (CAD)").Address.ColumnNumber).GetDouble();
            Assert.Equal("Deltek hot list only: 2 jobs, not every active job. Amounts in CAD; US jobs converted at 1.36 CAD per USD, the current year's rate (the Financials window names it and what it rests on).", ws.Cell(2, 1).GetString());
            Assert.Equal(136_000, Fee("60001-01"), 6);
            Assert.Equal(100_000, Fee("31001-01"), 6);
        }
        finally { Directory.Delete(Path.GetDirectoryName(path)!, true); }
    }
}

/// <summary>
/// P1, LIVE, on the two billed-to-date reads the proof does not reach: get_backlog (BacklogService) and the BD client card
/// (DeltekClientContextService). COMPARES each of their jobs with the Analytics row of the same job, which
/// DeltekProofLiveTests.S9_Analytics proves against the invoices on every client job. DOES NOT COMPARE: jobs that are not client
/// work (Analytics has no row for them; they are counted and printed), or the clients not tried.
/// </summary>
[Trait("Kind", "Live")]
[Trait("Speed", "Slow")]
public sealed class BilledOutsideTheProofLiveTests
{
    private readonly Xunit.Abstractions.ITestOutputHelper _out;
    public BilledOutsideTheProofLiveTests(Xunit.Abstractions.ITestOutputHelper output) => _out = output;

    [LiveFinancialsFact]
    public async System.Threading.Tasks.Task Backlog_AndTheClientCard_ShowTheInvoices()
    {
        using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromMinutes(8));
        using var sp = InspectionsWindowRenderTests.BuiltAppServices();
        T Get<T>() where T : notnull => Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<T>(sp);
        var (odbc, fin) = (Get<Kor.Operations.App.Options.DeltekOdbcOptions>(), Get<Kor.Operations.App.Options.FinancialsOptions>());
        var jobs = new ProjectAnalyticsService(odbc, fin).LoadProjectRowsSync(cts.Token)
            .GroupBy(r => r.Wbs1, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var off = new List<string>();
        var compared = 0;
        void Compare(string where, string wbs1, double billed)
        {
            if (!jobs.TryGetValue(wbs1, out var job)) { _out.WriteLine($"{where} {wbs1}: not client work, not compared"); return; }
            compared++;
            if (Math.Abs(billed - job.FeeBilledWithUnposted) > 0.01) off.Add($"{where} {wbs1}: {billed:N2}, invoices {job.FeeBilledWithUnposted:N2}");
        }

        var backlog = await new BacklogService(odbc, fin).LoadAsync(cts.Token);
        Assert.True(backlog.DataLoaded, backlog.Failure);
        foreach (var r in backlog.TopProjects) Compare("get_backlog", r.Wbs1, r.FeeBilled + r.UnpostedFeeBilled);
        _out.WriteLine($"LIVE get_backlog: fee {backlog.FirmwideTotalFee:N2}, billed in posted months {backlog.FirmwideFeeBilled:N2}, not posted {backlog.FirmwideUnpostedFeeBilled:N2}, backlog {backlog.FirmwideBacklog:N2}, {backlog.ActiveProjectCount} jobs");

        foreach (var client in jobs.Values.Where(j => j.ClientId.Length > 0).GroupBy(j => j.ClientId).OrderByDescending(g => g.Sum(j => j.TotalFee)).Take(4))
        {
            var card = await new Kor.Operations.App.Crm.DeltekClientContextService(Get<Kor.Operations.Data.VpOdbcDsnFactory>(), odbc, fin).LoadAsync(client.Key, cts.Token);
            Assert.NotNull(card);
            Assert.NotNull(card!.SummaryPostedThrough);
            foreach (var p in card.Projects) Compare("client card", p.Wbs1, (double)p.FeeBilled);
            _out.WriteLine($"LIVE client card {client.Key}: {card.Projects.Count} jobs, billed {card.Projects.Sum(p => p.FeeBilled):N2}, invoices through {card.SummaryPostedThrough:yyyy-MM}");
        }
        // The project detail's fee breakdown reads one job by phase and task: its rows add up to the job's invoices.
        var catalog = DeltekCatalogValidator.ResolveCatalog(odbc.Catalog);
        using (var cn = Get<Kor.Operations.Data.VpOdbcDsnFactory>().Create())
        {
            cn.Open();
            foreach (var wbs1 in new[] { "31202-01", "40116-01", "31084-01", "31113-02" }.Where(jobs.ContainsKey))
            {
                using var cmd = cn.CreateCommand();
                cmd.CommandText = BillingSql.BilledPerElement(catalog);
                cmd.Parameters.Add(new System.Data.Odbc.OdbcParameter { OdbcType = System.Data.Odbc.OdbcType.NVarChar, Value = wbs1 });
                using var r = cmd.ExecuteReader();
                var sum = 0.0;
                while (r.Read()) sum += Convert.ToDouble(r.GetValue(2), System.Globalization.CultureInfo.InvariantCulture);
                Compare("fee breakdown", wbs1, sum * (OrgFx.IsUsaOrg(jobs[wbs1].Org) ? OrgFx.ParseUsdToCadRate(fin.BilledUsdToCadRate) : 1.0));
            }
        }
        LiveReport.RequireSample("jobs compared", compared, 40);
        Assert.True(off.Count == 0, $"{off.Count} of {compared} differ:\n" + string.Join("\n", off.Take(20)));
    }
}
