#nullable enable
using System;
using System.Linq;
using Kor.Operations.Data;
using Kor.Operations.Financials;
using Kor.Operations.PMTools;
using Kor.Operations.App.Tests.PMTools;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Xunit.Abstractions;

namespace Kor.Operations.App.Tests.Financials;

/// <summary>
/// Row 10464, Codex E5 (a live question): Cash = the GL summary up to its latest bank period + ledger lines DATED after that
/// period's end. Prints, from LIVE Deltek, read-only: that latest period, and per ledger period the net in the summary and in
/// the ledgers, so cash that falls between the two can be seen. COVERS: the bank accounts in CFGBanks by period. DOES NOT COVER:
/// whether the bank's own balance agrees. A same-class fault it would NOT catch: a line missing from both.
/// </summary>
[Trait("Speed", "Slow")]
public sealed class CashPeriodLiveTests
{
    private readonly ITestOutputHelper _out;
    public CashPeriodLiveTests(ITestOutputHelper output) => _out = output;

    [LiveFinancialsFact]
    [Trait("Kind", "Report")]
    public void LiveCashPeriods()
    {
        using var sp = InspectionsWindowRenderTests.BuiltAppServices();
        var db = $"[{DeltekCatalogValidator.ResolveCatalog(sp.GetRequiredService<Kor.Operations.App.Options.DeltekOdbcOptions>().Catalog)}].dbo";
        using var cn = sp.GetRequiredService<VpOdbcDsnFactory>().Create();
        cn.Open();
        int Print(string title, string sql)
        {
            _out.WriteLine("--- " + title);
            using var cmd = cn.CreateCommand();
            cmd.CommandTimeout = 120;
            cmd.CommandText = sql;
            using var r = cmd.ExecuteReader();
            var n = 0;
            while (r.Read()) { n++; _out.WriteLine(string.Join(" | ", Enumerable.Range(0, r.FieldCount).Select(i => Convert.ToString(r.GetValue(i))))); }
            return n;
        }
        var bank = $"LEFT(LTRIM(RTRIM(COALESCE(Account,''))),4) IN (SELECT LEFT(LTRIM(RTRIM(Account)),4) FROM {db}.CFGBanks)";
        var ledgers = string.Join(" UNION ALL ", new[] { "LedgerAR", "LedgerAP", "LedgerEX", "LedgerMisc" }
            .Select(t => $"SELECT Period, TransDate, Account, Org, Amount FROM {db}.{t} WHERE Period >= 202601 AND {bank}"));
        _out.WriteLine($"LIVE {DateTime.Now:yyyy-MM-dd HH:mm}");
        LiveReport.RequireSample("bank accounts", Print("bank accounts: account | org | rows", $"SELECT Account, Org, COUNT(*) FROM {db}.CFGBanks GROUP BY Account, Org ORDER BY Account, Org"), 1);
        LiveReport.RequireSample("summary periods", Print("summary: period | rows | net", $"SELECT Period, COUNT(*), CAST(SUM(COALESCE(Amount,0)) AS decimal(18,2)) FROM {db}.GLSummary WHERE Period >= 202601 AND {bank} GROUP BY Period ORDER BY Period"), 1);
        Print("ledgers: period | rows | net | first date | last date | rows dated outside the period's month | their net",
            $@"SELECT Period, COUNT(*), CAST(SUM(Amount) AS decimal(18,2)), CONVERT(char(10), MIN(TransDate), 120), CONVERT(char(10), MAX(TransDate), 120),
SUM(CASE WHEN YEAR(TransDate) * 100 + MONTH(TransDate) <> Period THEN 1 ELSE 0 END), CAST(SUM(CASE WHEN YEAR(TransDate) * 100 + MONTH(TransDate) <> Period THEN Amount ELSE 0 END) AS decimal(18,2))
FROM ({ledgers}) q GROUP BY Period ORDER BY Period");
        Print("bank lines by account: account | org | rows", $"SELECT Account, Org, COUNT(*) FROM ({ledgers}) q GROUP BY Account, Org ORDER BY Account, Org");
        Print("lines with a time of day", $"SELECT COUNT(*) FROM ({ledgers}) q WHERE TransDate <> CAST(TransDate AS date)");
        Print("lines dated after today: account | org | rows | net", $"SELECT Account, Org, COUNT(*), CAST(SUM(Amount) AS decimal(18,2)) FROM ({ledgers}) q WHERE TransDate >= DATEADD(day, 1, CAST(GETDATE() AS date)) GROUP BY Account, Org");

        Print("summary, all time, by bank account: account | org | net", $"SELECT Account, Org, CAST(SUM(Amount) AS decimal(18,2)) FROM {db}.GLSummary WHERE {bank} GROUP BY Account, Org HAVING ABS(SUM(Amount)) > 0.004 ORDER BY Account, Org");
        // The app's own Cash against the ledgers, on the accounts the app is set to count (Financials.Cash.AccountWhitelist):
        // the summary before this year + every ledger line of this year up to today.
        var fin = sp.GetRequiredService<Kor.Operations.App.Options.FinancialsOptions>();
        var counted = "Account IN (" + string.Join(",", fin.CashAccountWhitelist.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(a => $"'{a}'")) + ")";
        double One(string sql) { using var cmd = cn.CreateCommand(); cmd.CommandTimeout = 120; cmd.CommandText = sql; return Convert.ToDouble(cmd.ExecuteScalar()); }
        var expected = One($"SELECT COALESCE(SUM(Amount),0) FROM {db}.GLSummary WHERE {counted} AND Period < 202601 AND EXISTS (SELECT 1 FROM {db}.CFGBanks b WHERE b.Account = GLSummary.Account AND b.Org = GLSummary.Org)")
            + One($"SELECT COALESCE(SUM(Amount),0) FROM ({ledgers}) q WHERE {counted} AND TransDate < DATEADD(day, 1, CAST(GETDATE() AS date))");
        var cash = new CashFinancialsService(sp.GetRequiredService<Kor.Operations.App.Options.DeltekOdbcOptions>(), fin)
            .LoadAsync(System.Threading.CancellationToken.None).GetAwaiter().GetResult();
        _out.WriteLine($"APP CASH {cash.Total:N2} (CAD {cash.Cad:N2}, USA {cash.Usa:N2}, BCC {cash.Bcc:N2}; added to the summary {cash.UnpostedOverlay}); ledgers {expected:N2}");
        Assert.True(cash.OverlayLoaded);
        Assert.Equal(expected, cash.Total, 2);
    }
}
