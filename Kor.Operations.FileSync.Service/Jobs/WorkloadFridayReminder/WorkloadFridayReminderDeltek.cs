#nullable enable
using System.Data;
using System.Data.Odbc;
using Kor.Operations.FileSync.Service.Jobs.Shared;
using Kor.Operations.FileSync.Service.Options;
using Microsoft.Extensions.Options;

namespace Kor.Operations.FileSync.Service.Jobs.WorkloadFridayReminder;

internal sealed record WorkloadReminderDeltekData(
    IReadOnlyList<HotListJob> Jobs,
    IReadOnlyList<DeltekEmployee> Employees);

// What the runner needs from Deltek. An interface so the runner's tests run without Deltek.
internal interface IWorkloadReminderDeltekReader
{
    Task<WorkloadReminderDeltekData> ReadAsync(WorkloadFridayReminderOptions opts, CancellationToken ct);
}

// Two read-only SELECTs over the service's one Deltek route (Jobs/Shared/DeltekOdbc, the DSN
// KorMapSync reads through).
//
// EVERY TABLE AND COLUMN HERE IS TAKEN FROM WORKING CODE IN THIS REPO, none is guessed
// (26 Nov 2026: a guessed em.Status shipped a report with 0 recipients):
//
//   PR.WBS1, PR.WBS2, PR.Status, PR.ProjMgr                      Kor.Operations.App/Financials/FinancialsService.cs
//   ProjectCustomTabFields.WBS1, .WBS2, .CustWatchlist,          LoadBaseProjectsSync (the SELECT, its two
//     .CustDraftingManager                                        joins and its WHERE)
//   EMMain.Employee, .FirstName, .LastName                       the same query's EMMain joins
//   EMMain.EMail                                                 Kor.Operations.Data/Deltek/DeltekKorStaffDirectoryAccessor.cs
//                                                                 GetActiveStaffAsync (selected unconditionally)
//   EMCompany.Employee, EMCompany.Status ('A' = active)          Kor.Operations.App/Compensation/CompensationService.cs
//                                                                 (LEFT JOIN EMCompany ec ... ec.Status) and the
//                                                                 required-column list in DeltekSchemaValidator.cs
//
// "Active employee" is EMCompany.Status, NOT EMMain.Status. Until 29 Nov 2026 the staff-directory
// accessor used EMMain.Status "if the column exists" and otherwise took everyone (board row 2462);
// it now applies this same EMCompany test.
internal sealed class WorkloadReminderDeltekReader : IWorkloadReminderDeltekReader
{
    // THE HOT LIST, exactly as the app's Workload Meeting shows it by default
    // (PmToolsViewModel._showWatchlistOnly = true -> FinancialsService.GetSnapshotAsync
    // watchlistOnly: true -> LoadBaseProjectsSync). These are that query's WHERE lines, verbatim;
    // WorkloadFridayReminderTests fails if FinancialsService stops containing any of them.
    internal static IReadOnlyList<string> HotListPredicates { get; } =
    [
        "(pr.WBS2 IS NULL OR LTRIM(RTRIM(pr.WBS2)) = '')",
        "AND UPPER(LTRIM(RTRIM(pr.Status))) IN ('A', 'ACTIVE')",
        "AND pr.WBS1 NOT LIKE '[A-Z]%'",
        "AND pr.WBS1 NOT LIKE '9[A-Z]%'",
        "AND pr.WBS1 NOT LIKE '99%'",
        "AND UPPER(LTRIM(RTRIM(pctf.CustWatchlist))) IN ('Y', 'YES', 'TRUE', '1')",
    ];

    // The app's join to the project-level custom fields row, verbatim from the same query.
    internal const string CustomFieldsJoin = "AND (pctf.WBS2 IS NULL OR LTRIM(RTRIM(pctf.WBS2)) = '')";

    private readonly FileSyncOptions _cfg;

    public WorkloadReminderDeltekReader(IOptions<FileSyncOptions> cfg)
    {
        _cfg = cfg.Value;
    }

    internal static string HotListSql(string catalog) => $@"
SELECT pr.WBS1, pr.ProjMgr, pctf.CustDraftingManager
FROM {catalog}.dbo.PR pr
LEFT JOIN {catalog}.dbo.ProjectCustomTabFields pctf
    ON pctf.WBS1 = pr.WBS1
   {CustomFieldsJoin}
WHERE
    {string.Join("\n    ", HotListPredicates)}
ORDER BY pr.WBS1";

    internal static string EmployeesSql(string catalog) => $@"
SELECT e.Employee, e.FirstName, e.LastName, e.EMail, ec.Status
FROM {catalog}.dbo.EMMain e
LEFT JOIN {catalog}.dbo.EMCompany ec ON ec.Employee = e.Employee
ORDER BY e.Employee";

    public async Task<WorkloadReminderDeltekData> ReadAsync(WorkloadFridayReminderOptions opts, CancellationToken ct)
    {
        // Fail fast and say exactly what is missing, the way KorMapSyncRunner does.
        var missing = new List<string>();
        if (string.IsNullOrWhiteSpace(_cfg.DeltekUser)) missing.Add("KOR_FILESYNC_DELTEKUSER");
        if (string.IsNullOrWhiteSpace(_cfg.DeltekPassword)) missing.Add("KOR_FILESYNC_DELTEKPASSWORD");
        if (missing.Count > 0)
            throw new InvalidOperationException("Missing configuration: " + string.Join(", ", missing) + ". Set as machine environment variables on KOR-APP01 and restart the service.");

        if (!DeltekOdbc.IsSafeCatalogName(opts.DeltekCatalog))
            throw new InvalidOperationException($"DeltekCatalog knob '{opts.DeltekCatalog}' is not a plain catalog name (letters, digits, underscore).");

        await using var con = new OdbcConnection(DeltekOdbc.BuildConnectionString(opts.DeltekDsn, _cfg.DeltekUser, _cfg.DeltekPassword));
        await con.OpenAsync(ct).ConfigureAwait(false);

        var jobs = new List<HotListJob>();
        await using (var cmd = con.CreateCommand())
        {
            cmd.CommandText = HotListSql(opts.DeltekCatalog);
            cmd.CommandTimeout = 300;
            await using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await r.ReadAsync(ct).ConfigureAwait(false))
            {
                var wbs1 = Str(r, 0);
                if (string.IsNullOrEmpty(wbs1)) continue;
                jobs.Add(new HotListJob(wbs1, Str(r, 1), Str(r, 2)));
            }
        }

        var employees = new List<DeltekEmployee>();
        await using (var cmd = con.CreateCommand())
        {
            cmd.CommandText = EmployeesSql(opts.DeltekCatalog);
            cmd.CommandTimeout = 300;
            await using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await r.ReadAsync(ct).ConfigureAwait(false))
            {
                var id = Str(r, 0);
                if (string.IsNullOrEmpty(id)) continue;
                employees.Add(new DeltekEmployee(id, Str(r, 1), Str(r, 2), Str(r, 3), Str(r, 4)));
            }
        }

        return new WorkloadReminderDeltekData(jobs, employees);
    }

    private static string? Str(IDataRecord r, int i)
        => r.IsDBNull(i) ? null : Convert.ToString(r.GetValue(i), System.Globalization.CultureInfo.InvariantCulture)?.Trim();
}
