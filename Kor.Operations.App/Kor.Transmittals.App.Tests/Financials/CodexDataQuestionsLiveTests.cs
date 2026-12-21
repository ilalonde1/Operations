#nullable enable
using System;
using System.Collections.Generic;
using System.Data.Odbc;
using System.Globalization;
using System.Linq;
using Kor.Operations.App.Tests.PMTools;
using Kor.Operations.Data;
using Kor.Operations.Financials;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Xunit.Abstractions;

namespace Kor.Operations.App.Tests.Financials;

/// <summary>
/// Row 10464: the "DATA (live question)" lines of Codex's second Financials review (LEDGER-1, -2, -3), answered from LIVE
/// Deltek, read-only. Each question prints its answer with the rows and amounts behind it; a query that fails is printed as
/// NOT CHECKED, the others still run, and the test fails at the end naming it. A source table that reads empty also fails
/// (RequireSample is on the SOURCE's row count, so a true "none" passes).
/// COVERS: what Deltek holds today for the shapes Codex asked about. DOES NOT COVER: whether a screen handles that shape (the
/// offline tests do), nor the hot-list sync time (not in Deltek). A same-class fault it would NOT catch: a shape that first
/// appears in Deltek after the run; run it again before relying on a "none".
/// </summary>
[Trait("Speed", "Slow")]
public sealed class CodexDataQuestionsLiveTests
{
    private const string Hrs = "(COALESCE(RegHrs,0)+COALESCE(OvtHrs,0)+COALESCE(SpecialOvtHrs,0))";
    private const string RevenueIn = "TransType = 'IN' AND LEFT(LTRIM(RTRIM(COALESCE(Account,''))), 4) IN ('4001','4003','4210','4220','4240')";
    private const string Posted = "CASE WHEN BilledFee <> 0 THEN BilledFee ELSE COALESCE(Revenue,0) END";

    private readonly ITestOutputHelper _out;
    public CodexDataQuestionsLiveTests(ITestOutputHelper output) => _out = output;

    private static string Overhead(string c) => $"({c} LIKE '[A-Z]%' OR {c} LIKE '9[A-Z]%' OR {c} LIKE '99%')";
    private static string Blank(string c) => $"({c} IS NULL OR LTRIM(RTRIM({c})) = '')";
    private static string Money(string e) => $"CAST(SUM({e}) AS decimal(18,2))";

    [LiveFinancialsFact]
    [Trait("Kind", "Report")]
    public void LiveAnswers()
    {
        using var sp = InspectionsWindowRenderTests.BuiltAppServices();
        var db = $"[{DeltekCatalogValidator.ResolveCatalog(sp.GetRequiredService<Kor.Operations.App.Options.DeltekOdbcOptions>().Catalog)}].dbo";
        using var cn = sp.GetRequiredService<VpOdbcDsnFactory>().Create();
        cn.Open();
        var failed = new List<string>();
        var now = DateTime.Today;
        var thisPeriod = now.Year * 100 + now.Month;
        var from24 = now.AddMonths(-23).Year * 100 + now.AddMonths(-23).Month;
        _out.WriteLine($"LIVE {DateTime.Now:yyyy-MM-dd HH:mm}; this period {thisPeriod}; 24 months from {from24}");

        void Ask(string title, string columns, string sql, int show = 40)
        {
            _out.WriteLine($"--- {title}");
            try
            {
                using var cmd = cn.CreateCommand();
                cmd.CommandTimeout = 180;
                cmd.CommandText = sql;
                using var r = cmd.ExecuteReader();
                _out.WriteLine("    [" + columns + "]");
                var n = 0;
                while (r.Read())
                {
                    if (++n > show) continue;
                    _out.WriteLine("    " + string.Join(" | ", Enumerable.Range(0, r.FieldCount).Select(i => r.IsDBNull(i) ? "NULL" : Convert.ToString(r.GetValue(i), CultureInfo.InvariantCulture)?.Trim())));
                }
                _out.WriteLine($"    rows: {n}{(n > show ? $" (first {show} printed)" : "")}");
            }
            catch (OdbcException ex)
            {
                failed.Add(title);
                _out.WriteLine("    NOT CHECKED: " + ex.Message);
            }
        }

        // The sources hold rows, so a "none" below is a real none.
        foreach (var t in new[] { "AR", "PR", "PRSummaryMain", "LedgerAR", "LedgerAP", "LedgerEX", "LedgerMisc", "GLSummary", "GLGroupDetail", "GLParentHeading", "Clendor", "EMMain", "EMCompany", "tkDetail", "ProjectCustomTabFields" })
        {
            using var cmd = cn.CreateCommand();
            cmd.CommandTimeout = 180;
            cmd.CommandText = $"SELECT COUNT_BIG(*) FROM {db}.{t}";
            var count = Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
            _out.WriteLine($"source {t}: {count}");
            if (count == 0) failed.Add("source table empty: " + t);
        }

        var master = $"SELECT WBS1, MAX(Name) AS Name, MAX(Org) AS Org, MAX(Status) AS Status, MAX(Principal) AS Principal, MAX(ProjMgr) AS ProjMgr, MAX(Fee) AS Fee FROM {db}.PR WHERE {Blank("WBS2")} AND {Blank("WBS3")} GROUP BY WBS1";
        var open = "ABS(COALESCE(ar.InvBalanceSourceCurrency,0)) > 0.004";

        // ---- LEDGER-1 ----
        Ask("1-E6a/E6b AR rows with a blank WBS1; with neither date", "all open rows | open net | blank WBS1 rows | their net | no-date open rows | their net | no-date rows open or not",
            $@"SELECT SUM(CASE WHEN {open} THEN 1 ELSE 0 END), {Money("COALESCE(ar.InvBalanceSourceCurrency,0)")},
SUM(CASE WHEN {Blank("ar.WBS1")} THEN 1 ELSE 0 END), {Money($"CASE WHEN {Blank("ar.WBS1")} THEN COALESCE(ar.InvBalanceSourceCurrency,0) ELSE 0 END")},
SUM(CASE WHEN {open} AND ar.DueDate IS NULL AND ar.InvoiceDate IS NULL THEN 1 ELSE 0 END), {Money("CASE WHEN ar.DueDate IS NULL AND ar.InvoiceDate IS NULL THEN COALESCE(ar.InvBalanceSourceCurrency,0) ELSE 0 END")},
SUM(CASE WHEN ar.DueDate IS NULL AND ar.InvoiceDate IS NULL THEN 1 ELSE 0 END) FROM {db}.AR ar");
        Ask("1-E7a PRSummaryMain on overhead or placeholder jobs, by job", "WBS1 | name | rows | rows with an amount | first | last | billed | posted fee/revenue | labor cost | unbilled",
            $@"SELECT s.WBS1, MAX(m.Name), COUNT(*), SUM(CASE WHEN COALESCE(s.Billed,0) <> 0 OR COALESCE(s.BilledFee,0) <> 0 OR COALESCE(s.Revenue,0) <> 0 THEN 1 ELSE 0 END), MIN(s.Period), MAX(s.Period),
{Money("COALESCE(s.Billed,0)")}, {Money(Posted)}, {Money("COALESCE(s.LaborCost,0)")}, {Money("COALESCE(s.Unbilled,0)")}
FROM {db}.PRSummaryMain s LEFT JOIN ({master}) m ON m.WBS1 = s.WBS1 WHERE {Overhead("s.WBS1")} GROUP BY s.WBS1 ORDER BY ABS(SUM({Posted})) DESC");
        Ask("1-E7a the same by period, last 24 months, beside the whole firm", "period | overhead billed | overhead posted | firm billed | firm posted",
            $@"SELECT Period, {Money($"CASE WHEN {Overhead("WBS1")} THEN COALESCE(Billed,0) ELSE 0 END")}, {Money($"CASE WHEN {Overhead("WBS1")} THEN {Posted} ELSE 0 END")}, {Money("COALESCE(Billed,0)")}, {Money(Posted)}
FROM {db}.PRSummaryMain WHERE Period >= '{from24}' GROUP BY Period ORDER BY Period");
        Ask("1-E7b LedgerAR in periods after this one", "period | trans type | rows | jobs | net | revenue invoiced",
            $@"SELECT Period, TransType, COUNT(*), COUNT(DISTINCT WBS1), {Money("Amount")}, {Money($"CASE WHEN {RevenueIn} THEN -Amount ELSE 0 END")} FROM {db}.LedgerAR WHERE Period > {thisPeriod} GROUP BY Period, TransType ORDER BY Period");
        Ask("1-E13 PRSummaryMain with a blank WBS1", "rows | billed | posted | unbilled",
            $"SELECT COUNT(*), {Money("COALESCE(Billed,0)")}, {Money(Posted)}, {Money("COALESCE(Unbilled,0)")} FROM {db}.PRSummaryMain WHERE {Blank("WBS1")}");
        Ask("1-P5c GL tables, and which match '%Income Statement%'", "table | name | filter org | filter code | matches",
            $"SELECT TableNo, TableName, FilterOrg, FilterCode, CASE WHEN TableName LIKE '%Income Statement%' THEN 'YES' ELSE '' END FROM {db}.GLTable ORDER BY TableNo");
        const string pad = "RIGHT(REPLICATE('0', 13) + {0}, 13)";
        string Pad(string c) => string.Format(CultureInfo.InvariantCulture, pad, c);
        // Two DIFFERENT groups of one table that both hold the account; only groups the statement shows (GLParentDetail).
        Ask("1-P5a accounts in two detail groups of one Income Statement table", "table | account | detail groups | groups | rows since 24 months | net since 24 months",
            $@"SELECT q.TableNo, q.Account, COUNT(DISTINCT q.GLGroup), CAST(MIN(q.GLGroup) AS varchar(10)) + ' .. ' + CAST(MAX(q.GLGroup) AS varchar(10)), MAX(q.Lines), MAX(q.Net) FROM (
SELECT DISTINCT gd.TableNo, a.Account, gd.GLGroup, a.Lines, a.Net FROM (SELECT Account, COUNT(*) AS Lines, {Money("Amount")} AS Net FROM {db}.GLSummary WHERE Period >= {from24} GROUP BY Account) a
JOIN {db}.GLGroupDetail gd ON {Pad("a.Account")} >= {Pad("gd.StartAccount")} AND {Pad("a.Account")} <= {Pad("gd.EndAccount")}
JOIN {db}.GLParentDetail pd ON pd.TableNo = gd.TableNo AND pd.DetailGroupID = gd.GLGroup
WHERE gd.TableNo IN (SELECT TableNo FROM {db}.GLTable WHERE TableName LIKE '%Income Statement%')) q
GROUP BY q.TableNo, q.Account HAVING COUNT(DISTINCT q.GLGroup) > 1 ORDER BY q.TableNo, q.Account");
        Ask("1-P5a detail groups under two sections of one table", "table | detail group | sections",
            $"SELECT TableNo, DetailGroupID, COUNT(DISTINCT GLGroup) FROM {db}.GLParentDetail GROUP BY TableNo, DetailGroupID HAVING COUNT(DISTINCT GLGroup) > 1");
        Ask("1-P5b sections sharing a name in one table", "table | section name | sections | types",
            $@"SELECT h.TableNo, LTRIM(RTRIM(pg.Description)), COUNT(DISTINCT h.GLGroup), CAST(MIN(pg.GroupType) AS varchar(5)) + ' .. ' + CAST(MAX(pg.GroupType) AS varchar(5))
FROM {db}.GLParentHeading h JOIN {db}.GLParentGroup pg ON pg.Code = h.GLGroup GROUP BY h.TableNo, LTRIM(RTRIM(pg.Description)) HAVING COUNT(DISTINCT h.GLGroup) > 1");
        Ask("1-P8 repeated Clendor.Vendor, Clendor.ClientID, EMMain.Employee", "which | key | rows",
            $@"SELECT 'Vendor', Vendor, COUNT(*) FROM {db}.Clendor WHERE Vendor IS NOT NULL GROUP BY Vendor HAVING COUNT(*) > 1
UNION ALL SELECT 'ClientID', ClientID, COUNT(*) FROM {db}.Clendor GROUP BY ClientID HAVING COUNT(*) > 1
UNION ALL SELECT 'Employee', Employee, COUNT(*) FROM {db}.EMMain GROUP BY Employee HAVING COUNT(*) > 1");
        Ask("1-P8 ledger lines the drills would repeat, last 24 months", "ledger | vendor | clendor rows | lines | net",
            string.Join(" UNION ALL ", new[] { "LedgerAR", "LedgerAP", "LedgerEX", "LedgerMisc" }.Select(t =>
                $"SELECT '{t}', l.Vendor, MAX(d.N), COUNT(*), {Money("l.Amount")} FROM {db}.{t} l JOIN (SELECT Vendor, COUNT(*) AS N FROM {db}.Clendor WHERE Vendor IS NOT NULL GROUP BY Vendor HAVING COUNT(*) > 1) d ON d.Vendor = l.Vendor WHERE l.Period >= {from24} AND l.Org IS NOT NULL GROUP BY l.Vendor")));
        Ask("1-S4a/S4b orgs, every period", "source | org | rows | first | last | sum of absolute amounts",
            string.Join(" UNION ALL ", new[] { "GLSummary", "LedgerAR", "LedgerAP", "LedgerEX", "LedgerMisc" }.Select(t =>
                $"SELECT '{t}', CASE WHEN Org IS NULL THEN '<NULL>' WHEN LTRIM(RTRIM(Org)) = '' THEN '<BLANK>' ELSE '[' + Org + ']' END, COUNT(*), CAST(MIN(Period) AS varchar(10)), CAST(MAX(Period) AS varchar(10)), {Money("ABS(Amount)")} FROM {db}.{t} GROUP BY CASE WHEN Org IS NULL THEN '<NULL>' WHEN LTRIM(RTRIM(Org)) = '' THEN '<BLANK>' ELSE '[' + Org + ']' END"))
            + $" UNION ALL SELECT 'PR master', CASE WHEN Org IS NULL THEN '<NULL>' WHEN LTRIM(RTRIM(Org)) = '' THEN '<BLANK>' ELSE '[' + Org + ']' END, COUNT(*), '', '', {Money("ABS(COALESCE(Fee,0))")} FROM {db}.PR WHERE {Blank("WBS2")} GROUP BY CASE WHEN Org IS NULL THEN '<NULL>' WHEN LTRIM(RTRIM(Org)) = '' THEN '<BLANK>' ELSE '[' + Org + ']' END", 80);

        // ---- LEDGER-2 ----
        Ask("2-D06a/D06b every stored labor code", "code as stored | type of value | rows | jobs | hours | cost | last date",
            $@"SELECT '[' + CAST(LaborCode AS varchar(20)) + ']', TRY_CONVERT(int, LaborCode), COUNT(*), COUNT(DISTINCT WBS1), {Money(Hrs)}, {Money("COALESCE(RegAmt,0)+COALESCE(OvtAmt,0)+COALESCE(SpecialOvtAmt,0)")}, CONVERT(char(10), MAX(TransDate), 120)
FROM {db}.tkDetail WHERE COALESCE(LineItemApprovalStatus,'') <> 'R' GROUP BY LaborCode ORDER BY 2", 80);
        Ask("2-D06a jobs with two spellings of one code", "WBS1 | code | spellings",
            $"SELECT WBS1, TRY_CONVERT(int, LaborCode), COUNT(DISTINCT CAST(LaborCode AS varchar(20))) FROM {db}.tkDetail WHERE TRY_CONVERT(int, LaborCode) IS NOT NULL GROUP BY WBS1, TRY_CONVERT(int, LaborCode) HAVING COUNT(DISTINCT CAST(LaborCode AS varchar(20))) > 1");
        Ask("2-D06b jobs with hours on codes outside 10-80 (step 10) or null", "WBS1 | name | status | codes | hours | cost | last date",
            $@"SELECT t.WBS1, MAX(m.Name), MAX(m.Status), MIN(COALESCE(CAST(t.LaborCode AS varchar(20)),'NULL')) + ' .. ' + MAX(COALESCE(CAST(t.LaborCode AS varchar(20)),'NULL')), {Money(Hrs)}, {Money("COALESCE(RegAmt,0)+COALESCE(OvtAmt,0)+COALESCE(SpecialOvtAmt,0)")}, CONVERT(char(10), MAX(t.TransDate), 120)
FROM {db}.tkDetail t LEFT JOIN ({master}) m ON m.WBS1 = t.WBS1 WHERE COALESCE(t.LineItemApprovalStatus,'') <> 'R' AND COALESCE(TRY_CONVERT(int, t.LaborCode), -1) NOT IN (10,20,30,40,50,60,70,80) GROUP BY t.WBS1 ORDER BY SUM({Hrs}) DESC");
        Ask("2-R5c open AR on jobs the Clients query leaves out", "WBS1 | master | name | org | client | rows | open net | oldest invoice",
            $@"SELECT ar.WBS1, CASE WHEN MAX(m.WBS1) IS NULL THEN 'NO MASTER' ELSE 'yes' END, MAX(m.Name), MAX(m.Org), MAX(cc.Name), COUNT(*), {Money("ar.InvBalanceSourceCurrency")}, CONVERT(char(10), MIN(ar.InvoiceDate), 120)
FROM {db}.AR ar LEFT JOIN ({master}) m ON m.WBS1 = ar.WBS1 LEFT JOIN {db}.Clendor cc ON cc.ClientID = ar.ClientID WHERE {open} AND (m.WBS1 IS NULL OR {Overhead("ar.WBS1")} OR {Blank("ar.WBS1")}) GROUP BY ar.WBS1 ORDER BY ABS(SUM(ar.InvBalanceSourceCurrency)) DESC");
        var gaps = $@"SELECT i.WBS1, i.Period, i.InvAmt, p.PostedAmt, i.InvAmt - COALESCE(p.PostedAmt,0) AS Gap FROM (SELECT WBS1, Period, SUM(-Amount) AS InvAmt FROM {db}.LedgerAR WHERE {RevenueIn} GROUP BY WBS1, Period) i
LEFT JOIN (SELECT WBS1, Period, SUM({Posted}) AS PostedAmt FROM {db}.PRSummaryMain GROUP BY WBS1, Period) p ON p.WBS1 = i.WBS1 AND p.Period = i.Period";
        Ask("2-R7e invoice minus posted per job and period", "kind | job-periods | jobs | net gap | first | last",
            $@"SELECT CASE WHEN g.Gap < -0.01 AND g.PostedAmt IS NULL THEN 'negative, nothing posted (a credit not posted yet)' WHEN g.Gap < -0.01 THEN 'negative, posted above invoiced' WHEN g.Gap > 0.01 AND g.PostedAmt IS NULL THEN 'positive, nothing posted' WHEN g.Gap > 0.01 THEN 'positive, posted below invoiced' ELSE 'equal' END, COUNT(*), COUNT(DISTINCT g.WBS1), {Money("g.Gap")}, MIN(g.Period), MAX(g.Period)
FROM ({gaps}) g WHERE NOT {Overhead("g.WBS1")} GROUP BY CASE WHEN g.Gap < -0.01 AND g.PostedAmt IS NULL THEN 'negative, nothing posted (a credit not posted yet)' WHEN g.Gap < -0.01 THEN 'negative, posted above invoiced' WHEN g.Gap > 0.01 AND g.PostedAmt IS NULL THEN 'positive, nothing posted' WHEN g.Gap > 0.01 THEN 'positive, posted below invoiced' ELSE 'equal' END");
        Ask("2-R7e jobs with a negative gap: what the screens call unposted, and the signed figure", "WBS1 | name | org | status | negative periods | their net | shown as unposted | signed | periods",
            $@"SELECT g.WBS1, MAX(m.Name), MAX(m.Org), MAX(m.Status), SUM(CASE WHEN g.Gap < -0.01 THEN 1 ELSE 0 END), {Money("CASE WHEN g.Gap < 0 THEN g.Gap ELSE 0 END")}, {Money("CASE WHEN g.Gap > 0 THEN g.Gap ELSE 0 END")}, {Money("g.Gap")}, CAST(MIN(CASE WHEN g.Gap < -0.01 THEN g.Period END) AS varchar(10)) + ' .. ' + CAST(MAX(CASE WHEN g.Gap < -0.01 THEN g.Period END) AS varchar(10))
FROM ({gaps}) g LEFT JOIN ({master}) m ON m.WBS1 = g.WBS1 WHERE NOT {Overhead("g.WBS1")} GROUP BY g.WBS1 HAVING SUM(CASE WHEN g.Gap < -0.01 THEN 1 ELSE 0 END) > 0 ORDER BY SUM(CASE WHEN g.Gap < 0 THEN g.Gap ELSE 0 END)", 60);
        Ask("2-R9e periods that are not a month 01-12", "source | period | rows | amount",
            $@"SELECT 'PRSummaryMain', CAST(Period AS varchar(10)), COUNT(*), {Money(Posted)} FROM {db}.PRSummaryMain WHERE LEN(LTRIM(RTRIM(CAST(Period AS varchar(10))))) <> 6 OR RIGHT(LTRIM(RTRIM(CAST(Period AS varchar(10)))), 2) NOT BETWEEN '01' AND '12' GROUP BY Period
UNION ALL SELECT 'GLSummary', CAST(Period AS varchar(10)), COUNT(*), {Money("ABS(Amount)")} FROM {db}.GLSummary WHERE LEN(LTRIM(RTRIM(CAST(Period AS varchar(10))))) <> 6 OR RIGHT(LTRIM(RTRIM(CAST(Period AS varchar(10)))), 2) NOT BETWEEN '01' AND '12' GROUP BY Period
UNION ALL SELECT 'LedgerAR', CAST(Period AS varchar(10)), COUNT(*), {Money("ABS(Amount)")} FROM {db}.LedgerAR WHERE LEN(LTRIM(RTRIM(CAST(Period AS varchar(10))))) <> 6 OR RIGHT(LTRIM(RTRIM(CAST(Period AS varchar(10)))), 2) NOT BETWEEN '01' AND '12' GROUP BY Period");
        Ask("2-R9e the latest period of each", "PRSummaryMain, real jobs | PRSummaryMain, all | GLSummary | LedgerAR",
            $"SELECT (SELECT MAX(Period) FROM {db}.PRSummaryMain WHERE NOT {Overhead("WBS1")}), (SELECT MAX(Period) FROM {db}.PRSummaryMain), (SELECT MAX(Period) FROM {db}.GLSummary), (SELECT MAX(Period) FROM {db}.LedgerAR)");
        var xHeads = $@"SELECT h.WBS1, h.WBS2, COALESCE(h.Fee,0) AS HeadFee, COALESCE(k.TaskFee,0) AS TaskFee, COALESCE(k.FeeTasks,0) AS FeeTasks FROM {db}.PR h
LEFT JOIN (SELECT WBS1, WBS2, SUM(COALESCE(Fee,0)) AS TaskFee, SUM(CASE WHEN COALESCE(Fee,0) <> 0 THEN 1 ELSE 0 END) AS FeeTasks FROM {db}.PR WHERE NOT {Blank("WBS3")} GROUP BY WBS1, WBS2) k ON k.WBS1 = h.WBS1 AND k.WBS2 = h.WBS2
WHERE LTRIM(h.WBS2) LIKE 'X%' AND {Blank("h.WBS3")} AND NOT {Overhead("h.WBS1")}";
        Ask("2-R10h X headers against their tasks", "kind | headers | jobs | header fee | task fee",
            $@"SELECT CASE WHEN ABS(x.HeadFee - x.TaskFee) <= 0.5 THEN 'equal' WHEN x.FeeTasks = 0 THEN 'header only, no task fee' ELSE 'DIFFERS' END, COUNT(*), COUNT(DISTINCT x.WBS1), {Money("x.HeadFee")}, {Money("x.TaskFee")} FROM ({xHeads}) x GROUP BY CASE WHEN ABS(x.HeadFee - x.TaskFee) <= 0.5 THEN 'equal' WHEN x.FeeTasks = 0 THEN 'header only, no task fee' ELSE 'DIFFERS' END");
        Ask("2-R10h the headers that differ", "WBS1 | name | status | WBS2 | header fee | task fee | tasks with a fee",
            $"SELECT x.WBS1, m.Name, m.Status, x.WBS2, x.HeadFee, x.TaskFee, x.FeeTasks FROM ({xHeads}) x LEFT JOIN ({master}) m ON m.WBS1 = x.WBS1 WHERE ABS(x.HeadFee - x.TaskFee) > 0.5 AND x.FeeTasks > 0 ORDER BY m.Status, ABS(x.HeadFee - x.TaskFee) DESC");
        Ask("2-D73 invoiced revenue whose ledger org is not the job's org", "year | ledger org | job org | jobs | lines | invoiced",
            $@"SELECT l.Period / 100, COALESCE(l.Org,'<NULL>'), COALESCE(m.Org,'<NULL>'), COUNT(DISTINCT l.WBS1), COUNT(*), {Money("-l.Amount")} FROM {db}.LedgerAR l LEFT JOIN ({master}) m ON m.WBS1 = l.WBS1
WHERE {RevenueIn.Replace("TransType", "l.TransType").Replace("COALESCE(Account", "COALESCE(l.Account")} AND LTRIM(RTRIM(COALESCE(l.Org,''))) <> LTRIM(RTRIM(COALESCE(m.Org,''))) GROUP BY l.Period / 100, COALESCE(l.Org,'<NULL>'), COALESCE(m.Org,'<NULL>') ORDER BY 1 DESC, 6 DESC");
        Ask("2-D73 the jobs, this year and last", "WBS1 | name | ledger org | job org | period range | invoiced",
            $@"SELECT l.WBS1, MAX(m.Name), l.Org, MAX(m.Org), CAST(MIN(l.Period) AS varchar(10)) + ' .. ' + CAST(MAX(l.Period) AS varchar(10)), {Money("-l.Amount")} FROM {db}.LedgerAR l LEFT JOIN ({master}) m ON m.WBS1 = l.WBS1
WHERE {RevenueIn.Replace("TransType", "l.TransType").Replace("COALESCE(Account", "COALESCE(l.Account")} AND l.Period >= {(now.Year - 1) * 100 + 1} AND LTRIM(RTRIM(COALESCE(l.Org,''))) <> LTRIM(RTRIM(COALESCE(m.Org,''))) GROUP BY l.WBS1, l.Org ORDER BY ABS(SUM(l.Amount)) DESC");
        var ledgers = string.Join(" UNION ALL ", new[] { "LedgerAR", "LedgerAP", "LedgerEX", "LedgerMisc" }.Select(t => $"SELECT '{t}' AS Src, Period, Account, Org, TransType, Amount FROM {db}.{t}"));
        Ask("2-Org ledger rows with no org, by type", "ledger | trans type | org | P&L account | rows | first | last | net | absolute",
            $@"SELECT q.Src, q.TransType, CASE WHEN q.Org IS NULL THEN 'NULL' ELSE 'BLANK' END, CASE WHEN LEFT(LTRIM(q.Account),1) BETWEEN '4' AND '9' THEN 'P&L' ELSE 'balance sheet' END, COUNT(*), MIN(q.Period), MAX(q.Period), {Money("q.Amount")}, {Money("ABS(q.Amount)")}
FROM ({ledgers}) q WHERE {Blank("q.Org")} GROUP BY q.Src, q.TransType, CASE WHEN q.Org IS NULL THEN 'NULL' ELSE 'BLANK' END, CASE WHEN LEFT(LTRIM(q.Account),1) BETWEEN '4' AND '9' THEN 'P&L' ELSE 'balance sheet' END ORDER BY 1, 2");

        // ---- LEDGER-3 ----
        Ask("3-D29 people with time and no EMCompany row, or a null status", "employee | name | company rows | status | hours, all time | hours, 24 months | first | last",
            $@"SELECT t.Employee, MAX(e.FirstName + ' ' + e.LastName), MAX(COALESCE(c.N,0)), MAX(COALESCE(c.S,'<NULL>')), {Money(Hrs)}, {Money($"CASE WHEN t.TransDate >= DATEADD(month,-24,CAST(GETDATE() AS date)) THEN {Hrs} ELSE 0 END")}, CONVERT(char(10), MIN(t.TransDate), 120), CONVERT(char(10), MAX(t.TransDate), 120)
FROM {db}.tkDetail t LEFT JOIN {db}.EMMain e ON e.Employee = t.Employee LEFT JOIN (SELECT Employee, COUNT(*) AS N, MIN(Status) AS S, SUM(CASE WHEN Status IS NULL OR LTRIM(RTRIM(Status)) = '' THEN 1 ELSE 0 END) AS Bad FROM {db}.EMCompany GROUP BY Employee) c ON c.Employee = t.Employee
WHERE t.Employee IS NOT NULL AND COALESCE(t.LineItemApprovalStatus,'') <> 'R' AND (c.Employee IS NULL OR c.Bad > 0) GROUP BY t.Employee");
        Ask("3-D29 every status held", "status | company rows", $"SELECT COALESCE(Status,'<NULL>'), COUNT(*) FROM {db}.EMCompany GROUP BY Status");
        Ask("3-D18 PR rows with a blank WBS2 and a nonblank WBS3", "rows | jobs | fee", $"SELECT COUNT(*), COUNT(DISTINCT WBS1), {Money("COALESCE(Fee,0)")} FROM {db}.PR WHERE {Blank("WBS2")} AND NOT {Blank("WBS3")}");
        // The app's own rate rule (LoadEmployeeRatesSync): the active row's rate, else the highest; partners (P...) are imputed.
        var rates = $"SELECT Employee, COALESCE(MAX(CASE WHEN UPPER(COALESCE(Status,'A')) = 'A' THEN ProvCostRate END), MAX(ProvCostRate), 0) AS Rate, MAX(ProvCostRate) AS Highest FROM {db}.EMCompany GROUP BY Employee";
        var unrated = $"t.Employee NOT LIKE 'P%' AND COALESCE(r.Rate,0) <= 0 AND t.LaborCode NOT IN (70,80) AND NOT {Overhead("t.WBS1")} AND COALESCE(t.LineItemApprovalStatus,'') <> 'R' AND t.TransDate < DATEADD(day,1,CAST(GETDATE() AS date))";
        Ask("3-D19 people with billable hours and no cost rate", "employee | name | rate used | highest rate held | jobs | hours | first | last",
            $@"SELECT t.Employee, MAX(e.FirstName + ' ' + e.LastName), MAX(r.Rate), MAX(r.Highest), COUNT(DISTINCT t.WBS1), {Money(Hrs)}, CONVERT(char(10), MIN(t.TransDate), 120), CONVERT(char(10), MAX(t.TransDate), 120)
FROM {db}.tkDetail t LEFT JOIN ({rates}) r ON r.Employee = t.Employee LEFT JOIN {db}.EMMain e ON e.Employee = t.Employee WHERE {unrated} GROUP BY t.Employee ORDER BY SUM({Hrs}) DESC");
        Ask("3-D19 the jobs", "WBS1 | name | status | people | unrated hours",
            $@"SELECT t.WBS1, MAX(m.Name), MAX(m.Status), COUNT(DISTINCT t.Employee), {Money(Hrs)} FROM {db}.tkDetail t LEFT JOIN ({rates}) r ON r.Employee = t.Employee LEFT JOIN ({master}) m ON m.WBS1 = t.WBS1 WHERE {unrated} GROUP BY t.WBS1 ORDER BY SUM({Hrs}) DESC");
        string SameName(string idSql) => $@"SELECT e.FirstName + ' ' + e.LastName, u.Id, MAX(c.S), MAX(u.Jobs), MAX(u.Amount) FROM ({idSql}) u JOIN {db}.EMMain e ON e.Employee = u.Id
LEFT JOIN (SELECT Employee, MIN(Status) AS S FROM {db}.EMCompany GROUP BY Employee) c ON c.Employee = u.Id
WHERE LTRIM(RTRIM(e.FirstName)) + ' ' + LTRIM(RTRIM(e.LastName)) IN (SELECT LTRIM(RTRIM(e2.FirstName)) + ' ' + LTRIM(RTRIM(e2.LastName)) FROM ({idSql}) u2 JOIN {db}.EMMain e2 ON e2.Employee = u2.Id GROUP BY LTRIM(RTRIM(e2.FirstName)) + ' ' + LTRIM(RTRIM(e2.LastName)) HAVING COUNT(DISTINCT u2.Id) > 1)
GROUP BY e.FirstName + ' ' + e.LastName, u.Id ORDER BY 1, 2";
        Ask("3-PM manager IDs sharing a name", "name | ID | status | jobs | fee", SameName($"SELECT ProjMgr AS Id, COUNT(*) AS Jobs, {Money("COALESCE(Fee,0)")} AS Amount FROM {db}.PR WHERE {Blank("WBS2")} AND NOT {Overhead("WBS1")} AND ProjMgr IS NOT NULL GROUP BY ProjMgr"));
        Ask("3-DM drafting manager IDs sharing a name", "name | ID | status | jobs | -", SameName($"SELECT CustDraftingManager AS Id, COUNT(*) AS Jobs, 0 AS Amount FROM {db}.ProjectCustomTabFields WHERE {Blank("WBS2")} AND NOT {Overhead("WBS1")} AND CustDraftingManager IS NOT NULL GROUP BY CustDraftingManager"));
        Ask("3-Partner principals sharing a name, jobs invoiced in the five years shown", "name | ID | status | jobs | invoiced",
            SameName($"SELECT m.Principal AS Id, COUNT(DISTINCT l.WBS1) AS Jobs, {Money("-l.Amount")} AS Amount FROM {db}.LedgerAR l JOIN ({master}) m ON m.WBS1 = l.WBS1 WHERE {RevenueIn.Replace("TransType", "l.TransType").Replace("COALESCE(Account", "COALESCE(l.Account")} AND l.Period >= {(now.Year - 4) * 100 + 1} AND m.Principal IS NOT NULL GROUP BY m.Principal"));

        Assert.True(failed.Count == 0, "NOT CHECKED: " + string.Join("; ", failed));
    }

    /// <summary>The app's own figures for the shapes the answers above found (jobs that are not client work, accounts in two
    /// detail groups, invoice above posted), beside a plain ledger sum. Run before and after a fix.</summary>
    [LiveFinancialsFact]
    [Trait("Kind", "Report")]
    public async System.Threading.Tasks.Task LiveScreenFigures()
    {
        using var sp = InspectionsWindowRenderTests.BuiltAppServices();
        var odbc = sp.GetRequiredService<Kor.Operations.App.Options.DeltekOdbcOptions>();
        var fin = sp.GetRequiredService<Kor.Operations.App.Options.FinancialsOptions>();
        var catalog = DeltekCatalogValidator.ResolveCatalog(odbc.Catalog);
        var db = $"[{catalog}].dbo";
        using var cn = sp.GetRequiredService<VpOdbcDsnFactory>().Create();
        cn.Open();
        var failed = new List<string>();
        var ct = System.Threading.CancellationToken.None;
        var rate = OrgFx.ParseUsdToCadRate(fin.BilledUsdToCadRate);
        async System.Threading.Tasks.Task Part(string title, Func<System.Threading.Tasks.Task> body)
        {
            _out.WriteLine("--- " + title);
            try { await body(); }
            catch (Exception ex) { failed.Add(title); _out.WriteLine("    NOT CHECKED: " + ex.Message); }
        }
        void Print(string columns, string sql)
        {
            _out.WriteLine("    [" + columns + "]");
            using var cmd = cn.CreateCommand();
            cmd.CommandTimeout = 180;
            cmd.CommandText = sql;
            using var r = cmd.ExecuteReader();
            while (r.Read()) _out.WriteLine("    " + string.Join(" | ", Enumerable.Range(0, r.FieldCount).Select(i => r.IsDBNull(i) ? "NULL" : Convert.ToString(r.GetValue(i), CultureInfo.InvariantCulture)?.Trim())));
        }

        await Part("WIP (get_wip)", async () =>
        {
            var w = await new WipFinancialsService(odbc, fin).LoadAsync(ct, failOnReadError: true);
            _out.WriteLine($"    period {w.WipUnbilledPeriod}; firm earned {w.FirmWipUnbilled:N2}, overbilled {w.FirmWipOverbilled:N2}, net {w.FirmWipNet:N2}; rows {w.WipProjectRows.Count}, their net {w.WipUnbilledNet:N2}");
            foreach (var r in w.WipProjectRows.Take(5).Concat(w.WipProjectRows.OrderByDescending(x => x.Earned).Take(5))) _out.WriteLine($"    {r.Wbs1} | {r.ProjectName} | earned {r.Earned:N2} | overbilled {r.Overbilled:N2}");
        });
        await Part("Earned vs invoiced (get_earned_vs_invoiced, get_collection_exposure)", async () =>
        {
            var b = await new RecentBilledService(odbc, fin).LoadAsync(ct);
            _out.WriteLine($"    periods {string.Join(",", b.Periods)}; latest earned {b.Earned30:N2} invoiced {b.Billed30:N2}; three earned {b.Earned90:N2} invoiced {b.Billed90:N2}");
        });
        await Part("Revenue Forecast history and the Overview's unposted", async () =>
        {
            var snap = await new FinancialsService(odbc, fin).GetSnapshotAsync(forceRefresh: true, ct, watchlistOnly: false);
            _out.WriteLine("    note: " + (snap.RevenueHistoryNote ?? "(none)"));
            _out.WriteLine("    " + string.Join("; ", snap.RevenueHistory.Select(m => $"{m.MonthStart:yyyyMM} {m.Revenue:N0}")));
            _out.WriteLine($"    last 12 months {snap.RevenueHistory.OrderBy(m => m.MonthStart).TakeLast(12).Sum(m => m.Revenue):N2}; all 24 {snap.RevenueHistory.Sum(m => m.Revenue):N2}");
            var un = snap.Rows.Where(r => Math.Abs(r.UnpostedFeeBilled) > 0.01).ToList();
            _out.WriteLine($"    active jobs {snap.Rows.Count}; with an unposted figure {un.Count}, sum in job currency {un.Sum(r => r.UnpostedFeeBilled):N2}");
        });
        var tileNet = 0.0;
        await Part("GL Net Income tile (Executive)", () =>
        {
            var t = Kor.Operations.Financials.Loaders.GlPnlT12moLoader.Load(cn, fin, rate, ct, catalog);
            tileNet = t.NetIncome12Mo;
            _out.WriteLine($"    {t.FromPeriod}..{t.ToPeriod}: revenue {t.Revenue12Mo:N2}, expenses {t.Expenses12Mo:N2}, net {t.NetIncome12Mo:N2}, loaded {t.DataLoaded}");
            return System.Threading.Tasks.Task.CompletedTask;
        });
        foreach (short table in new short[] { 1500, 1001 })
            await Part($"GL P&L tab, table {table}, 202601..202612", async () =>
            {
                var res = await new GlProfitLossService(odbc, fin).BuildProfitLossAsync(table, new DateTime(2026, 1, 1), new DateTime(2026, 12, 1), null, flipSign: true, forceRefresh: true, ct);
                var net = res.Table.Rows.Cast<System.Data.DataRow>().Where(r => (string)r["LineItem"] == "Net Income" && (string)r["RowKind"] == "GrandTotal").Sum(r => res.PeriodColumnNames.Sum(c => r[c] is decimal d ? d : 0m));
                if (table == 1500 && Math.Abs((double)net - tileNet) >= 0.01) failed.Add($"P5: the tile shows {tileNet:N2}, the GL P&L tab {net:N2}");
                foreach (System.Data.DataRow r in res.Table.Rows.Cast<System.Data.DataRow>().Where(r => (string)r["RowKind"] == "GrandTotal"))
                    _out.WriteLine($"    {r["RowKind"]} | {r["Section"]} (type {r["SectionGroupType"]}) | {r["LineGroupCode"]} {r["LineItem"]} | {res.PeriodColumnNames.Sum(c => r[c] is decimal d ? d : 0m):N2}");
            });
        await Part("Plain sum of the income statement accounts (4000-9999), 202601..202612, revenue positive", () =>
        {
            Print("org | 4xxx | 5xxx-9xxx | net", $"SELECT Org, {Money("CASE WHEN Account LIKE '4%' THEN -Amount ELSE 0 END")}, {Money("CASE WHEN Account NOT LIKE '4%' THEN -Amount ELSE 0 END")}, {Money("-Amount")} FROM {db}.GLSummary WHERE Period BETWEEN 202601 AND 202612 AND LEFT(LTRIM(Account),1) BETWEEN '4' AND '9' GROUP BY Org");
            return System.Threading.Tasks.Task.CompletedTask;
        });
        await Part("The detail groups that share accounts", () =>
        {
            Print("table | section | type | detail group | name | start | end", $@"SELECT gd.TableNo, pg.Description, pg.GroupType, gd.GLGroup, g.Description, gd.StartAccount, gd.EndAccount FROM {db}.GLGroupDetail gd JOIN {db}.GLGroup g ON g.Code = gd.GLGroup
LEFT JOIN {db}.GLParentDetail pd ON pd.TableNo = gd.TableNo AND pd.DetailGroupID = gd.GLGroup LEFT JOIN {db}.GLParentGroup pg ON pg.Code = pd.GLGroup WHERE gd.TableNo IN (1500, 1001, 1010) AND gd.GLGroup IN (41, 56, 68, 120) ORDER BY 1, 4, 2, 6");
            return System.Threading.Tasks.Task.CompletedTask;
        });
        await Part("Where invoiced and posted differ: the invoiced side by account against the posted columns", () =>
        {
            Print("sign of gap | active job | job-periods | jobs | fee 4001/4003 | reimb 4210/4220 | add-on 4240 | posted figure | BilledFee | Billed | Revenue | gap | periods where invoiced = Billed", $@"SELECT CASE WHEN i.Inv - p.Post > 0 THEN 'positive' ELSE 'negative' END, CASE WHEN UPPER(LTRIM(RTRIM(m.Status))) = 'A' THEN 'active' ELSE 'not active' END, COUNT(*), COUNT(DISTINCT i.WBS1), {Money("i.Fee")}, {Money("i.Reimb")}, {Money("i.AddOn")}, {Money("p.Post")}, {Money("p.BilledFee")}, {Money("p.Billed")}, {Money("p.Revenue")}, {Money("i.Inv - p.Post")}, SUM(CASE WHEN ABS(i.Inv - p.Billed) <= 0.01 THEN 1 ELSE 0 END)
FROM (SELECT WBS1, Period, SUM(-Amount) AS Inv, SUM(CASE WHEN LEFT(Account,4) IN ('4001','4003') THEN -Amount ELSE 0 END) AS Fee, SUM(CASE WHEN LEFT(Account,4) IN ('4210','4220') THEN -Amount ELSE 0 END) AS Reimb, SUM(CASE WHEN LEFT(Account,4) = '4240' THEN -Amount ELSE 0 END) AS AddOn FROM {db}.LedgerAR WHERE {RevenueIn} GROUP BY WBS1, Period) i
JOIN (SELECT WBS1, Period, SUM({Posted}) AS Post, SUM(COALESCE(BilledFee,0)) AS BilledFee, SUM(COALESCE(Billed,0)) AS Billed, SUM(COALESCE(Revenue,0)) AS Revenue FROM {db}.PRSummaryMain GROUP BY WBS1, Period) p ON p.WBS1 = i.WBS1 AND p.Period = i.Period
LEFT JOIN (SELECT WBS1, MAX(Status) AS Status FROM {db}.PR WHERE {Blank("WBS2")} AND {Blank("WBS3")} GROUP BY WBS1) m ON m.WBS1 = i.WBS1
WHERE ABS(i.Inv - p.Post) > 0.01 AND NOT {Overhead("i.WBS1")} GROUP BY CASE WHEN i.Inv - p.Post > 0 THEN 'positive' ELSE 'negative' END, CASE WHEN UPPER(LTRIM(RTRIM(m.Status))) = 'A' THEN 'active' ELSE 'not active' END");
            return System.Threading.Tasks.Task.CompletedTask;
        });
        Assert.True(failed.Count == 0, "NOT CHECKED: " + string.Join("; ", failed));
    }
}
