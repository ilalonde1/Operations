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
    /// Canonical firmwide backlog service. Mirrors the WPF Financials backlog
    /// formula: the total fee (<see cref="JobFee"/>) less the job's invoices
    /// (<see cref="BillingSql"/>), never below zero.
    /// </summary>
    public sealed class BacklogService
    {
        private readonly DeltekOdbcOptions _odbcOptions;
        private readonly FinancialsOptions _financialsOptions;
        private readonly string _catalog;

        public BacklogService(DeltekOdbcOptions odbcOptions, FinancialsOptions financialsOptions)
        {
            _odbcOptions = odbcOptions ?? throw new ArgumentNullException(nameof(odbcOptions));
            _financialsOptions = financialsOptions ?? throw new ArgumentNullException(nameof(financialsOptions));
            _catalog = DeltekCatalogValidator.ResolveCatalog(odbcOptions.Catalog);
        }

        public BacklogResult Load(OdbcConnection cn, double usdToCadRate, CancellationToken ct)
            => LoadCore(cn, usdToCadRate, ct);

        public async Task<BacklogResult> LoadAsync(CancellationToken ct)
        {
            return await Task.Run(() =>
            {
                ct.ThrowIfCancellationRequested();
                using var cn = CreateConnection();
                cn.Open();
                var usdToCadRate = FxRates.Load(_financialsOptions).PositionRate(); // a balance today: the rate of today's year
                return LoadCore(cn, usdToCadRate, ct);
            }, ct).ConfigureAwait(false);
        }

        private BacklogResult LoadCore(OdbcConnection cn, double usdToCadRate, CancellationToken ct)
        {
            // D56 (Codex 20 Dec): every part of the backlog is needed. A failed posted-billing read used to become an
            // empty list, so a 100 fee billed 80 showed 100 remaining with DataLoaded true. Now any failed part makes the
            // whole result unavailable (DataLoaded false, with the part named); a cancellation is a cancellation.
            List<ActiveProjectRow> activeProjects;
            Dictionary<string, (double Posted, double Unposted)> feeBilled;
            Dictionary<string, double> hourlyRevenue;
            var part = "active projects";
            try
            {
                activeProjects = LoadActiveProjectsFirmwide(cn, ct);
                part = "fee billed";
                feeBilled = LoadFeeBilledFirmwide(cn, ct);
                part = "hourly revenue";
                hourlyRevenue = LoadHourlyRevenueFirmwide(cn, ct);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to load {Part} in {Service}; backlog unavailable.", part, nameof(BacklogService));
                return BacklogResult.Empty with { Failure = $"The {part} read failed: {ex.GetType().Name}: {ex.Message}" };
            }

            return Compose(activeProjects, feeBilled, hourlyRevenue, usdToCadRate, ct);
        }

        /// <summary>
        /// The backlog of the jobs read, apart from the reads so it can be tested. Third review, 23 Dec:
        /// 1-32c: the billed share of a job with no fee is null, not 0: there is nothing to take a share of.
        /// 1-12d: client jobs only (<see cref="PrSummaryPeriod.IsClientJob"/>, the test the billing reads use). Every active
        /// master job used to count, the overhead, staff and partner numbers included. What is left out is counted in
        /// <see cref="BacklogResult.OtherJobsLeftOut"/> and <see cref="BacklogResult.OtherJobsBacklog"/>.
        /// </summary>
        public static BacklogResult Compose(
            IEnumerable<ActiveProjectRow> activeProjects,
            IReadOnlyDictionary<string, (double Posted, double Unposted)> feeBilled,
            IReadOnlyDictionary<string, double> hourlyRevenue,
            double usdToCadRate,
            CancellationToken ct = default)
        {
            var rows = new List<BacklogProjectRow>();
            double totalFeeSum = 0.0;
            double feeBilledSum = 0.0;
            double unpostedFeeBilledSum = 0.0;
            double backlogSum = 0.0;
            var (otherJobs, otherBacklog) = (0, 0.0);

            foreach (var project in activeProjects)
            {
                ct.ThrowIfCancellationRequested();
                var fx = string.Equals(project.Org, "USA", StringComparison.OrdinalIgnoreCase) ? usdToCadRate : 1.0;
                feeBilled.TryGetValue(project.Wbs1, out var billed);
                hourlyRevenue.TryGetValue(project.Wbs1, out var hourly);

                var postedFeeBilled = billed.Posted * fx;
                var unpostedFee = billed.Unposted * fx;
                var billedTotal = postedFeeBilled + unpostedFee;
                var totalFee = JobFee.Total((project.Fee + hourly) * fx, billedTotal);
                var backlog = totalFee - billedTotal;
                var percentBilled = SafeDiv(billedTotal, totalFee);

                if (!PrSummaryPeriod.IsClientJob(project.Wbs1))
                {
                    otherJobs++;
                    otherBacklog += backlog;
                    continue;
                }

                totalFeeSum += totalFee;
                feeBilledSum += postedFeeBilled;
                unpostedFeeBilledSum += unpostedFee;
                backlogSum += backlog;

                rows.Add(new BacklogProjectRow(
                    Wbs1: project.Wbs1,
                    ProjectName: project.ProjectName,
                    ClientId: project.ClientId,
                    ClientName: project.ClientName,
                    Pm: project.Pm,
                    Org: project.Org,
                    TotalFee: totalFee,
                    FeeBilled: postedFeeBilled,
                    UnpostedFeeBilled: unpostedFee,
                    Backlog: backlog,
                    PercentBilled: percentBilled));
            }

            return new BacklogResult(
                FirmwideTotalFee: totalFeeSum,
                FirmwideFeeBilled: feeBilledSum,
                FirmwideUnpostedFeeBilled: unpostedFeeBilledSum,
                FirmwideBacklog: backlogSum,
                FirmwidePercentBilled: SafeDiv(feeBilledSum + unpostedFeeBilledSum, totalFeeSum),
                ActiveProjectCount: rows.Count,
                TopProjects: rows.OrderByDescending(r => r.Backlog).Take(50).ToList(),
                DataLoaded: true)
            {
                OtherJobsLeftOut = otherJobs,
                OtherJobsBacklog = otherBacklog,
            };
        }

        private List<ActiveProjectRow> LoadActiveProjectsFirmwide(OdbcConnection cn, CancellationToken ct)
        {
            const string sqlTemplate = @"
SELECT
    pr.WBS1,
    pr.Org,
    COALESCE(pr.Fee, 0) AS Fee,
    COALESCE(pr.Name, '') AS ProjectName,
    COALESCE(pr.ClientID, '') AS ClientID,
    COALESCE(cc.Name, '') AS ClientName,
    COALESCE(pr.ProjMgr, '') AS ProjMgr,
    COALESCE(em.FirstName, '') AS PmFirstName,
    COALESCE(em.LastName, '') AS PmLastName
FROM [{0}].dbo.PR pr
LEFT JOIN [{0}].dbo.Clendor cc ON cc.ClientID = pr.ClientID
LEFT JOIN [{0}].dbo.EMMain em ON em.Employee = pr.ProjMgr
WHERE UPPER(COALESCE(pr.Status,'')) = 'A'
  AND (pr.WBS2 IS NULL OR LTRIM(RTRIM(pr.WBS2)) = '')
  AND (pr.WBS3 IS NULL OR LTRIM(RTRIM(pr.WBS3)) = '');";
            using var cmd = cn.CreateCommand();
            cmd.CommandTimeout = SqlTimeouts.Batch;
            cmd.CommandText = string.Format(CultureInfo.InvariantCulture, sqlTemplate, _catalog);
            using var reg = ct.Register(() => { try { cmd.Cancel(); } catch { } });
            using var r = cmd.ExecuteReader();
            var rows = new List<ActiveProjectRow>();
            while (r.Read())
            {
                ct.ThrowIfCancellationRequested();
                var wbs1 = GetTrimmed(r, 0);
                if (wbs1.Length == 0) continue;
                var projMgr = GetTrimmed(r, 6);
                rows.Add(new ActiveProjectRow(
                    Wbs1: wbs1,
                    Org: GetTrimmed(r, 1),
                    Fee: GetDouble(r, 2),
                    ProjectName: GetTrimmed(r, 3),
                    ClientId: GetTrimmed(r, 4),
                    ClientName: GetTrimmed(r, 5),
                    Pm: ArFinancialsService.BuildEmployeeDisplay(projMgr, GetTrimmed(r, 7), GetTrimmed(r, 8))));
            }
            return rows;
        }

        /// <summary>BILLED to date per job (<see cref="BillingSql"/>): invoices in posted months, and in months not posted yet.</summary>
        private Dictionary<string, (double Posted, double Unposted)> LoadFeeBilledFirmwide(OdbcConnection cn, CancellationToken ct)
        {
            using var cmd = cn.CreateCommand();
            cmd.CommandTimeout = SqlTimeouts.Batch;
            cmd.CommandText = BillingSql.BilledPerWbs1(_catalog) + ";";
            using var reg = ct.Register(() => { try { cmd.Cancel(); } catch { } });
            using var r = cmd.ExecuteReader();
            var result = new Dictionary<string, (double Posted, double Unposted)>(StringComparer.OrdinalIgnoreCase);
            while (r.Read())
            {
                ct.ThrowIfCancellationRequested();
                var wbs1 = GetTrimmed(r, 0);
                if (!string.IsNullOrWhiteSpace(wbs1))
                    result[wbs1] = (GetDouble(r, 1), GetDouble(r, 2));
            }
            return result;
        }

        private Dictionary<string, double> LoadHourlyRevenueFirmwide(OdbcConnection cn, CancellationToken ct)
        {
            using var cmd = cn.CreateCommand();
            cmd.CommandTimeout = SqlTimeouts.Batch;
            cmd.CommandText = BillingSql.HourlyPerWbs1(_catalog) + ";";
            using var reg = ct.Register(() => { try { cmd.Cancel(); } catch { } });
            using var r = cmd.ExecuteReader();
            var result = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            while (r.Read())
            {
                ct.ThrowIfCancellationRequested();
                var wbs1 = GetTrimmed(r, 0);
                if (!string.IsNullOrWhiteSpace(wbs1))
                    result[wbs1] = GetDouble(r, 1);
            }
            return result;
        }

        private OdbcConnection CreateConnection()
        {
            var dsn = string.IsNullOrWhiteSpace(_odbcOptions.Dsn) ? "Deltek" : _odbcOptions.Dsn;
            var factory = new VpOdbcDsnFactory(dsn, _odbcOptions.User, _odbcOptions.Password, () => new Dictionary<string, string>());
            return factory.Create();
        }

        private static string GetTrimmed(OdbcDataReader r, int ordinal)
            => r.IsDBNull(ordinal) ? string.Empty : (Convert.ToString(r.GetValue(ordinal), CultureInfo.InvariantCulture) ?? string.Empty).Trim();

        private static double GetDouble(OdbcDataReader r, int ordinal)
            => r.IsDBNull(ordinal) ? 0.0 : Convert.ToDouble(r.GetValue(ordinal), CultureInfo.InvariantCulture);

        /// <summary>A share, or null when there is nothing to take a share of (1-32c: it was 0).</summary>
        private static double? SafeDiv(double n, double d)
            => d > AnalyticsThresholds.RoundingDollarFloor ? n / d : null;
    }

    public sealed record BacklogProjectRow(
        string Wbs1,
        string ProjectName,
        string ClientId,
        string ClientName,
        string Pm,
        string Org,
        double TotalFee,
        double FeeBilled,
        double UnpostedFeeBilled,
        double Backlog,
        // Null for a job with no fee (1-32c, third review): there is nothing to take a share of.
        double? PercentBilled);

    public sealed record BacklogResult(
        double FirmwideTotalFee,
        double FirmwideFeeBilled,
        double FirmwideUnpostedFeeBilled,
        double FirmwideBacklog,
        double? FirmwidePercentBilled,
        int ActiveProjectCount,
        IReadOnlyList<BacklogProjectRow> TopProjects,
        bool DataLoaded,
        // D56 (Codex 20 Dec): which read failed when DataLoaded is false.
        string? Failure = null)
    {
        /// <summary>1-12d: the active jobs that are not client jobs, and the backlog they would add. In no figure here.</summary>
        public int OtherJobsLeftOut { get; init; }
        public double OtherJobsBacklog { get; init; }

        public static readonly BacklogResult Empty = new(
            0.0, 0.0, 0.0, 0.0, null, 0,
            Array.Empty<BacklogProjectRow>(),
            DataLoaded: false);
    }

    public sealed record ActiveProjectRow(
        string Wbs1,
        string Org,
        double Fee,
        string ProjectName,
        string ClientId,
        string ClientName,
        string Pm);
}
