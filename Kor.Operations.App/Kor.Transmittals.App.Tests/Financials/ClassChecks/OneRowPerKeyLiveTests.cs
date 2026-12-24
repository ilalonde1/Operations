#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Data;
using System.Data.Odbc;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Kor.Operations.App.Options;
using Kor.Operations.App.Tests.PMTools;
using Kor.Operations.Data;
using Kor.Operations.Financials;
using Kor.Operations.PMTools;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Xunit.Abstractions;

namespace Kor.Operations.App.Tests.Financials.ClassChecks;

/// <summary>
/// Class check C4 (board row 10469, office rule 11): EVERY QUERY RETURNS ONE ROW PER KEY IT CLAIMS - the LIVE half, one
/// test per key kind (invoice, WBS1, client, employee, GL line). With KOR_FINANCIALS_RENDER_LIVE=1 each test reads LIVE
/// Deltek, read-only, through the production loaders (ArFinancialsService.LoadAsync, FinancialsService.GetSnapshotAsync,
/// EmployeeAnalyticsService, GlProfitLossService, and the SQL CollectionsRepository.BuildOpenArSql builds), asserts no key
/// appears twice in the result, and reconciles the amount on each key to the same amount summed at the source table's
/// own grain (AR lines, LedgerAR IN lines, tkDetail lines) by a read-only reference query with NO join (so a join that
/// repeats a row, and a GROUP BY over a join that repeats a line, both show). Each test also prints how many keys hold
/// several rows in the multi-row source today (AR phases per invoice, EMCompany rows per employee, master rows per job,
/// overlapping GL ranges): where that is 0 the live check cannot go red for that join, and the offline checks named in
/// OneRowPerKeyQueryRegistryTests carry it. Without the variable each test returns at once (no Deltek on a build machine).
///
/// COMPARES: key uniqueness of every listed result; per-WBS1 AR total = AR lines; per-invoice AR total = firmwide AR;
/// per-client AR = the AR of the invoices billed to that client (D11); per-invoice original amount on the Collections
/// picker = LedgerAR IN lines (D47); per-employee hours = tkDetail lines. DOES NOT COMPARE: fee, billed, cost or GL
/// amounts against a source (GL sums are fin-c1's, D81), the Collections DB side of the picker (the active-case lookup,
/// D49, and the alert's case-link exclusion, D106, run only on the Mcp database, whose connection string lives only on
/// APP01), the screens' filters, or any query listed NOTREACHED in the registry. Same-class fault it would NOT catch:
/// D88, the team grouped by NAME - "no key twice" passes when two people share a name, because the key itself is wrong;
/// and any fan-out through a multi-row table that holds no duplicate in Deltek today.
/// </summary>
[Trait("Speed", "Slow")]
[Trait("Kind", "Live")]
public sealed class OneRowPerKeyLiveTests
{
    private const double Cents = 0.5;
    private readonly ITestOutputHelper _out;
    public OneRowPerKeyLiveTests(ITestOutputHelper output) => _out = output;

    private static bool Live => Environment.GetEnvironmentVariable("KOR_FINANCIALS_RENDER_LIVE") == "1";

    /// <summary>Second review 21 Dec, E3: the direct-labor query could not run at all, so Net Multiplier, Labor Margin and
    /// DSO were blank. Runs the service's own two reads; checks they load and are positive, not that they are right.</summary>
    [LiveFinancialsFact]
    public async Task FirmHealth_BothReadsRun()
    {
        var (sp, _, _, odbc, fin) = Deltek();
        using var _sp = sp;
        var h = await new FirmHealthService(odbc, fin).LoadAsync(CancellationToken.None);
        _out.WriteLine($"LIVE {DateTime.Now:yyyy-MM-dd HH:mm}: {h}");
        Assert.True(h.DataLoaded, "the billed or the direct-labor read failed (see the log)");
        Assert.True(h.NetMultiplier > 0);
    }

    [LiveFinancialsFact]
    public async Task PerInvoice_ArInvoiceRows_And_CollectionsPicker_HoldOneRowPerInvoice()
    {
        var (sp, factory, catalog, odbc, fin) = Deltek();
        using var _sp = sp;
        var ar = await new ArFinancialsService(odbc, fin).LoadAsync(CancellationToken.None);
        var asOf = DateTime.Today;
        var multiPhase = Scalar(factory, $"SELECT COUNT(*) FROM (SELECT WBS1, Invoice FROM [{catalog}].dbo.AR WHERE ABS(COALESCE(InvBalanceSourceCurrency,0)) > 0.004 GROUP BY WBS1, Invoice HAVING COUNT(*) > 1) x");
        _out.WriteLine($"LIVE {asOf:yyyy-MM-dd}: {ar.InvoiceRows.Count} AR invoice rows; open invoices on more than one AR phase row today: {multiPhase}");
        LiveReport.RequireSample("AR invoice rows", ar.InvoiceRows.Count, 20);

        // The key the AR drill claims since D61: (WBS1, Invoice, age bucket).
        var dupes = Repeats(ar.InvoiceRows, r => $"{r.Wbs1}|{r.Invoice}|{AgeBucket(r, asOf)}");
        Assert.True(dupes.Count == 0, "ArFinancialsService invoice rows repeat a (WBS1, invoice, age bucket): " + string.Join(", ", dupes.Take(20)));
        var sum = ar.InvoiceRows.Sum(r => r.Balance);
        Assert.True(Math.Abs(sum - ar.FirmwideOutstandingCadEquiv) < 1.0,
            $"invoice rows sum to {sum:N2} but the firmwide AR lines sum to {ar.FirmwideOutstandingCadEquiv:N2}");

        // D47: the Collections picker's Deltek query (the SQL BuildOpenArSql builds, run as the linked server runs it),
        // for the clients holding multi-phase open invoices (where a per-phase join would double) and the largest debtors.
        var build = typeof(Kor.Operations.Mcp.Collections.CollectionsRepository).GetMethod("BuildOpenArSql", BindingFlags.Public | BindingFlags.Static);
        Assert.True(build is not null, "D47: CollectionsRepository.BuildOpenArSql is not on this code, so the picker's Deltek query cannot be run live (NOT REACHED; the old code built it inline)");
        var clients = Strings(factory, $@"
SELECT TOP 12 ClientID FROM (
    SELECT LTRIM(RTRIM(ClientID)) AS ClientID, SUM(CASE WHEN n > 1 THEN 1 ELSE 0 END) AS Multi, SUM(Bal) AS Bal
    FROM (SELECT ClientID, WBS1, Invoice, COUNT(*) AS n, SUM(InvBalanceSourceCurrency) AS Bal FROM [{catalog}].dbo.AR
          WHERE ClientID IS NOT NULL AND LTRIM(RTRIM(ClientID)) <> '' GROUP BY ClientID, WBS1, Invoice) i
    WHERE Bal > 0 GROUP BY LTRIM(RTRIM(ClientID))) c
ORDER BY Multi DESC, Bal DESC");
        // The repository runs only IDs matching [A-Za-z0-9_-] (GetOpenArByClientAsync), and so does this.
        clients = clients.Where(c => System.Text.RegularExpressions.Regex.IsMatch(c, "^[A-Za-z0-9_-]+$")).ToList();
        LiveReport.RequireSample("clients with open AR", clients.Count, 3);
        var failures = new List<string>();
        var invoicesChecked = 0;
        foreach (var client in clients)
        {
            var sql = (string)build!.Invoke(null, new object?[] { client, null })!;   // the second is the day ages count to; null = today
            var rows = Rows(factory, InnerOpenQuery(sql));
            var reference = Rows(factory, $@"
SELECT WBS1, Invoice, ABS(SUM(Amount)) AS Original FROM [{catalog}].dbo.LedgerAR
WHERE TransType = 'IN' AND WBS1 + '|' + Invoice IN (SELECT WBS1 + '|' + Invoice FROM [{catalog}].dbo.AR WHERE ClientID = '{client}')
GROUP BY WBS1, Invoice").ToDictionary(r => Key(r["WBS1"], r["Invoice"]), r => Dbl(r["Original"]), StringComparer.OrdinalIgnoreCase);
            foreach (var d in Repeats(rows, r => Key(r["WBS1"], r["Invoice"]))) failures.Add($"{client} invoice {d} listed twice");
            foreach (var r in rows)
            {
                invoicesChecked++;
                var k = Key(r["WBS1"], r["Invoice"]);
                var shown = r["OriginalAmount"] is DBNull ? (double?)null : Dbl(r["OriginalAmount"]);
                var expected = reference.TryGetValue(k, out var e) ? e : (double?)null;
                if (shown.HasValue != expected.HasValue || (shown.HasValue && Math.Abs(shown.Value - expected!.Value) > Cents))
                    failures.Add($"D47 {client} {k}: original {shown?.ToString("N2", CultureInfo.InvariantCulture) ?? "blank"}, LedgerAR IN lines {expected?.ToString("N2", CultureInfo.InvariantCulture) ?? "none"}");
            }
        }
        _out.WriteLine($"Collections picker: {clients.Count} clients, {invoicesChecked} open invoices checked");
        LiveReport.RequireSample("open invoices checked on the Collections picker", invoicesChecked, 10);   // D99 (third review): clients alone could bring no row
        Assert.True(failures.Count == 0, $"{failures.Count} picker rows break one-row-per-invoice:\n  " + string.Join("\n  ", failures.Take(30)));
    }

    [LiveFinancialsFact]
    public async Task PerWbs1_ArProjectRows_And_SnapshotRows_HoldOneRowPerJob()
    {
        var (sp, factory, catalog, odbc, fin) = Deltek();
        using var _sp = sp;
        var ar = await new ArFinancialsService(odbc, fin).LoadAsync(CancellationToken.None);
        var wbs2Only = Scalar(factory, $"SELECT COUNT(*) FROM (SELECT WBS1 FROM [{catalog}].dbo.PR WHERE LTRIM(RTRIM(COALESCE(WBS2,''))) = '' GROUP BY WBS1 HAVING COUNT(*) > 1) x");
        var masters = Scalar(factory, $"SELECT COUNT(*) FROM (SELECT WBS1 FROM [{catalog}].dbo.PR WHERE LTRIM(RTRIM(COALESCE(WBS2,''))) = '' AND LTRIM(RTRIM(COALESCE(WBS3,''))) = '' GROUP BY WBS1 HAVING COUNT(*) > 1) x");
        var custom = Scalar(factory, $"SELECT COUNT(*) FROM (SELECT WBS1 FROM [{catalog}].dbo.ProjectCustomTabFields WHERE LTRIM(RTRIM(COALESCE(WBS2,''))) = '' AND LTRIM(RTRIM(COALESCE(WBS3,''))) = '' GROUP BY WBS1 HAVING COUNT(*) > 1) x");
        _out.WriteLine($"LIVE: {ar.ProjectRows.Count} AR project rows; jobs with more than one blank-WBS2 PR row today: {wbs2Only}; with more than one blank-WBS2-and-WBS3 PR row: {masters}; custom-field row: {custom}");
        LiveReport.RequireSample("AR project rows", ar.ProjectRows.Count, 20);
        // Every master join holds WBS2 and WBS3 blank (the known list in OneRowPerKeyQueryRegistryTests is empty since
        // 21 Dec, fin-r2d), so a job with two such rows (NULL beside blank) is the one case left that repeats lines.
        Assert.True(masters == 0 && custom == 0,
            $"{masters} jobs hold more than one blank-WBS2-and-WBS3 PR row and {custom} more than one such custom-field row: every master " +
            "join (WBS1, WBS2 blank, WBS3 blank) now repeats their lines (D101 mechanism)");

        var dupes = Repeats(ar.ProjectRows, r => r.Wbs1.Trim());
        Assert.True(dupes.Count == 0, "ArFinancialsService project rows repeat a WBS1: " + string.Join(", ", dupes.Take(20)));
        var reference = Rows(factory, $"SELECT WBS1, SUM(InvBalanceSourceCurrency) AS Bal FROM [{catalog}].dbo.AR WHERE ABS(COALESCE(InvBalanceSourceCurrency,0)) > 0.004 GROUP BY WBS1")
            .Where(r => r["WBS1"] is not DBNull && Convert.ToString(r["WBS1"], CultureInfo.InvariantCulture)!.Trim().Length > 0)
            .ToDictionary(r => Convert.ToString(r["WBS1"], CultureInfo.InvariantCulture)!.Trim(), r => Dbl(r["Bal"]), StringComparer.OrdinalIgnoreCase);
        var rate = ar.UsdToCadRate;
        var off = ar.ProjectRows
            .Select(r => (r.Wbs1, r.Total, Source: reference.TryGetValue(r.Wbs1.Trim(), out var s) ? s : 0.0))
            .Where(x => Math.Abs(x.Total - x.Source) > Cents && Math.Abs(x.Total - x.Source * rate) > Cents)
            .Select(x => $"{x.Wbs1}: AR row {x.Total:N2}, AR lines {x.Source:N2} (x{rate} = {x.Source * rate:N2})").ToList();
        Assert.True(off.Count == 0, $"{off.Count} AR project rows do not equal their AR lines (a repeated line):\n  " + string.Join("\n  ", off.Take(20)));

        // The other per-job lists the Financials and Executive screens show (each claims one row per WBS1).
        var util = await new UtilizationService(odbc, fin).LoadAsync(CancellationToken.None);
        // The names join the hours (23 Dec): every job has its name, and the rows still hold the headline's hours.
        var nameless = util.ProjectRows.Where(r => r.Wbs1 != UtilizationService.NoProjectWbs1 && r.ProjectName.Length == 0).Select(r => r.Wbs1).ToList();
        _out.WriteLine($"LIVE utilization rows: {util.ProjectRows.Count}, with no name {nameless.Count}, with no PM {util.ProjectRows.Count(r => r.Pm.Length == 0)}; hours {util.ProjectRows.Sum(r => r.TotalHours):N2} of {util.TotalHours:N2}");
        Assert.True(nameless.Count == 0, "utilization rows of a job with no name: " + string.Join(", ", nameless.Take(20)));
        Assert.Equal(util.TotalHours, util.ProjectRows.Sum(r => r.TotalHours), 1);
        var lists = new List<(string Name, IReadOnlyList<string> Wbs1)>
        {
            ("UtilizationService project rows", util.ProjectRows.Select(r => r.Wbs1).ToList()),
            ("BacklogService top projects", (await new BacklogService(odbc, fin).LoadAsync(CancellationToken.None)).TopProjects.Select(r => r.Wbs1).ToList()),
            ("ProjectAnalyticsService (Historical) project rows", new ProjectAnalyticsService(odbc, fin).LoadProjectRowsSync(CancellationToken.None).Select(r => r.Wbs1).ToList()),
        };
        foreach (var (name, wbs1) in lists)
        {
            _out.WriteLine($"LIVE {name}: {wbs1.Count}");
            var d = Repeats(wbs1, w => w.Trim());
            Assert.True(d.Count == 0, $"{name} repeat a WBS1: " + string.Join(", ", d.Take(20)));
        }

        var snapshot = await new FinancialsService(odbc, fin).GetSnapshotAsync(forceRefresh: true, CancellationToken.None, watchlistOnly: false);
        _out.WriteLine($"LIVE snapshot: {snapshot.Rows.Count} project rows, {snapshot.ClientRollups.Count} client rows");
        LiveReport.RequireSample("snapshot project rows", snapshot.Rows.Count, 20);
        var rowDupes = Repeats(snapshot.Rows, r => r.Wbs1.Trim());
        Assert.True(rowDupes.Count == 0, "Financials snapshot rows repeat a WBS1 (D101 class): " + string.Join(", ", rowDupes.Take(20)));
    }

    [LiveFinancialsFact]
    public async Task PerClient_ClientRollups_HoldOneRowPerClient_AndTheArOfTheirOwnInvoices()
    {
        var (sp, factory, catalog, odbc, fin) = Deltek();
        using var _sp = sp;
        var twoClients = Scalar(factory, $"SELECT COUNT(*) FROM (SELECT WBS1 FROM [{catalog}].dbo.AR WHERE ABS(COALESCE(InvBalanceSourceCurrency,0)) > 0.004 AND LTRIM(RTRIM(COALESCE(ClientID,''))) <> '' GROUP BY WBS1 HAVING COUNT(DISTINCT LTRIM(RTRIM(ClientID))) > 1) x");
        var snapshot = await new FinancialsService(odbc, fin).GetSnapshotAsync(forceRefresh: true, CancellationToken.None, watchlistOnly: true);
        var ar = await new ArFinancialsService(odbc, fin).LoadAsync(CancellationToken.None);
        var rolls = snapshot.ClientRollups;
        _out.WriteLine($"LIVE: {rolls.Count} client rows; jobs whose open AR is billed to more than one client today: {twoClients}");
        LiveReport.RequireSample("client rows", rolls.Count, 20);

        var dupes = Repeats(rolls, r => r.ClientId.Trim());
        Assert.True(dupes.Count == 0, "client rows repeat a client: " + string.Join(", ", dupes.Take(20)));

        // The job's owner (fee attribution) is the client row that lists it as its own project. D11: a receivable follows
        // the invoice's client; an invoice with no client stays with the owner.
        var receivableOnly = typeof(ClientProjectRow).GetProperty("IsReceivableOnly");
        var owners = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var twoOwners = new List<string>();
        foreach (var roll in rolls)
            foreach (var p in roll.Projects.Where(p => receivableOnly?.GetValue(p) is not true))
            {
                if (owners.TryGetValue(p.Wbs1, out var o) && !string.Equals(o, roll.ClientId, StringComparison.OrdinalIgnoreCase)) twoOwners.Add($"{p.Wbs1} ({o}, {roll.ClientId})");
                owners[p.Wbs1] = roll.ClientId;
            }
        Assert.True(twoOwners.Count == 0, "jobs listed as their own project by two clients: " + string.Join(", ", twoOwners.Take(20)));

        var expected = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        var jobsByClient = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var inv in ar.InvoiceRows)
        {
            if (!owners.TryGetValue(inv.Wbs1.Trim(), out var owner)) continue;
            var client = inv.ClientId.Trim().Length > 0 ? inv.ClientId.Trim() : owner;
            expected[client] = (expected.TryGetValue(client, out var e) ? e : 0.0) + inv.Balance;
            if (!jobsByClient.TryGetValue(client, out var jobs)) jobsByClient[client] = jobs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            jobs.Add(inv.Wbs1.Trim());
        }
        var actual = rolls.ToDictionary(r => r.ClientId.Trim(), r => r.Outstanding, StringComparer.OrdinalIgnoreCase);
        var off = expected.Keys.Union(actual.Keys, StringComparer.OrdinalIgnoreCase)
            .Select(c => (Client: c, Shown: actual.TryGetValue(c, out var a) ? a : 0.0, Own: expected.TryGetValue(c, out var x) ? x : 0.0))
            .Where(x => Math.Abs(x.Shown - x.Own) > 1.0)
            .OrderByDescending(x => Math.Abs(x.Shown - x.Own))
            .Select(x => $"D11 client {x.Client}: shown {x.Shown:N2}, its own invoices {x.Own:N2} (jobs {string.Join(" ", jobsByClient.TryGetValue(x.Client, out var j) ? j.OrderBy(w => w) : Enumerable.Empty<string>())})")
            .ToList();
        _out.WriteLine($"{expected.Count} clients with open AR on their invoices; {off.Count} differ");
        Assert.True(off.Count == 0, $"{off.Count} client rows do not carry the AR of the invoices billed to them (D11: AR summed per WBS1 under one client):\n  " + string.Join("\n  ", off.Take(20)));
    }

    [LiveFinancialsFact]
    public void PerEmployee_RatesAndHours_HoldOneRowPerEmployee_AndTheirOwnHours()
    {
        var (sp, factory, catalog, odbc, _) = Deltek();
        using var _sp = sp;
        var twoRows = Scalar(factory, $"SELECT COUNT(*) FROM (SELECT Employee FROM [{catalog}].dbo.EMCompany GROUP BY Employee HAVING COUNT(*) > 1) x");
        var service = new EmployeeAnalyticsService(odbc);
        var rates = service.LoadEmployeeRatesSync(CancellationToken.None);
        var hours = service.LoadEmployeeProjectHoursSync(CancellationToken.None);
        _out.WriteLine($"LIVE: {rates.Count} rate rows, {hours.Count} employee-project rows; employees with more than one EMCompany row today: {twoRows} (D30/D40/D57/D58/D19 cannot go red live while this is 0)");
        LiveReport.RequireSample("employee rates", rates.Count, 10);
        LiveReport.RequireSample("employee hour rows", hours.Count, 50);

        var rateDupes = Repeats(rates, r => r.EmployeeId.Trim());
        Assert.True(rateDupes.Count == 0, "employee rates repeat an employee (D19/D30): " + string.Join(", ", rateDupes.Take(20)));
        var hourDupes = Repeats(hours, r => $"{r.SourceEmployeeId.Trim()}|{r.Wbs1.Trim()}");
        Assert.True(hourDupes.Count == 0, "employee hours repeat an (employee, job): " + string.Join(", ", hourDupes.Take(20)));

        var reference = Rows(factory, $@"
SELECT Employee, SUM(COALESCE(RegHrs,0)+COALESCE(OvtHrs,0)+COALESCE(SpecialOvtHrs,0)) AS Hrs FROM [{catalog}].dbo.tkDetail
WHERE Employee IS NOT NULL AND TransDate < DATEADD(day, 1, CAST(GETDATE() AS date)) AND COALESCE(LineItemApprovalStatus,'') <> 'R'
GROUP BY Employee").ToDictionary(r => Convert.ToString(r["Employee"], CultureInfo.InvariantCulture)!.Trim(), r => Dbl(r["Hrs"]), StringComparer.OrdinalIgnoreCase);
        var off = hours.GroupBy(h => h.SourceEmployeeId.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g => (Id: g.Key, Shown: g.Sum(h => h.TotalHrs), Lines: reference.TryGetValue(g.Key, out var s) ? s : 0.0))
            .Where(x => Math.Abs(x.Shown - x.Lines) > 0.01)
            .Select(x => $"{x.Id}: hours {x.Shown:N2}, tkDetail lines {x.Lines:N2}").ToList();
        Assert.True(off.Count == 0, $"{off.Count} employees' hours do not equal their timesheet lines (a repeated line - D30 class - or a different population of lines, e.g. future-dated time):\n  " + string.Join("\n  ", off.Take(20)));
    }

    [LiveFinancialsFact]
    public async Task PerGlLine_ProfitAndLossDetail_HoldsOneRowPerLineGroup()
    {
        var (sp, factory, catalog, odbc, fin) = Deltek();
        using var _sp = sp;
        var service = new GlProfitLossService(odbc, fin);
        var tables = await service.GetTablesAsync(CancellationToken.None);
        LiveReport.RequireSample("GL tables", tables.Count, 1);
        var pick = typeof(GlProfitLossPresenter).GetMethod("PickBestDefaultTable", BindingFlags.NonPublic | BindingFlags.Static);
        var table = (pick?.Invoke(null, new object[] { new ObservableCollection<GlTableInfo>(tables) }) as GlTableInfo) ?? tables[0];
        var overlaps = Scalar(factory, $@"
SELECT COUNT(*) FROM [{catalog}].dbo.GLGroupDetail a JOIN [{catalog}].dbo.GLGroupDetail b
  ON a.TableNo = b.TableNo AND a.GLGroup = b.GLGroup AND (a.StartAccount < b.StartAccount OR (a.StartAccount = b.StartAccount AND a.EndAccount < b.EndAccount))
 AND a.EndAccount >= b.StartAccount
WHERE a.TableNo = {table.TableNo}");
        var today = DateTime.Today;
        var from = new DateTime(today.Year, today.Month, 1).AddMonths(-12);
        var result = await service.BuildProfitLossAsync(table.TableNo, from, today, null, false, true, CancellationToken.None);
        var detail = result.Table.Rows.Cast<DataRow>().Where(r => string.Equals(Convert.ToString(r["RowKind"], CultureInfo.InvariantCulture), "Detail", StringComparison.Ordinal)).ToList();
        _out.WriteLine($"LIVE GL table {table.TableNo} '{table.TableName}' {from:yyyy-MM}..{today:yyyy-MM}: {detail.Count} detail lines; overlapping account ranges inside one group today: {overlaps}");
        LiveReport.RequireSample("GL detail lines", detail.Count, 5);
        var dupes = Repeats(detail, r => $"{r["Section"]}|{r["LineGroupCode"]}");
        Assert.True(dupes.Count == 0, "P&L detail repeats a (section, line group): " + string.Join(", ", dupes.Take(20)));
    }

    /// <summary>
    /// The DIFFERENTIAL for the master joins (row 10464, fin-r2d): holding WBS3 blank beside WBS2 blank must change no
    /// result while Deltek holds no job with a second master row (PerWbs1 asserts there is none). With KOR_FIN_FINGERPRINT
    /// set to a file path, the first run writes the results of every loader whose SQL holds such a join (rounded to the
    /// cent, one line per loader) and the next run compares and fails on any line that differs.
    /// COMPARES: every field of ArFinancialsService.LoadAsync, BacklogService.LoadAsync (its PM
    /// names: the one BuildEmployeeDisplay since fin-r2d item 2), RecentBilledService.LoadAsync,
    /// BilledFinancialsService.LoadPartnerBilledRevenueByPeriodAsync (periods 202401..202612), RevenueLoader.Load (snapshot
    /// jobs), ProjectAnalyticsService.LoadProjectRowsSync, the snapshot's client rollups, and the Collections picker's Deltek
    /// rows for 12 clients, each list as a set. DOES NOT COMPARE: the order of rows (tied rows reorder with the plan); the PMTools window code-behind queries (CalendarHeatmapPanel,
    /// StaffHoursDetailWindow, StaffUtilizationWindow) or ArAgingRule (Mcp database), which no test reaches. A same-class
    /// fault it would NOT catch: a fix that changes a result only when a job has two master rows (none today), since both
    /// runs then read the same rows; and Deltek data that changes between the two runs shows as a difference.
    /// </summary>
    [Fact]
    public async Task MasterJoins_Fingerprint_IsUnchangedBetweenRuns()
    {
        var path = Environment.GetEnvironmentVariable("KOR_FIN_FINGERPRINT");
        if (!Live || string.IsNullOrWhiteSpace(path)) return;
        var (sp, factory, _, odbc, fin) = Deltek();
        using var _sp = sp;
        var json = new System.Text.Json.JsonSerializerOptions { IncludeFields = true, ReferenceHandler = System.Text.Json.Serialization.ReferenceHandler.IgnoreCycles };
        json.Converters.Add(new CentsConverter());
        var lines = new List<string>();
        // Rows are compared as a set: tied rows of an ORDER BY come back in another order when the plan changes (seen
        // 21 Dec: AR invoices with equal days past due, Historical jobs with equal fee), which is not a different result.
        void Add(string name, object? value) => lines.Add(name + " " + Canonical(System.Text.Json.JsonSerializer.SerializeToNode(value, json))?.ToJsonString());

        Add("ArFinancialsService.LoadAsync", await new ArFinancialsService(odbc, fin).LoadAsync(CancellationToken.None));
        Add("BacklogService.LoadAsync", await new BacklogService(odbc, fin).LoadAsync(CancellationToken.None));
        Add("RecentBilledService.LoadAsync",await new RecentBilledService(odbc, fin).LoadAsync(CancellationToken.None));
        Add("BilledFinancialsService.LoadPartnerBilledRevenueByPeriodAsync", await new BilledFinancialsService(odbc, fin).LoadPartnerBilledRevenueByPeriodAsync(202401, 202612, CancellationToken.None));
        Add("ProjectAnalyticsService.LoadProjectRowsSync", new ProjectAnalyticsService(odbc, fin).LoadProjectRowsSync(CancellationToken.None));
        var snapshot = await new FinancialsService(odbc, fin).GetSnapshotAsync(forceRefresh: true, CancellationToken.None, watchlistOnly: false);
        Add("FinancialsService.ClientRollups", snapshot.ClientRollups);
        var jobs = snapshot.Rows.Select(r => r.Wbs1.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(w => w, StringComparer.Ordinal).ToList();
        using (var cn = factory.Create())
        {
            cn.Open();
            var revenue = Kor.Operations.Financials.Loaders.RevenueLoader.Load(cn, jobs, Kor.Operations.Financials.FxRates.FixedForTests(1.36), CancellationToken.None, odbc.Catalog);
            Add("RevenueLoader.Load", revenue);
        }
        var clients = Strings(factory, $"SELECT TOP 12 LTRIM(RTRIM(ClientID)) FROM [{DeltekCatalogValidator.ResolveCatalog(odbc.Catalog)}].dbo.AR WHERE ABS(COALESCE(InvBalanceSourceCurrency,0)) > 0.004 AND ClientID IS NOT NULL GROUP BY LTRIM(RTRIM(ClientID)) ORDER BY SUM(InvBalanceSourceCurrency) DESC")
            .Where(c => System.Text.RegularExpressions.Regex.IsMatch(c, "^[A-Za-z0-9_-]+$")).ToList();
        foreach (var c in clients)
            Add("CollectionsRepository.BuildOpenArSql " + c,
                Rows(factory, InnerOpenQuery(Kor.Operations.Mcp.Collections.CollectionsRepository.BuildOpenArSql(c)))
                    .Select(r => string.Join("|", r.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Key + "=" + (kv.Value is double or decimal or float ? Math.Round(Convert.ToDouble(kv.Value, CultureInfo.InvariantCulture), 2).ToString("F2", CultureInfo.InvariantCulture) : Convert.ToString(kv.Value, CultureInfo.InvariantCulture)))))
                    .OrderBy(s => s, StringComparer.Ordinal).ToList());

        foreach (var l in lines) _out.WriteLine($"{l.Substring(0, l.IndexOf(' '))}: {l.Length} chars");
        if (!System.IO.File.Exists(path))
        {
            System.IO.File.WriteAllLines(path, lines);
            _out.WriteLine($"fingerprint written: {lines.Count} loaders -> {path}");
            return;
        }
        var before = System.IO.File.ReadAllLines(path);
        System.IO.File.WriteAllLines(path + ".now", lines);
        var diff = lines.Zip(before, (now, was) => (now, was)).Where(x => x.now != x.was).Select(x => x.now.Substring(0, x.now.IndexOf(' '))).ToList();
        if (before.Length != lines.Count) diff.Add($"{before.Length} lines before, {lines.Count} now");
        _out.WriteLine($"fingerprint compared: {lines.Count} loaders, {diff.Count} differ");
        Assert.True(diff.Count == 0, "results differ from the fingerprint in " + path + " (this run: " + path + ".now):\n  " + string.Join("\n  ", diff));
    }

    private static System.Text.Json.Nodes.JsonNode? Canonical(System.Text.Json.Nodes.JsonNode? node)
    {
        switch (node)
        {
            case System.Text.Json.Nodes.JsonArray a:
                var items = a.Select(i => Canonical(i?.DeepClone())).Select(i => (Text: i?.ToJsonString() ?? "null", Node: i)).OrderBy(x => x.Text, StringComparer.Ordinal).ToList();
                return new System.Text.Json.Nodes.JsonArray(items.Select(x => x.Node).ToArray());
            case System.Text.Json.Nodes.JsonObject o:
                var copy = new System.Text.Json.Nodes.JsonObject();
                foreach (var kv in o) copy[kv.Key] = Canonical(kv.Value?.DeepClone());
                return copy;
            default:
                return node;
        }
    }

    private sealed class CentsConverter : System.Text.Json.Serialization.JsonConverter<double>
    {
        public override double Read(ref System.Text.Json.Utf8JsonReader reader, Type typeToConvert, System.Text.Json.JsonSerializerOptions options) => reader.GetDouble();
        public override void Write(System.Text.Json.Utf8JsonWriter writer, double value, System.Text.Json.JsonSerializerOptions options)
            => writer.WriteStringValue(double.IsFinite(value) ? Math.Round(value, 2).ToString("F2", CultureInfo.InvariantCulture) : value.ToString(CultureInfo.InvariantCulture));
    }

    // ---- helpers (live reads only; nothing here writes) ----

    private static (ServiceProvider Sp, VpOdbcDsnFactory Factory, string Catalog, DeltekOdbcOptions Odbc, FinancialsOptions Fin) Deltek()
    {
        var sp = InspectionsWindowRenderTests.BuiltAppServices();
        var factory = sp.GetRequiredService<VpOdbcDsnFactory>();
        var odbc = sp.GetRequiredService<DeltekOdbcOptions>();
        var fin = sp.GetService<FinancialsOptions>() ?? new FinancialsOptions();
        return (sp, factory, DeltekCatalogValidator.ResolveCatalog(odbc.Catalog), odbc, fin);
    }

    /// <summary>The SQL the linked server runs: the OPENQUERY text of the picker's query, quotes un-doubled.</summary>
    private static string InnerOpenQuery(string sql)
    {
        const string open = "OPENQUERY([DELTEK_VP], '";
        var start = sql.IndexOf(open, StringComparison.Ordinal);
        var end = sql.IndexOf("') AS t", StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start, "the picker query has no OPENQUERY([DELTEK_VP], '...') AS t");
        return sql.Substring(start + open.Length, end - start - open.Length).Replace("''", "'");
    }

    private static string AgeBucket(ArInvoiceOutstandingRow r, DateTime asOf)
    {
        var anchor = r.DueDate ?? r.InvoiceDate;
        if (!anchor.HasValue) return "undated";
        var days = (int)(asOf.Date - anchor.Value.Date).TotalDays;
        return days <= 30 ? "0-30" : days <= 60 ? "31-60" : days <= 90 ? "61-90" : "90+";
    }

    private static List<string> Repeats<T>(IEnumerable<T> rows, Func<T, string> key)
        => rows.GroupBy(key, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => $"{g.Key} x{g.Count()}").ToList();

    private static string Key(object wbs1, object invoice)
        => $"{Convert.ToString(wbs1, CultureInfo.InvariantCulture)?.Trim()}|{Convert.ToString(invoice, CultureInfo.InvariantCulture)?.Trim()}";

    private static double Dbl(object v) => v is DBNull ? 0.0 : Convert.ToDouble(v, CultureInfo.InvariantCulture);

    private static List<Dictionary<string, object>> Rows(VpOdbcDsnFactory factory, string sql)
    {
        using var cn = factory.Create();
        cn.Open();
        using var cmd = cn.CreateCommand();
        cmd.CommandTimeout = 300;
        cmd.CommandText = sql;
        using var r = cmd.ExecuteReader();
        var rows = new List<Dictionary<string, object>>();
        while (r.Read())
        {
            var row = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < r.FieldCount; i++) row[r.GetName(i)] = r.GetValue(i);
            rows.Add(row);
        }
        return rows;
    }

    private static long Scalar(VpOdbcDsnFactory factory, string sql)
        => Convert.ToInt64(Rows(factory, sql).Single().Values.Single(), CultureInfo.InvariantCulture);

    private static List<string> Strings(VpOdbcDsnFactory factory, string sql)
        => Rows(factory, sql).Select(r => Convert.ToString(r.Values.First(), CultureInfo.InvariantCulture)!.Trim()).Where(s => s.Length > 0).ToList();
}

/// <summary>
/// Class check K13 (third Codex review, 23 Dec 2026, office rule 11): A LIVE TEST MUST FAIL ON A SAMPLE OF NOTHING. A source scan, run
/// offline: every test marked [LiveFinancialsFact] says how much it needs to have read (LiveReport.RequireSample or RequireVaried), or
/// is filed in <see cref="WithoutASample"/>. A new live test with neither fails here.
/// COMPARES: that the call stands between the test's attribute and the next test's (a helper written after the test is read as part of it).
/// DOES NOT COMPARE: whether the number asked for is enough, whether it is asked
/// of the thing the test is about, or the offline tests (each of those needs the change that turns it red shown by hand; the review's
/// evidence file has them for D30, D32, D98 and 3-1). A same-class fault it would NOT catch: a call on the clients read when it is
/// their invoices that are compared, which is what D99 was. CLOSED IN OTHER PACKAGES of the same review: D59 and D69 (package 1), D45
/// and D100 (package 5): offline tests, which this scan does not read.
/// </summary>
public sealed class LiveTestsRequireASampleTests
{
    private const string NotReviewed = "makes no such call; filed as found on 23 Dec 2026, not reviewed by package 6";

    /// <summary>The live tests that call neither: file::test => why it stands.</summary>
    private static readonly IReadOnlyDictionary<string, string> WithoutASample = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["OneRowPerKeyLiveTests.cs::FirmHealth_BothReadsRun"] = "reads two figures, not a list, and asserts they loaded and are above zero",
        ["HistoricalEmployeeSummaryLiveTests.cs::LiveTrendAndConsistency"] = "asserts that a noise band exists, which takes 5 or more people",
        ["HistoricalEmployeeSummaryLiveTests.cs::LiveReviewSheet"] = "writes the sheet of one person named by KOR_GRADE_PERSON, and asserts a file came out",
        ["CodexDataQuestionsLiveTests.cs::LiveAnswers"] = NotReviewed,
        ["CodexDataQuestionsLiveTests.cs::LiveScreenFigures"] = NotReviewed,
        ["Round3WordsTests.cs::Live_Q6_TheGlIncomeAccountsBehindTheRevenueTile_ByAccount"] = NotReviewed,
        ["DrillSumsToParentTests.cs::LiveGlPnl_AnAccountOnNoStatementLine_EqualsItsDrill"] = NotReviewed,
        ["DrillSumsToParentTests.cs::LiveGlPnl_TheRunningMonth_EveryCellIsItsLedgerRowsUpToAPostingRun"] = NotReviewed,
        ["DrillSumsToParentTests.cs::D84_LiveBilledReconciliation_CoversTheMonthsSelected"] = NotReviewed,
        ["DalerDeckTests.cs::PartnerBillingsAndCash_AgainstTheDeck"] = NotReviewed,
        ["DeltekProofLiveTests.cs::S1_Overview"] = NotReviewed,
        ["DeltekProofLiveTests.cs::S2_ExecutiveSummary"] = NotReviewed,
        ["DeltekProofLiveTests.cs::S3_BilledAndGlProfitAndLoss"] = NotReviewed,
        ["DeltekProofLiveTests.cs::S4_Clients"] = NotReviewed,
        ["DeltekProofLiveTests.cs::S5_Forecast"] = NotReviewed,
        ["DeltekProofLiveTests.cs::S6_PartnerFinancials"] = NotReviewed,
        ["DeltekProofLiveTests.cs::S7_Collections"] = NotReviewed,
        ["DeltekProofLiveTests.cs::S8_StaffAndPmTools"] = NotReviewed,
        ["DeltekProofLiveTests.cs::S9_Analytics"] = NotReviewed,
        ["DeltekProofLiveTests.cs::P7_ManagerScoresThreeWays"] = NotReviewed,
        ["DeltekProofLiveTests.cs::P9_StaffReasonsThatChanged"] = NotReviewed,
        ["DeltekProofLiveTests.cs::P10_TheBadDebtNote_IsWhatTheLedgerHolds"] = NotReviewed,
        ["R2LeavingDateProbeTests.cs::ColumnsThatCouldHoldALeavingDate"] = NotReviewed,
        ["R2LeavingDateProbeTests.cs::LeavingDatesOfThePeopleOnTheList_ComparedWithThePeriods"] = NotReviewed,
        ["MeetingJobNamesLiveTests.cs::EveryJobSeenWithoutAName_HasOneInDeltek"] = NotReviewed,
    };

    /// <summary>The live tests in one file's text, each with whether it asks for a sample.</summary>
    internal static IEnumerable<(string Test, bool Asks)> LiveTests(string source)
    {
        var parts = System.Text.RegularExpressions.Regex.Split(source, @"(?=^[ \t]*\[(?:LiveFinancialsFact|Fact|Theory)\b)", System.Text.RegularExpressions.RegexOptions.Multiline);
        foreach (var part in parts.Where(p => p.TrimStart().StartsWith("[LiveFinancialsFact", StringComparison.Ordinal)))
        {
            var name = System.Text.RegularExpressions.Regex.Match(part, @"public\s+(?:async\s+)?[\w\.]+\s+(\w+)\s*\(").Groups[1].Value;
            yield return (name, part.Contains("LiveReport.RequireSample(", StringComparison.Ordinal) || part.Contains("LiveReport.RequireVaried(", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void EveryLiveTest_AsksForASample_OrIsFiled()
    {
        var root = System.IO.Path.Combine(XamlStaticResourceOrderTests.GetRepoRoot(), "Kor.Operations.App", "Kor.Transmittals.App.Tests");
        var all = System.IO.Directory.EnumerateFiles(root, "*.cs", System.IO.SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{System.IO.Path.DirectorySeparatorChar}obj{System.IO.Path.DirectorySeparatorChar}", StringComparison.Ordinal) && !f.Contains($"{System.IO.Path.DirectorySeparatorChar}bin{System.IO.Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .SelectMany(f => LiveTests(System.IO.File.ReadAllText(f)).Select(t => (Key: System.IO.Path.GetFileName(f) + "::" + t.Test, t.Asks))).ToList();
        Assert.True(all.Count >= 40, $"only {all.Count} live tests found: the scan no longer reads them");
        var silent = all.Where(t => !t.Asks).Select(t => t.Key).ToHashSet(StringComparer.Ordinal);
        var unfiled = silent.Where(k => !WithoutASample.ContainsKey(k)).ToList();
        var stale = WithoutASample.Keys.Where(k => !silent.Contains(k)).ToList();
        Assert.True(unfiled.Count == 0 && stale.Count == 0,
            $"{all.Count} live tests, {silent.Count} without a sample check.\nNOT FILED: {string.Join(", ", unfiled)}\nFILED BUT GONE OR FIXED: {string.Join(", ", stale)}");
    }

    [Fact]
    public void TheScan_SeesALiveTestWithoutASample()
    {
        const string source = "class X {\n    [LiveFinancialsFact]\n    public async Task A() { Assert.Empty(rows); }\n    [LiveFinancialsFact]\n    public void B() { LiveReport.RequireSample(\"r\", n, 3); }\n    [Fact]\n    public void C() { }\n}";
        Assert.Equal(new[] { ("A", false), ("B", true) }, LiveTests(source));
    }
}
