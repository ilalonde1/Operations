#nullable enable
using System.Data;
using System.Data.Odbc;
using System.Globalization;
using Kor.Operations.App.Options;
using Kor.Operations.Data;
using Kor.Operations.Financials;
using static Kor.Operations.Data.DataReaderHelpers;
using static Kor.Operations.Financials.LaborCodes;

namespace Kor.Operations.PMTools;

public sealed class EmployeeAnalyticsService
{
    private readonly DeltekOdbcOptions _opts;
    private readonly string _catalog;

    public EmployeeAnalyticsService(DeltekOdbcOptions opts)
    {
        _opts = opts ?? throw new ArgumentNullException(nameof(opts));
        _catalog = DeltekCatalogValidator.ResolveCatalog(opts.Catalog);
    }

    /// <summary>The hours with no approved earlier-ID links (each Deltek ID stands for itself).</summary>
    public List<EmployeeProjectHours> LoadEmployeeProjectHoursSync(CancellationToken ct)
        => LoadEmployeeProjectHoursSync(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase), ct);

    /// <summary>
    /// Hours per Deltek ID and project, for EVERY ID with time (current or not).
    /// D29 (Codex 20 Dec; Ian 20 Dec #157824: "Approved list, names only suggest"): an earlier ID is counted as a current
    /// person ONLY through <paramref name="approvedLinks"/> (old ID -> current ID, a list Ian approves). It used to be
    /// folded by first and last name, which could merge two different people and miss a renamed one; the name match
    /// now only proposes links (<see cref="SuggestLinksSync"/>).
    /// D30: EMCompany is read once per ID (it used to be joined straight to every time row, so two company rows doubled
    /// the hours), and former staff's hours are read too: they count in each job's team, so a current person's share
    /// of a job is their real share, but only current staff (or IDs linked to them) are graded (IsGradable).
    /// D31: nothing dated after today counts.
    /// </summary>
    public List<EmployeeProjectHours> LoadEmployeeProjectHoursSync(IReadOnlyDictionary<string, string> approvedLinks, CancellationToken ct)
    {
        using var cn = CreateConnection();
        cn.Open();
        var activeIds = LoadEmployeeIds(cn, ct).Where(i => i.IsActive).Select(i => i.EmployeeId).ToList();

        using var cmd = cn.CreateCommand();
        cmd.CommandTimeout = SqlTimeouts.Batch;
        // The review period the grade is computed on (row 10365); a whole number of months, written into the SQL.
        var recent = $"t.TransDate >= DATEADD(month, -{EmployeePerformanceService.ReviewWindowMonths}, {JobCostSql.Today(DateTime.Today)})";
        var isLeave = EmployeePerformanceService.IsLeaveSql("t");
        cmd.CommandText = $@"
SELECT
    t.Employee,
    e.FirstName,
    e.LastName,
    t.WBS1,
    SUM(CASE WHEN t.LaborCode IN ({Engineering}, {Checking}) THEN COALESCE(t.RegHrs,0)+COALESCE(t.OvtHrs,0)+COALESCE(t.SpecialOvtHrs,0) ELSE 0 END) AS EngHrs,
    SUM(CASE WHEN t.LaborCode = {Drafting} THEN COALESCE(t.RegHrs,0)+COALESCE(t.OvtHrs,0)+COALESCE(t.SpecialOvtHrs,0) ELSE 0 END) AS DraftHrs,
    SUM(CASE WHEN t.LaborCode NOT IN ({Admin}, {NonBillable})
              AND t.WBS1 NOT LIKE '[A-Z]%'
              AND t.WBS1 NOT LIKE '9[A-Z]%'
              AND t.WBS1 NOT LIKE '99%'
             THEN COALESCE(t.RegHrs,0)+COALESCE(t.OvtHrs,0)+COALESCE(t.SpecialOvtHrs,0) ELSE 0 END) AS BillableHrs,
    SUM(COALESCE(t.RegHrs,0)+COALESCE(t.OvtHrs,0)+COALESCE(t.SpecialOvtHrs,0)) AS TotalHrs,
    MIN(ec.HireDate) AS HireDate,
    SUM(CASE WHEN {recent} AND t.LaborCode IN ({Engineering}, {Checking}) THEN COALESCE(t.RegHrs,0)+COALESCE(t.OvtHrs,0)+COALESCE(t.SpecialOvtHrs,0) ELSE 0 END) AS RecentEngHrs,
    SUM(CASE WHEN {recent} AND t.LaborCode = {Drafting} THEN COALESCE(t.RegHrs,0)+COALESCE(t.OvtHrs,0)+COALESCE(t.SpecialOvtHrs,0) ELSE 0 END) AS RecentDraftHrs,
    SUM(CASE WHEN {recent} AND t.LaborCode NOT IN ({Admin}, {NonBillable})
              AND t.WBS1 NOT LIKE '[A-Z]%'
              AND t.WBS1 NOT LIKE '9[A-Z]%'
              AND t.WBS1 NOT LIKE '99%'
             THEN COALESCE(t.RegHrs,0)+COALESCE(t.OvtHrs,0)+COALESCE(t.SpecialOvtHrs,0) ELSE 0 END) AS RecentBillableHrs,
    SUM(CASE WHEN {recent} THEN COALESCE(t.RegHrs,0)+COALESCE(t.OvtHrs,0)+COALESCE(t.SpecialOvtHrs,0) ELSE 0 END) AS RecentTotalHrs,
    SUM(CASE WHEN {recent} AND {isLeave} THEN COALESCE(t.RegHrs,0)+COALESCE(t.OvtHrs,0)+COALESCE(t.SpecialOvtHrs,0) ELSE 0 END) AS RecentLeaveHrs,
    MAX(pr.Name) AS Wbs1Name,
    SUM(CASE WHEN {isLeave} THEN COALESCE(t.RegHrs,0)+COALESCE(t.OvtHrs,0)+COALESCE(t.SpecialOvtHrs,0) ELSE 0 END) AS LeaveHrs,
    MAX(COALESCE(ec.IsActive, -1)) AS IsActive -- 1 active, 0 not, -1 no status in Deltek (3-4a: it was read as active)
FROM [{_catalog}].dbo.tkDetail t
LEFT JOIN [{_catalog}].dbo.EMMain e ON e.Employee = t.Employee
LEFT JOIN (
    SELECT Employee,
           MIN(HireDate) AS HireDate,
           MAX(CASE WHEN UPPER(COALESCE(Status, '')) = 'A' THEN 1 WHEN COALESCE(Status, '') = '' THEN -1 ELSE 0 END) AS IsActive
    FROM [{_catalog}].dbo.EMCompany
    GROUP BY Employee
) ec ON ec.Employee = t.Employee
LEFT JOIN [{_catalog}].dbo.PR pr ON pr.WBS1 = t.WBS1 AND pr.WBS2 = ' ' AND pr.WBS3 = ' '
WHERE t.Employee IS NOT NULL
  AND t.TransDate < DATEADD(day, 1, {JobCostSql.Today(DateTime.Today)})
  AND COALESCE(t.LineItemApprovalStatus,'') <> 'R'
GROUP BY t.Employee, e.FirstName, e.LastName, t.WBS1;";

        using var reg = ct.Register(() => { try { cmd.Cancel(); } catch { } });
        using var r = cmd.ExecuteReader();
        return ShapeHours(r, approvedLinks, activeIds, ct);
    }

    /// <summary>The hours rows from the query's result: each row under its person (approved links applied), each person marked
    /// graded or not. Its own method so a test can feed it source rows (D30, D32, D98).</summary>
    public static List<EmployeeProjectHours> ShapeHours(IDataReader r, IReadOnlyDictionary<string, string> approvedLinks, IEnumerable<string> activeIds, CancellationToken ct)
    {
        var rows = new List<(EmployeeProjectHours Row, bool Active)>();
        var noStatus = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (r.Read())
        {
            ct.ThrowIfCancellationRequested();
            var empId = GetTrimmed(r, 0);
            if (string.IsNullOrWhiteSpace(empId)) continue;
            var linkedTo = approvedLinks.TryGetValue(empId, out var current) ? current : null;
            var isActive = GetDouble(r, 16) > 0;
            if (GetDouble(r, 16) < 0) noStatus.Add(empId);
            rows.Add((new EmployeeProjectHours
            {
                EmployeeId = linkedTo ?? empId,
                SourceEmployeeId = empId,
                EmployeeName = BuildName(empId, GetTrimmed(r, 1), GetTrimmed(r, 2)),
                Wbs1 = GetTrimmed(r, 3),
                EngHrs = GetDouble(r, 4),
                DraftHrs = GetDouble(r, 5),
                BillableHrs = GetDouble(r, 6),
                TotalHrs = GetDouble(r, 7),
                HireDate = r.IsDBNull(8) ? null : Convert.ToDateTime(r.GetValue(8), CultureInfo.InvariantCulture),
                RecentEngHrs = GetDouble(r, 9),
                RecentDraftHrs = GetDouble(r, 10),
                RecentBillableHrs = GetDouble(r, 11),
                RecentTotalHrs = GetDouble(r, 12),
                RecentLeaveHrs = GetDouble(r, 13),
                Wbs1Name = GetTrimmed(r, 14),
                LeaveHrs = GetDouble(r, 15),
            }, isActive));
        }

        return MarkGradable(rows, activeIds, noStatus);
    }

    /// <summary>3-4a (third review, 23 Dec): how many people with time in the review period have no employment status in Deltek.</summary>
    public static int PeopleWithNoStatus(IEnumerable<EmployeeProjectHours> hours)
        => hours.Where(h => h.StatusUnknown && h.RecentTotalHrs != 0).Select(h => h.EmployeeId).Distinct(StringComparer.OrdinalIgnoreCase).Count();

    /// <summary>3-4a: that count in words, for the status line and get_employee_performance; empty when there are none.</summary>
    public static string NoStatusNote(int people) => people == 0 ? ""
        : $"{people} {(people == 1 ? "person" : "people")} with time in the last {EmployeePerformanceService.ReviewWindowMonths} months {(people == 1 ? "has" : "have")} no employment status in Deltek and {(people == 1 ? "is" : "are")} not graded: an assumption, {FinancialCaveats.NotConfirmedByPartners}.";

    /// <summary>
    /// D30: who is graded. A person is graded when their own (current) Deltek ID is active; an approved earlier ID takes
    /// on its current person's status, so a linked person who has left is not graded.
    /// </summary>
    /// <param name="rows">Each hours row with whether the ID it was booked under is active.</param>
    /// <param name="activeIds">Every active Deltek ID, with time or not (LoadEmployeeIds): a new ID may have no time yet.</param>
    /// <param name="noStatus">3-4a: the IDs with no status in Deltek (no company row, or none with a status).</param>
    public static List<EmployeeProjectHours> MarkGradable(
        IReadOnlyList<(EmployeeProjectHours Row, bool Active)> rows,
        IEnumerable<string> activeIds,
        IReadOnlySet<string>? noStatus = null)
    {
        var result = new List<EmployeeProjectHours>();
        var currentIds = new HashSet<string>(rows.Where(x => x.Active).Select(x => x.Row.SourceEmployeeId).Concat(activeIds), StringComparer.OrdinalIgnoreCase);
        foreach (var (row, _) in rows)
        {
            // The person's current ID only (row 10464): an earlier linked ID left active kept someone who has left in the grades.
            var gradable = currentIds.Contains(row.EmployeeId);
            result.Add(gradable ? row : new EmployeeProjectHours
            {
                EmployeeId = row.EmployeeId, SourceEmployeeId = row.SourceEmployeeId, EmployeeName = row.EmployeeName,
                Wbs1 = row.Wbs1, EngHrs = row.EngHrs, DraftHrs = row.DraftHrs, BillableHrs = row.BillableHrs,
                TotalHrs = row.TotalHrs, HireDate = row.HireDate, RecentEngHrs = row.RecentEngHrs,
                RecentDraftHrs = row.RecentDraftHrs, RecentBillableHrs = row.RecentBillableHrs,
                RecentTotalHrs = row.RecentTotalHrs, RecentLeaveHrs = row.RecentLeaveHrs, Wbs1Name = row.Wbs1Name,
                LeaveHrs = row.LeaveHrs, IsGradable = false, StatusUnknown = noStatus?.Contains(row.EmployeeId) == true,
            });
        }

        return result;
    }

    /// <summary>
    /// D29: links the name match PROPOSES (old inactive ID -> the one active ID with the same first and last name),
    /// for Ian to approve; nothing here changes a grade.
    /// </summary>
    public IReadOnlyDictionary<string, string> SuggestLinksSync(CancellationToken ct)
    {
        using var cn = CreateConnection();
        cn.Open();
        return EmployeeIdentity.BuildAliasMap(LoadEmployeeIds(cn, ct));
    }

    /// <summary>Every Deltek employee ID with its name and whether it is active (EMCompany.Status 'A'; no company row or no
    /// status is not active, the same test the hours query uses). One row per ID per company row.</summary>
    private List<DeltekEmployeeId> LoadEmployeeIds(OdbcConnection cn, CancellationToken ct)
    {
        var ids = new List<DeltekEmployeeId>();
        using var cmd = cn.CreateCommand();
        cmd.CommandTimeout = SqlTimeouts.Batch;
        cmd.CommandText = $@"
SELECT e.Employee, e.FirstName, e.LastName,
       CASE WHEN UPPER(COALESCE(ec.Status, '')) = 'A' THEN 1 ELSE 0 END AS IsActive
FROM [{_catalog}].dbo.EMMain e
LEFT JOIN [{_catalog}].dbo.EMCompany ec ON ec.Employee = e.Employee;";
        using var reg = ct.Register(() => { try { cmd.Cancel(); } catch { } });
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            ct.ThrowIfCancellationRequested();
            ids.Add(new DeltekEmployeeId(GetTrimmed(r, 0), GetTrimmed(r, 1), GetTrimmed(r, 2), GetDouble(r, 3) > 0));
        }
        return ids;
    }

    public List<EmployeeWeeklyHours> LoadEmployeeWeeklyUtilizationSync(CancellationToken ct)
    {
        var result = new List<EmployeeWeeklyHours>();
        using var cn = CreateConnection();
        cn.Open();
        using var cmd = cn.CreateCommand();
        cmd.CommandTimeout = SqlTimeouts.Batch;
        cmd.CommandText = $@"
SELECT
    t.Employee,
    e.FirstName,
    e.LastName,
    DATEADD(day, -DATEDIFF(day, '18991231', CAST(t.TransDate AS date)) % 7, CAST(t.TransDate AS date)) AS WeekStart,
    SUM(CASE WHEN t.LaborCode NOT IN ({Admin}, {NonBillable})
              AND t.WBS1 NOT LIKE '[A-Z]%'
              AND t.WBS1 NOT LIKE '9[A-Z]%'
              AND t.WBS1 NOT LIKE '99%'
             THEN COALESCE(t.RegHrs,0)+COALESCE(t.OvtHrs,0)+COALESCE(t.SpecialOvtHrs,0) ELSE 0 END) AS BillableHrs,
    SUM(COALESCE(t.RegHrs,0)+COALESCE(t.OvtHrs,0)+COALESCE(t.SpecialOvtHrs,0)) AS TotalHrs
FROM [{_catalog}].dbo.tkDetail t
LEFT JOIN [{_catalog}].dbo.EMMain e ON e.Employee = t.Employee
LEFT JOIN (
    SELECT Employee, MAX(CASE WHEN UPPER(COALESCE(Status, 'A')) = 'A' THEN 1 ELSE 0 END) AS IsActive
    FROM [{_catalog}].dbo.EMCompany
    GROUP BY Employee
) co ON co.Employee = t.Employee
WHERE t.Employee IS NOT NULL
  -- 12 weeks = the 84 dates ending today; one company row per ID, so two rows cannot double the hours
  AND t.TransDate >= DATEADD(day, 1, DATEADD(week, -12, {JobCostSql.Today(DateTime.Today)}))
  AND t.TransDate < DATEADD(day, 1, {JobCostSql.Today(DateTime.Today)})
  AND COALESCE(co.IsActive, 1) = 1
  AND COALESCE(t.LineItemApprovalStatus,'') <> 'R'
GROUP BY t.Employee, e.FirstName, e.LastName,
         DATEADD(day, -DATEDIFF(day, '18991231', CAST(t.TransDate AS date)) % 7, CAST(t.TransDate AS date))
ORDER BY e.LastName, e.FirstName, WeekStart;";

        using var reg = ct.Register(() => { try { cmd.Cancel(); } catch { } });
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            ct.ThrowIfCancellationRequested();
            var empId = GetTrimmed(r, 0);
            if (string.IsNullOrWhiteSpace(empId)) continue;
            result.Add(new EmployeeWeeklyHours
            {
                EmployeeId = empId,
                EmployeeName = BuildName(empId, GetTrimmed(r, 1), GetTrimmed(r, 2)),
                WeekStart = GetDate(r, 3) ?? DateTime.MinValue,
                BillableHrs = GetDouble(r, 4),
                TotalHrs = GetDouble(r, 5),
            });
        }

        return result;
    }

    public List<EmployeeRate> LoadEmployeeRatesSync(CancellationToken ct)
    {
        var result = new List<EmployeeRate>();
        using var cn = CreateConnection();
        cn.Open();
        using var cmd = cn.CreateCommand();
        cmd.CommandTimeout = SqlTimeouts.Batch;
        // D19 (Codex 20 Dec): rates for EVERY ID, current or not. The hours loader reads every ID's time (D30), and this
        // used to read only EMCompany.Status 'A', so a former employee's hours cost 0 (20 Dec live read: 33 former IDs,
        // 185,177.5 billable hours, every one with a ProvCostRate). One row per ID: the active company row's rate
        // when there is one, otherwise the highest on record, so two company rows cannot give an ID two rates.
        cmd.CommandText = $@"
SELECT
    e.Employee,
    e.FirstName,
    e.LastName,
    COALESCE(MAX(CASE WHEN UPPER(COALESCE(ec.Status, 'A')) = 'A' THEN ec.ProvBillRate END), MAX(ec.ProvBillRate), 0) AS BillingRate,
    COALESCE(MAX(CASE WHEN UPPER(COALESCE(ec.Status, 'A')) = 'A' THEN ec.ProvCostRate END), MAX(ec.ProvCostRate), 0) AS CostRate
FROM [{_catalog}].dbo.EMMain e
LEFT JOIN [{_catalog}].dbo.EMCompany ec ON ec.Employee = e.Employee
GROUP BY e.Employee, e.FirstName, e.LastName
ORDER BY e.LastName, e.FirstName";

        using var reg = ct.Register(() => { try { cmd.Cancel(); } catch { } });
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            ct.ThrowIfCancellationRequested();
            var empId = GetTrimmed(r, 0);
            if (string.IsNullOrWhiteSpace(empId)) continue;
            var rawCost = GetDouble(r, 4);
            var isPartner = empId.StartsWith("P", StringComparison.OrdinalIgnoreCase);
            result.Add(new EmployeeRate
            {
                EmployeeId = empId,
                EmployeeName = BuildName(empId, GetTrimmed(r, 1), GetTrimmed(r, 2)),
                BillingRate = GetDouble(r, 3),
                CostRate = rawCost,
                IsPartner = isPartner,
                EffectiveCostRate = isPartner ? _opts.PartnerImputedCostRate : rawCost,
            });
        }

        return result;
    }

    public List<QuarterlyEmployeeHours> LoadQuarterlyEmployeeHoursSync(CancellationToken ct)
    {
        var result = new List<QuarterlyEmployeeHours>();
        using var cn = CreateConnection();
        cn.Open();
        using var cmd = cn.CreateCommand();
        cmd.CommandTimeout = SqlTimeouts.Batch;
        cmd.CommandText = $@"
SELECT
    t.Employee,
    e.FirstName,
    e.LastName,
    t.WBS1,
    DATEPART(YEAR, t.TransDate)    AS Yr,
    DATEPART(QUARTER, t.TransDate) AS Qtr,
    SUM(CASE WHEN t.LaborCode IN ({Engineering}, {Checking}) THEN COALESCE(t.RegHrs,0)+COALESCE(t.OvtHrs,0)+COALESCE(t.SpecialOvtHrs,0) ELSE 0 END) AS EngHrs,
    SUM(CASE WHEN t.LaborCode = {Drafting} THEN COALESCE(t.RegHrs,0)+COALESCE(t.OvtHrs,0)+COALESCE(t.SpecialOvtHrs,0) ELSE 0 END) AS DraftHrs,
    SUM(CASE WHEN t.LaborCode NOT IN ({Admin}, {NonBillable})
              AND t.WBS1 NOT LIKE '[A-Z]%'
              AND t.WBS1 NOT LIKE '9[A-Z]%'
              AND t.WBS1 NOT LIKE '99%'
             THEN COALESCE(t.RegHrs,0)+COALESCE(t.OvtHrs,0)+COALESCE(t.SpecialOvtHrs,0) ELSE 0 END) AS BillableHrs,
    SUM(COALESCE(t.RegHrs,0)+COALESCE(t.OvtHrs,0)+COALESCE(t.SpecialOvtHrs,0)) AS TotalHrs,
    SUM(CASE WHEN {EmployeePerformanceService.IsLeaveSql("t")} THEN COALESCE(t.RegHrs,0)+COALESCE(t.OvtHrs,0)+COALESCE(t.SpecialOvtHrs,0) ELSE 0 END) AS LeaveHrs
FROM [{_catalog}].dbo.tkDetail t
LEFT JOIN [{_catalog}].dbo.EMMain e ON e.Employee = t.Employee
WHERE t.Employee IS NOT NULL
  AND t.TransDate >= '2020-01-01'
  AND t.TransDate < DATEADD(day, 1, {JobCostSql.Today(DateTime.Today)}) -- nothing dated after today (D31)
  AND COALESCE(t.LineItemApprovalStatus,'') <> 'R'
GROUP BY t.Employee, e.FirstName, e.LastName, t.WBS1,
         DATEPART(YEAR, t.TransDate), DATEPART(QUARTER, t.TransDate);";

        using var reg = ct.Register(() => { try { cmd.Cancel(); } catch { } });
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            ct.ThrowIfCancellationRequested();
            var empId = GetTrimmed(r, 0);
            if (string.IsNullOrWhiteSpace(empId)) continue;
            result.Add(new QuarterlyEmployeeHours
            {
                EmployeeId = empId,
                EmployeeName = BuildName(empId, GetTrimmed(r, 1), GetTrimmed(r, 2)),
                Wbs1 = GetTrimmed(r, 3),
                Year = (int)GetDouble(r, 4),
                Quarter = (int)GetDouble(r, 5),
                EngHrs = GetDouble(r, 6),
                DraftHrs = GetDouble(r, 7),
                BillableHrs = GetDouble(r, 8),
                TotalHrs = GetDouble(r, 9),
                LeaveHrs = GetDouble(r, 10),
            });
        }

        return result;
    }

    private OdbcConnection CreateConnection()
    {
        var dsn = string.IsNullOrWhiteSpace(_opts.Dsn) ? "Deltek" : _opts.Dsn;
        var factory = new VpOdbcDsnFactory(dsn, _opts.User ?? "", _opts.Password ?? "", () => new Dictionary<string, string>());
        return factory.Create();
    }

    private static string BuildName(string fallback, string first, string last)
    {
        var name = $"{first} {last}".Trim();
        return string.IsNullOrWhiteSpace(name) ? fallback : name;
    }

    private static DateTime? GetDate(IDataRecord r, int i)
    {
        if (r.IsDBNull(i)) return null;
        var v = r.GetValue(i);
        if (v is DateTime dt) return dt;
        return DateTime.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
            ? parsed
            : null;
    }
}
