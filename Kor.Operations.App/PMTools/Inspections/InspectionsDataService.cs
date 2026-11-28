#nullable enable
using System;
using System.Collections.Generic;
using System.Configuration;
using System.Data;
using System.Data.Odbc;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Kor.Operations.App.Options;
using Kor.Operations.Data;
using Kor.Operations.Financials;
using Kor.Operations.Services;
using Microsoft.Data.SqlClient;

namespace Kor.Operations.PMTools.Inspections
{
    /// <summary>The three sources the Inspections window reads. An interface so the screen render test can feed fixtures.</summary>
    internal interface IInspectionsDataSource
    {
        Task<InspectionSource> LoadBookingsAsync(DateOnly from, DateOnly to, CancellationToken ct);
        Task<(InspectionSource Days, IReadOnlyDictionary<string, string> Names)> LoadDaysChargedAsync(DateOnly from, DateOnly to, DateOnly today, CancellationToken ct);
        Task<ReportsSource> LoadReportsAsync(DateOnly from, DateOnly to, CancellationToken ct);
        /// <summary>Every job's inspection allowance and the inspections used over its whole life up to <paramref name="today"/> (not the window's dates).</summary>
        Task<AllowanceSource> LoadAllowancesAsync(DateOnly today, CancellationToken ct);
    }

    /// <summary>
    /// The live sources. Every read is a SELECT; nothing here writes.
    ///   Bookings      the booking site's database, connection string "KorInspections" (App.config, user and
    ///                 password from the KOR_DB_USER / KOR_DB_PASSWORD machine variables via EnvironmentSecretOverrides).
    ///   Days charged  Deltek over the app's existing ODBC route (Vp.* settings), inspection labour code.
    ///   Reports       the monthly reports lists the FileSync report move writes (MoveReportsToEorOptions.DefaultAuditLogDir).
    ///   Allowance     Deltek's project custom fields at project level ("Inspections included in fee"), and the
    ///                 inspection time lines over every job's whole life for "used to date".
    /// A source that cannot be read comes back as <see cref="InspectionSource.Missing"/> with a plain reason.
    /// </summary>
    internal sealed class InspectionsDataService : IInspectionsDataSource
    {
        /// <summary>Where the FileSync report move writes its monthly lists. Same path as MoveReportsToEorOptions.DefaultAuditLogDir.</summary>
        internal const string ReportListsFolder = @"\\KOR-FS01\Projects\Reporting\Number Of Reports";

        private readonly string? _inspectionsConnectionString;
        private readonly VpOdbcDsnFactory? _deltek;
        private readonly string? _catalog;
        private readonly string _reportListsFolder;

        public InspectionsDataService(string? inspectionsConnectionString, VpOdbcDsnFactory? deltek, string? deltekCatalog, string? reportListsFolder = null)
        {
            _inspectionsConnectionString = inspectionsConnectionString;
            _deltek = deltek;
            _catalog = deltekCatalog;
            _reportListsFolder = string.IsNullOrWhiteSpace(reportListsFolder) ? ReportListsFolder : reportListsFolder!;
        }

        /// <summary>The app's own wiring: the "KorInspections" connection string, the registered Deltek factory and catalog.</summary>
        public static InspectionsDataService FromAppConfig(VpOdbcDsnFactory? deltek, DeltekOdbcOptions? options)
            => new(ConfigurationManager.ConnectionStrings[AppConfigKeys.ConnectionStrings.KorInspections]?.ConnectionString,
                   deltek, options?.Catalog);

        public Task<InspectionSource> LoadBookingsAsync(DateOnly from, DateOnly to, CancellationToken ct)
            => Task.Run(() => LoadBookings(from, to, ct), ct);

        private InspectionSource LoadBookings(DateOnly from, DateOnly to, CancellationToken ct)
        {
            if (!HasCredentials(_inspectionsConnectionString))
                return InspectionSource.Missing("Bookings unavailable: this PC has no sign-in for the booking site's database.");
            try
            {
                using var cn = new SqlConnection(_inspectionsConnectionString);
                cn.Open();
                using var cmd = cn.CreateCommand();
                cmd.CommandTimeout = 60;
                cmd.CommandText = @"
SELECT ProjectNumber, Status, CAST(CAST(StartUtc AS datetimeoffset) AT TIME ZONE 'Pacific Standard Time' AS date) AS PacificDate
FROM Bookings
WHERE CAST(CAST(StartUtc AS datetimeoffset) AT TIME ZONE 'Pacific Standard Time' AS date) BETWEEN @from AND @to;";
                cmd.Parameters.Add(new SqlParameter("@from", SqlDbType.Date) { Value = from.ToDateTime(TimeOnly.MinValue) });
                cmd.Parameters.Add(new SqlParameter("@to", SqlDbType.Date) { Value = to.ToDateTime(TimeOnly.MinValue) });
                using var reg = ct.Register(() => { try { cmd.Cancel(); } catch { /* best-effort cancel; may race with disposal */ } });
                var rows = new List<(string?, string?, DateOnly)>();
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    ct.ThrowIfCancellationRequested();
                    if (r.IsDBNull(2)) continue;
                    rows.Add((r.IsDBNull(0) ? null : r.GetString(0), r.IsDBNull(1) ? null : r.GetString(1), DateOnly.FromDateTime(r.GetDateTime(2))));
                }
                return InspectionSource.Of(InspectionCountRules.CountBookings(rows, from, to));
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                Serilog.Log.Warning(ex, "Inspections: bookings could not be read.");
                return InspectionSource.Missing("Bookings unavailable: the booking site's database could not be read (" + ex.Message + ").");
            }
        }

        public Task<(InspectionSource Days, IReadOnlyDictionary<string, string> Names)> LoadDaysChargedAsync(DateOnly from, DateOnly to, DateOnly today, CancellationToken ct)
            => Task.Run(() => LoadDaysCharged(from, to, today, ct), ct);

        private (InspectionSource, IReadOnlyDictionary<string, string>) LoadDaysCharged(DateOnly from, DateOnly to, DateOnly today, CancellationToken ct)
        {
            var noNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (_deltek is null || string.IsNullOrWhiteSpace(_catalog))
                return (InspectionSource.Missing("Days charged unavailable: Deltek is not set up on this PC."), noNames);
            try
            {
                var catalog = DeltekCatalogValidator.ResolveCatalog(_catalog);
                using var cn = _deltek.Create();
                cn.Open();
                var last = to < today ? to : today;
                var lines = new List<InspectionTimeLine>();
                using (var cmd = cn.CreateCommand())
                {
                    cmd.CommandTimeout = SqlTimeouts.Batch;
                    cmd.CommandText = $@"
SELECT WBS1, TransDate, RegHrs + OvtHrs + SpecialOvtHrs AS Hrs, LineItemApprovalStatus
FROM [{catalog}].dbo.tkDetail
WHERE LaborCode = {LaborCodes.Inspection}
  AND TransDate >= ? AND TransDate < ?;";
                    // DateTime, never OdbcType.Date: a Date parameter binds silently empty against Deltek.
                    cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.DateTime, Value = from.ToDateTime(TimeOnly.MinValue) });
                    cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.DateTime, Value = last.AddDays(1).ToDateTime(TimeOnly.MinValue) });
                    using var reg = ct.Register(() => { try { cmd.Cancel(); } catch { /* best-effort cancel; may race with disposal */ } });
                    using var r = cmd.ExecuteReader();
                    while (r.Read())
                    {
                        ct.ThrowIfCancellationRequested();
                        if (r.IsDBNull(0) || r.IsDBNull(1)) continue;
                        double? hrs = r.IsDBNull(2) ? null : Convert.ToDouble(r.GetValue(2), System.Globalization.CultureInfo.InvariantCulture);
                        lines.Add(new InspectionTimeLine(Convert.ToString(r.GetValue(0), System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty,
                            DateOnly.FromDateTime(Convert.ToDateTime(r.GetValue(1), System.Globalization.CultureInfo.InvariantCulture)),
                            hrs, r.IsDBNull(3) ? null : Convert.ToString(r.GetValue(3), System.Globalization.CultureInfo.InvariantCulture)));
                    }
                }

                var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                using (var cmd = cn.CreateCommand())
                {
                    cmd.CommandTimeout = SqlTimeouts.Batch;
                    cmd.CommandText = $@"
SELECT LEFT(WBS1, 5) AS Project, MAX(Name) AS Name
FROM [{catalog}].dbo.PR
WHERE WBS2 = '' OR WBS2 IS NULL
GROUP BY LEFT(WBS1, 5);";
                    using var reg = ct.Register(() => { try { cmd.Cancel(); } catch { /* best-effort cancel; may race with disposal */ } });
                    using var r = cmd.ExecuteReader();
                    while (r.Read())
                    {
                        if (r.IsDBNull(0) || r.IsDBNull(1)) continue;
                        var key = (Convert.ToString(r.GetValue(0), System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty).Trim();
                        var name = (Convert.ToString(r.GetValue(1), System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty).Trim();
                        if (key.Length > 0) names[key] = name;
                    }
                }
                return (InspectionSource.Of(InspectionCountRules.CountDaysCharged(lines, from, to, today)), names);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                Serilog.Log.Warning(ex, "Inspections: days charged could not be read from Deltek.");
                return (InspectionSource.Missing("Days charged unavailable: Deltek could not be read (" + ex.Message + ")."), noNames);
            }
        }

        public Task<AllowanceSource> LoadAllowancesAsync(DateOnly today, CancellationToken ct)
            => Task.Run(() => LoadAllowances(today, ct), ct);

        private AllowanceSource LoadAllowances(DateOnly today, CancellationToken ct)
        {
            if (_deltek is null || string.IsNullOrWhiteSpace(_catalog))
                return AllowanceSource.Missing("Inspection allowances unavailable: Deltek is not set up on this PC.");
            try
            {
                var catalog = DeltekCatalogValidator.ResolveCatalog(_catalog);
                using var cn = _deltek.Create();
                cn.Open();
                var inv = System.Globalization.CultureInfo.InvariantCulture;

                var rows = new List<AllowanceRow>();
                using (var cmd = cn.CreateCommand())
                {
                    cmd.CommandTimeout = SqlTimeouts.Batch;
                    cmd.CommandText = $@"
SELECT WBS1, CustInspectionsIncludedinFee, CustHasInspectionVisitLimit
FROM [{catalog}].dbo.ProjectCustomTabFields
WHERE ISNULL(WBS2, '') = '';";
                    using var reg = ct.Register(() => { try { cmd.Cancel(); } catch { /* best-effort cancel; may race with disposal */ } });
                    using var r = cmd.ExecuteReader();
                    while (r.Read())
                    {
                        ct.ThrowIfCancellationRequested();
                        if (r.IsDBNull(0)) continue;
                        rows.Add(new AllowanceRow(Convert.ToString(r.GetValue(0), inv),
                            r.IsDBNull(1) ? null : Convert.ToDecimal(r.GetValue(1), inv),
                            r.IsDBNull(2) ? null : Convert.ToString(r.GetValue(2), inv)));
                    }
                }

                // The whole life of every job, not the window's dates: the allowance covers the whole job.
                var lines = new List<InspectionTimeLine>();
                using (var cmd = cn.CreateCommand())
                {
                    cmd.CommandTimeout = SqlTimeouts.Batch;
                    cmd.CommandText = $@"
SELECT WBS1, TransDate, RegHrs + OvtHrs + SpecialOvtHrs AS Hrs, LineItemApprovalStatus
FROM [{catalog}].dbo.tkDetail
WHERE LaborCode = {LaborCodes.Inspection}
  AND TransDate < ?;";
                    // DateTime, never OdbcType.Date: a Date parameter binds silently empty against Deltek.
                    cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.DateTime, Value = today.AddDays(1).ToDateTime(TimeOnly.MinValue) });
                    using var reg = ct.Register(() => { try { cmd.Cancel(); } catch { /* best-effort cancel; may race with disposal */ } });
                    using var r = cmd.ExecuteReader();
                    while (r.Read())
                    {
                        ct.ThrowIfCancellationRequested();
                        if (r.IsDBNull(0) || r.IsDBNull(1)) continue;
                        double? hrs = r.IsDBNull(2) ? null : Convert.ToDouble(r.GetValue(2), inv);
                        lines.Add(new InspectionTimeLine(Convert.ToString(r.GetValue(0), inv) ?? string.Empty,
                            DateOnly.FromDateTime(Convert.ToDateTime(r.GetValue(1), inv)),
                            hrs, r.IsDBNull(3) ? null : Convert.ToString(r.GetValue(3), inv)));
                    }
                }
                return AllowanceSource.Of(InspectionCountRules.Allowances(rows), InspectionCountRules.UsedToDate(lines, today));
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                Serilog.Log.Warning(ex, "Inspections: the inspection allowances could not be read from Deltek.");
                return AllowanceSource.Missing("Inspection allowances unavailable: Deltek could not be read (" + ex.Message + ").");
            }
        }

        public Task<ReportsSource> LoadReportsAsync(DateOnly from, DateOnly to, CancellationToken ct)
            => Task.Run(() => LoadReports(from, to, ct), ct);

        private ReportsSource LoadReports(DateOnly from, DateOnly to, CancellationToken ct)
        {
            try
            {
                if (!Directory.Exists(_reportListsFolder))
                    return new ReportsSource(null, "Reports issued unavailable: the monthly reports lists could not be reached.", null);
                var rows = new List<ReportListRow>();
                var listMonths = new List<DateOnly>();
                // The OS filters by name (rule 4); every list is read because a report can be listed late.
                foreach (var path in Directory.EnumerateFiles(_reportListsFolder, "Move_Reports_Audit_*.csv", SearchOption.TopDirectoryOnly))
                {
                    ct.ThrowIfCancellationRequested();
                    if (!InspectionCountRules.TryParseListMonth(Path.GetFileName(path), out var named)) continue;
                    listMonths.Add(named);
                    rows.AddRange(InspectionCountRules.ParseReportList(ReadAllLinesShared(path)));
                }
                return new ReportsSource(InspectionCountRules.CountReports(rows, from, to), null, InspectionCountRules.ReportsListedThrough(listMonths));
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                Serilog.Log.Warning(ex, "Inspections: the monthly reports lists could not be read.");
                return new ReportsSource(null, "Reports issued unavailable: the monthly reports lists could not be read (" + ex.Message + ").", null);
            }
        }

        /// <summary>Reads a list the FileSync service may hold open, without locking it.</summary>
        private static IEnumerable<string> ReadAllLinesShared(string path)
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var sr = new StreamReader(fs, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: true);
            var lines = new List<string>();
            while (sr.ReadLine() is { } line) lines.Add(line);
            return lines;
        }

        /// <summary>A connection string is usable when it names a user and a password (the file carries neither; the machine variables fill them).</summary>
        internal static bool HasCredentials(string? connectionString)
        {
            if (string.IsNullOrWhiteSpace(connectionString)) return false;
            try
            {
                var b = new SqlConnectionStringBuilder(connectionString);
                return b.IntegratedSecurity || (!string.IsNullOrWhiteSpace(b.UserID) && !string.IsNullOrWhiteSpace(b.Password));
            }
            catch (ArgumentException)
            {
                return false;
            }
        }
    }
}
