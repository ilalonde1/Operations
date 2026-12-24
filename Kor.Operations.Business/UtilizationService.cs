#nullable enable
#pragma warning disable SA1649
using System;
using System.Collections.Generic;
using System.Data.Odbc;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Kor.Operations.App.Options;
using Kor.Operations.Data;
using Serilog;

namespace Kor.Operations.Financials
{
    /// <summary>
    /// Canonical 30-day utilization service. Owns the same billable predicate
    /// and project drilldown that the WPF Utilization tile uses.
    /// </summary>
    public sealed class UtilizationService
    {
        private const int OdbcParameterChunkSize = 80;

        private readonly DeltekOdbcOptions _odbcOptions;
        private readonly FinancialsOptions _financialsOptions;
        private readonly string _catalog;

        public UtilizationService(DeltekOdbcOptions odbcOptions, FinancialsOptions financialsOptions)
        {
            _odbcOptions = odbcOptions ?? throw new ArgumentNullException(nameof(odbcOptions));
            _financialsOptions = financialsOptions ?? throw new ArgumentNullException(nameof(financialsOptions));
            _catalog = DeltekCatalogValidator.ResolveCatalog(odbcOptions.Catalog);
        }

        public UtilizationResult Load(OdbcConnection cn, List<string> wbs1, CancellationToken ct)
            => LoadCore(cn, wbs1, ct);

        public async Task<UtilizationResult> LoadAsync(CancellationToken ct)
        {
            return await Task.Run(() =>
            {
                ct.ThrowIfCancellationRequested();
                _ = _financialsOptions; // Stored for constructor symmetry with the other Business financial services.
                using var cn = CreateConnection();
                cn.Open();
                return LoadCore(cn, new List<string>(), ct);
            }, ct).ConfigureAwait(false);
        }

        private UtilizationResult LoadCore(OdbcConnection cn, List<string> wbs1, CancellationToken ct)
        {
            // D56 (Codex 20 Dec): a failed read is "not loaded" (Empty has DataLoaded false), a failed breakdown says
            // so (ProjectRowsLoaded false) instead of looking like no rows, and a cancellation is rethrown.
            // 1-13c (third review, 23 Dec): today is read once, for both queries. Each used to read it, so a load across
            // midnight gave totals and project rows of two different windows.
            var window = Last30DaysWindow(DateTime.Today);
            UtilAgg util30;
            try { util30 = LoadUtilization30Firmwide(cn, window, ct); }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to load utilization totals in {Loader}.", nameof(UtilizationService));
                return UtilizationResult.Empty;
            }

            IReadOnlyList<UtilizationProjectRow> utilByProject;
            var rowsLoaded = true;
            try { utilByProject = LoadUtilization30ProjectRows(cn, wbs1: null, window, ct); }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to load utilization rows by project in {Loader}.", nameof(UtilizationService));
                utilByProject = Array.Empty<UtilizationProjectRow>();
                rowsLoaded = false;
            }

            return new UtilizationResult(util30.BillableHours, util30.TotalHours, utilByProject, DataLoaded: true, ProjectRowsLoaded: rowsLoaded);
        }

        /// <summary>
        /// D58 (Codex 20 Dec): the "last 30 days" are the 30 whole days before today: Start inclusive, EndExclusive is
        /// today. TransDate &gt;= today-30 with no upper bound used to admit 31 dates and any future-dated time.
        /// </summary>
        public static (DateTime Start, DateTime EndExclusive) Last30DaysWindow(DateTime today)
            => (today.Date.AddDays(-30), today.Date);

        /// <summary>
        /// D58 (Codex 20 Dec): an employee counts as active when they have no EMCompany row or any row with Status A.
        /// A LEFT JOIN onto EMCompany used to repeat every hour once per company row.
        /// </summary>
        private string ActiveEmployeeSql => $@"(NOT EXISTS (SELECT 1 FROM [{_catalog}].dbo.EMCompany ec0 WHERE ec0.Employee = t.Employee)
       OR EXISTS (SELECT 1 FROM [{_catalog}].dbo.EMCompany ec1 WHERE ec1.Employee = t.Employee AND UPPER(COALESCE(ec1.Status, 'A')) = 'A'))";

        /// <summary>The drill row that holds time charged with no project (blank WBS1). D58.</summary>
        public const string NoProjectWbs1 = "(no project)";

        private sealed record UtilAgg(double BillableHours, double TotalHours)
        {
            public double Pct => TotalHours <= 0.0 ? 0.0 : (BillableHours / TotalHours);
        }

        // Headline utilization is FIRMWIDE: every active employee's hours, with no scope/WBS1
        // filter, so PTO/holiday/admin land in the denominator. Billable matches Staff Util
        // (LaborCode NOT IN Admin/NonBill, WBS not in overhead prefixes). Staff Util's Billable % column
        // is over its own period and its own list of people, so its average is not this number.
        private UtilAgg LoadUtilization30Firmwide(OdbcConnection cn, (DateTime Start, DateTime EndExclusive) window, CancellationToken ct)
        {
            var (start, endExclusive) = window;

            using var cmd = cn.CreateCommand();
            cmd.CommandTimeout = SqlTimeouts.Batch;
            // D58 (Codex 20 Dec): bounded window, one row per hour (no EMCompany join), and the same population as the
            // drill (which now keeps blank-project time and negative corrections), so the drill sums to the headline.
            cmd.CommandText = $@"
SELECT
    SUM(COALESCE(t.RegHrs,0) + COALESCE(t.OvtHrs,0) + COALESCE(t.SpecialOvtHrs,0)) AS TotalHours,
    SUM(CASE WHEN t.LaborCode NOT IN ({Kor.Operations.Financials.LaborCodes.Admin}, {Kor.Operations.Financials.LaborCodes.NonBillable})
              AND t.WBS1 NOT LIKE '[A-Z]%'
              AND t.WBS1 NOT LIKE '9[A-Z]%'
              AND t.WBS1 NOT LIKE '99%'
             THEN COALESCE(t.RegHrs,0) + COALESCE(t.OvtHrs,0) + COALESCE(t.SpecialOvtHrs,0) ELSE 0 END) AS BillableHours
FROM [{_catalog}].dbo.tkDetail t
WHERE t.TransDate >= ?
  AND t.TransDate < ?
  AND t.Employee IS NOT NULL
  AND LTRIM(RTRIM(t.Employee)) <> ''
  AND {ActiveEmployeeSql}
  AND COALESCE(t.LineItemApprovalStatus,'') <> 'R';";

            cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.DateTime, Value = start });
            cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.DateTime, Value = endExclusive });

            using var reg = ct.Register(() => { try { cmd.Cancel(); } catch { } });
            using var r = cmd.ExecuteReader();
            if (r.Read())
            {
                var total = GetDouble(r, 0);
                var billable = GetDouble(r, 1);
                return new UtilAgg(billable, total);
            }
            return new UtilAgg(0, 0);
        }

        private List<UtilizationProjectRow> LoadUtilization30ProjectRows(OdbcConnection cn, List<string>? wbs1, (DateTime Start, DateTime EndExclusive) window, CancellationToken ct)
        {
            var (start, endExclusive) = window;
            var byWbs = new Dictionary<string, UtilizationProjectRow>(StringComparer.OrdinalIgnoreCase);

            var chunks = (wbs1 == null || wbs1.Count == 0)
                ? new[] { (List<string>?)null }.AsEnumerable()
                : Chunk(wbs1, OdbcParameterChunkSize)
                    .Select(c => (List<string>?)c);

            foreach (var chunk in chunks)
            {
                var inWbs1 = chunk != null
                    ? $"  AND t.WBS1 IN ({MakeInListPlaceholders(chunk.Count)})\n"
                    : string.Empty;
                using var cmd = cn.CreateCommand();
                cmd.CommandTimeout = SqlTimeouts.Batch;
                // Per-project rows must use the SAME billable definition as the firmwide
                // headline (LaborCode-based with overhead WBS exclusions) so summing the
                // drilldown reproduces the headline ratio. Passing null/empty WBS1 runs
                // firmwide with no WBS1 IN clause, matching the headline.
                // The names join the summed rows, from one row per job, so they can neither drop nor repeat an hour.
                cmd.CommandText = $@"
SELECT h.WBS1, h.TotalHours, h.BillableHours, pr.Name, pr.ProjMgr, em.FirstName, em.LastName
FROM (
SELECT
    LTRIM(RTRIM(COALESCE(t.WBS1,''))) AS WBS1,
    SUM(COALESCE(t.RegHrs,0) + COALESCE(t.OvtHrs,0) + COALESCE(t.SpecialOvtHrs,0)) AS TotalHours,
    SUM(CASE WHEN t.LaborCode NOT IN ({Kor.Operations.Financials.LaborCodes.Admin}, {Kor.Operations.Financials.LaborCodes.NonBillable})
              AND t.WBS1 NOT LIKE '[A-Z]%'
              AND t.WBS1 NOT LIKE '9[A-Z]%'
              AND t.WBS1 NOT LIKE '99%'
             THEN COALESCE(t.RegHrs,0) + COALESCE(t.OvtHrs,0) + COALESCE(t.SpecialOvtHrs,0) ELSE 0 END) AS BillableHours
FROM [{_catalog}].dbo.tkDetail t
WHERE t.TransDate >= ?
  AND t.TransDate < ?
{inWbs1}  AND t.Employee IS NOT NULL
  AND LTRIM(RTRIM(t.Employee)) <> ''
  AND {ActiveEmployeeSql}
  AND COALESCE(t.LineItemApprovalStatus,'') <> 'R'
GROUP BY LTRIM(RTRIM(COALESCE(t.WBS1,'')))
) h
LEFT JOIN (
    SELECT LTRIM(RTRIM(p.WBS1)) AS WBS1, MAX(p.Name) AS Name, MAX(p.ProjMgr) AS ProjMgr
    FROM [{_catalog}].dbo.PR p
    WHERE (p.WBS2 IS NULL OR LTRIM(RTRIM(p.WBS2)) = '')
      AND (p.WBS3 IS NULL OR LTRIM(RTRIM(p.WBS3)) = '')
    GROUP BY LTRIM(RTRIM(p.WBS1))
) pr ON pr.WBS1 = h.WBS1
LEFT JOIN [{_catalog}].dbo.EMMain em ON em.Employee = pr.ProjMgr;";

                cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.DateTime, Value = start });
                cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.DateTime, Value = endExclusive });
                if (chunk != null) AddInListParameters(cmd, chunk);

                using var reg = ct.Register(() => { try { cmd.Cancel(); } catch { } });
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    // D58 (Codex 20 Dec): time with no project and negative-only corrections stay in the drill (they
                    // are in the headline); the blank project is shown as "(no project)".
                    var w = GetTrimmed(r, 0);
                    if (w.Length == 0) w = NoProjectWbs1;
                    var total = GetDouble(r, 1);
                    var billable = GetDouble(r, 2);
                    if (Math.Abs(total) < AnalyticsThresholds.RoundingDollarFloor && Math.Abs(billable) < AnalyticsThresholds.RoundingDollarFloor) continue;

                    if (byWbs.TryGetValue(w, out var existing))
                    {
                        byWbs[w] = existing with
                        {
                            BillableHours = existing.BillableHours + billable,
                            TotalHours = existing.TotalHours + total
                        };
                    }
                    else
                    {
                        byWbs[w] = new UtilizationProjectRow(
                            Wbs1: w,
                            BillableHours: billable,
                            TotalHours: total,
                            ProjectName: GetTrimmed(r, 3),
                            Pm: PmName(GetTrimmed(r, 4), GetTrimmed(r, 5), GetTrimmed(r, 6)));
                    }
                }
            }

            return byWbs.Values
                .OrderByDescending(x => x.UtilizationPct)
                .ThenByDescending(x => x.TotalHours)
                .ToList();
        }

        private OdbcConnection CreateConnection()
        {
            var dsn = string.IsNullOrWhiteSpace(_odbcOptions.Dsn) ? "Deltek" : _odbcOptions.Dsn;
            var factory = new VpOdbcDsnFactory(dsn, _odbcOptions.User, _odbcOptions.Password, () => new Dictionary<string, string>());
            return factory.Create();
        }

        /// <summary>As the scope rows of the same list show a PM: the name, or the ID when there is none.</summary>
        private static string PmName(string id, string first, string last)
            => $"{first} {last}".Trim() is { Length: > 0 } name ? name : id;

        private static string GetTrimmed(OdbcDataReader r, int ordinal)
            => r.IsDBNull(ordinal) ? string.Empty : (Convert.ToString(r.GetValue(ordinal), CultureInfo.InvariantCulture) ?? string.Empty).Trim();

        private static double GetDouble(OdbcDataReader r, int ordinal)
            => r.IsDBNull(ordinal) ? 0.0 : Convert.ToDouble(r.GetValue(ordinal), CultureInfo.InvariantCulture);

        private static string MakeInListPlaceholders(int count)
            => string.Join(", ", Enumerable.Repeat("?", count));

        private static void AddInListParameters(OdbcCommand cmd, IEnumerable<string> values)
        {
            foreach (var v in values)
            {
                cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.VarChar, Value = v });
            }
        }

        private static IEnumerable<List<T>> Chunk<T>(IList<T> source, int size)
        {
            for (var i = 0; i < source.Count; i += size)
                yield return source.Skip(i).Take(size).ToList();
        }
    }

    public sealed record UtilizationProjectRow(
        string Wbs1,
        double BillableHours,
        double TotalHours,
        string ProjectName = "",
        string Pm = "")
    {
        /// <summary>Second review 21 Dec, E4: a net correction keeps its sign (5 billable of 3 charged is -2), as on the screen.</summary>
        public double NonBillableHours => TotalHours - BillableHours;
        /// <summary>Null when only corrections were charged: there is nothing to take a share of.</summary>
        public double? UtilizationPct => TotalHours <= 0.0 ? null : (BillableHours / TotalHours);
    }

    public sealed record UtilizationResult(
        double BillableHours,
        double TotalHours,
        IReadOnlyList<UtilizationProjectRow> ProjectRows,
        // D56 (Codex 20 Dec): whether the totals and the project breakdown were read (a failure is not zero hours).
        bool DataLoaded = true,
        bool ProjectRowsLoaded = true)
    {
        public double Pct => TotalHours <= 0.0 ? 0.0 : (BillableHours / TotalHours);

        public static readonly UtilizationResult Empty = new(0.0, 0.0, Array.Empty<UtilizationProjectRow>(), DataLoaded: false, ProjectRowsLoaded: false);
    }
}
