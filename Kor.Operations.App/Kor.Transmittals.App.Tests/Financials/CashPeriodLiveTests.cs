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
            .Select(t => $"SELECT Period, TransDate, Account, Org, Amount FROM {db}.{t} WHERE Period >= 202601 AND {LedgerSql.PostsToGl()} AND {bank}"));   // third review 1-8b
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
        // Third review D59: the raw units of the three currencies are added here only to compare them with the ledgers' raw sum. 1-8a:
        // cash posted with no ledger line stays in the figure, so it is on the ledgers' side of the comparison too.
        var rawUnits = cash.Cad + cash.Usa + cash.Bcc;
        expected += cash.PostedNoLedgerLineCad + cash.PostedNoLedgerLineUsd;
        _out.WriteLine($"APP CASH {rawUnits:N2} (CAD {cash.Cad:N2}, USA {cash.Usa:N2}, BCC {cash.Bcc:N2}; added to the summary {cash.UnpostedOverlay}); ledgers {expected:N2}");
        Assert.True(cash.OverlayLoaded);
        Assert.Equal(expected, rawUnits, 2);
    }

    /// <summary>
    /// Third review, package 1 (23 Dec 2026): what LIVE Deltek holds of each input that would move a figure, SELECT only, so the
    /// before and after are read and not guessed. PRINTS, per row: the cash lines marked "do not post" (1-8b), cash posted with
    /// no ledger line (1-8a), the lines matched to no account (1-9c, 1-9d), the allowance posted ahead (1-23a), open AR with no job
    /// (1-10a), jobs whose two old buckets cancel out (1-22a), invoices of a later period (1-11d), the three months of the recent
    /// billing against the newest three with a row (D62b), and the jobs left out of the backlog (1-12d). DOES NOT CHECK any of them.
    /// </summary>
    [LiveFinancialsFact]
    [Trait("Kind", "Report")]
    public void LiveInputsOfPackage1()
    {
        using var sp = InspectionsWindowRenderTests.BuiltAppServices();
        var odbc = sp.GetRequiredService<Kor.Operations.App.Options.DeltekOdbcOptions>();
        var fin = sp.GetRequiredService<Kor.Operations.App.Options.FinancialsOptions>();
        var db = $"[{DeltekCatalogValidator.ResolveCatalog(odbc.Catalog)}].dbo";
        using var cn = sp.GetRequiredService<VpOdbcDsnFactory>().Create();
        cn.Open();
        var printed = 0;
        void Print(string row, string sql)
        {
            using var cmd = cn.CreateCommand();
            cmd.CommandTimeout = 120;
            cmd.CommandText = sql;
            using var r = cmd.ExecuteReader();
            while (r.Read()) { printed++; _out.WriteLine(row + ": " + string.Join(" | ", Enumerable.Range(0, r.FieldCount).Select(i => $"{r.GetName(i)} {Convert.ToString(r.GetValue(i))}"))); }
        }
        _out.WriteLine($"LIVE {DateTime.Now:yyyy-MM-dd HH:mm}");
        var period = DateTime.Today.ToString("yyyyMM");
        var none = System.Threading.CancellationToken.None;
        var cash = new CashFinancialsService(odbc, fin).LoadAsync(none).GetAwaiter().GetResult();
        _out.WriteLine($"CASH after: {cash.CombinedCadEquivalent:N2} CAD-equivalent, period {cash.Period}, added {cash.UnpostedOverlay}; 1-8a no ledger line CAD {cash.PostedNoLedgerLineCad:N2} USD {cash.PostedNoLedgerLineUsd:N2}; 1-9c, 1-9d {cash.Unmatched}");
        var counted = string.Join(",", fin.CashAccountWhitelist.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(a => $"'{a[..4]}'"));
        var skipped = string.Join(" UNION ALL ", LedgerSql.SubLedgers.Select(l => $"SELECT Account, Amount FROM {db}.{l.Table} WHERE SkipGL = 'Y' AND Period >= {CashFinancialsService.OverlayFromPeriod(cash.Period)} AND LEFT(LTRIM(COALESCE(Account,'')),4) IN ({counted})"));
        Print("1-8b", $"SELECT COUNT(*) AS lines, COALESCE(SUM(Amount),0) AS net FROM ({skipped}) q");
        Print("1-23a", $"SELECT COUNT(*) AS allEntries, SUM(CASE WHEN Period > {period} THEN 1 ELSE 0 END) AS ahead, COALESCE(SUM(CASE WHEN Period > {period} THEN -Amount ELSE 0 END),0) AS aheadNet FROM {db}.GLSummary WHERE LEFT(LTRIM(Account),4) = '1205'");
        Print("1-10a", $"SELECT COUNT(*) AS openLines, SUM(CASE WHEN LTRIM(RTRIM(COALESCE(WBS1,''))) = '' THEN 1 ELSE 0 END) AS noJob, SUM(CASE WHEN DueDate IS NULL AND InvoiceDate IS NULL THEN 1 ELSE 0 END) AS noDate, SUM(CASE WHEN DueDate IS NOT NULL THEN 1 ELSE 0 END) AS withDueDate FROM {db}.AR WHERE ABS(COALESCE(InvBalanceSourceCurrency,0)) > 0.004");
        Print("1-11d", $"SELECT COUNT(*) AS lines, COALESCE(SUM(-Amount),0) AS amount FROM {db}.LedgerAR WHERE TransType = 'IN' AND Period > {period} AND LEFT(LTRIM(RTRIM(COALESCE(Account,''))),4) IN ('4001','4003','4210','4220','4240')");
        Print("D62b newest months with a client row", $"SELECT TOP 3 Period, COUNT(*) AS rows FROM {db}.PRSummaryMain WHERE LTRIM(RTRIM(Period)) < '{period}' AND WBS1 NOT LIKE '[A-Z]%' AND WBS1 NOT LIKE '9[A-Z]%' AND WBS1 NOT LIKE '99%' GROUP BY Period ORDER BY Period DESC");
        var recent = new RecentBilledService(odbc, fin).LoadAsync(none).GetAwaiter().GetResult();
        _out.WriteLine($"D62b after: {string.Join(", ", recent.Periods)}; last 3 {recent.Billed90:N2}");
        var ar = new ArFinancialsService(odbc, fin).LoadAsync(none).GetAwaiter().GetResult();
        _out.WriteLine($"AR: firm {ar.FirmwideOutstandingCadEquiv:N2}, rows {ar.ProjectRows.Sum(r => r.Total):N2}, invoices {ar.InvoiceRows.Sum(r => r.Balance):N2}; 1-22a jobs whose old buckets cancel out {ar.ProjectRows.Count(r => Math.Abs(r.Aged61To90 + r.Aged90Plus) <= AnalyticsThresholds.RoundingDollarFloor && Math.Abs(r.Aged90Plus) > AnalyticsThresholds.RoundingDollarFloor)} of {ar.ProjectRows.Count}");
        var backlog = new BacklogService(odbc, fin).LoadAsync(none).GetAwaiter().GetResult();
        _out.WriteLine($"1-12d backlog after: {backlog.ActiveProjectCount} jobs, {backlog.FirmwideBacklog:N2}; left out {backlog.OtherJobsLeftOut} jobs, {backlog.OtherJobsBacklog:N2}");
        LiveReport.RequireSample("inputs read", printed, 5);
        Assert.True(cash.OverlayLoaded && recent.DataLoaded && backlog.DataLoaded);
    }
}
