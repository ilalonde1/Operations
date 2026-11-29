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
using Kor.Operations.App.FileSync;
using Kor.Operations.App.Options;
using Kor.Operations.Core;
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

        /// <summary>
        /// Days charged for the range, project names, and every job's inspection allowance with the inspections used over
        /// its whole life up to <paramref name="today"/> (not the window's dates), from one read of the time lines.
        /// </summary>
        Task<DeltekInspections> LoadDeltekAsync(DateOnly from, DateOnly to, DateOnly today, CancellationToken ct);

        /// <summary>Reports issued in the range, with each month's list coverage judged against <paramref name="today"/>.</summary>
        Task<ReportsSource> LoadReportsAsync(DateOnly from, DateOnly to, DateOnly today, CancellationToken ct);
    }

    /// <summary>
    /// The live sources. Every read is a SELECT; nothing here writes.
    ///   Bookings      the booking site's database, connection string "KorInspections" (App.config, user and
    ///                 password from the KOR_DB_USER / KOR_DB_PASSWORD machine variables via EnvironmentSecretOverrides).
    ///   Days charged  Deltek over the app's existing ODBC route (Vp.* settings), inspection labour code.
    ///   Reports       the monthly reports lists the FileSync report move writes, in the folder its MoveReportsToEor
    ///                 job is configured with (<see cref="ReportListsLocation"/>).
    ///   Allowance     Deltek's project custom fields at project level ("Inspections included in fee"), and the
    ///                 same inspection time lines as days charged, over every job's whole life, for "used to date".
    /// A source that cannot be read comes back as <see cref="InspectionSource.Missing"/> with a plain reason.
    /// </summary>
    internal sealed class InspectionsDataService : IInspectionsDataSource
    {
        private readonly string? _inspectionsConnectionString;
        private readonly VpOdbcDsnFactory? _deltek;
        private readonly string? _catalog;
        private readonly string? _reportListsFolder;
        private readonly FileSyncControlPlaneReader? _fileSync;

        /// <param name="reportListsFolder">A fixed folder (tests); null reads the FileSync knob through <paramref name="fileSync"/>.</param>
        public InspectionsDataService(string? inspectionsConnectionString, VpOdbcDsnFactory? deltek, string? deltekCatalog,
            string? reportListsFolder = null, FileSyncControlPlaneReader? fileSync = null)
        {
            _inspectionsConnectionString = inspectionsConnectionString;
            _deltek = deltek;
            _catalog = deltekCatalog;
            _reportListsFolder = string.IsNullOrWhiteSpace(reportListsFolder) ? null : reportListsFolder;
            _fileSync = fileSync;
        }

        /// <summary>
        /// The app's own wiring: the "KorInspections" connection string, the registered Deltek factory and catalog, and the
        /// registered FileSync control-plane reader for the reports folder the writer job is configured with.
        /// </summary>
        public static InspectionsDataService FromAppConfig(VpOdbcDsnFactory? deltek, DeltekOdbcOptions? options, FileSyncControlPlaneReader? fileSync)
            => new(ConfigurationManager.ConnectionStrings[AppConfigKeys.ConnectionStrings.KorInspections]?.ConnectionString,
                   deltek, options?.Catalog, reportListsFolder: null, fileSync);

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

        public Task<DeltekInspections> LoadDeltekAsync(DateOnly from, DateOnly to, DateOnly today, CancellationToken ct)
            => Task.Run(() => LoadDeltek(from, to, today, ct), ct);

        /// <summary>
        /// One connection, ONE read of the inspection time lines over every job's whole life up to today (review N3):
        /// the range's days charged and the allowance's used-to-date are both derived from it. The fee fields are
        /// read separately so they can fail alone.
        /// </summary>
        private DeltekInspections LoadDeltek(DateOnly from, DateOnly to, DateOnly today, CancellationToken ct)
        {
            if (_deltek is null || string.IsNullOrWhiteSpace(_catalog))
                return DeltekInspections.Missing("Deltek is not set up on this PC.");
            try
            {
                var catalog = DeltekCatalogValidator.ResolveCatalog(_catalog);
                using var cn = _deltek.Create();
                cn.Open();
                var inv = System.Globalization.CultureInfo.InvariantCulture;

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
                        var key = (Convert.ToString(r.GetValue(0), inv) ?? string.Empty).Trim();
                        var name = (Convert.ToString(r.GetValue(1), inv) ?? string.Empty).Trim();
                        if (key.Length > 0) names[key] = name;
                    }
                }

                List<AllowanceRow>? rows = new();
                string? allowanceUnavailable = null;
                try
                {
                    using var cmd = cn.CreateCommand();
                    cmd.CommandTimeout = SqlTimeouts.Batch;
                    // The one copy of this SELECT, shared with the Financials project detail page (row 2454).
                    cmd.CommandText = Kor.Operations.PMTools.InspectionDaysSql.AllowancePerWbs1(catalog) + ";";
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
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    Serilog.Log.Warning(ex, "Inspections: the inspection allowances could not be read from Deltek.");
                    rows = null;
                    allowanceUnavailable = "Inspection allowances unavailable: Deltek could not be read (" + ex.Message + ").";
                }
                return DeltekInspections.From(lines, rows, allowanceUnavailable, names, from, to, today);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                Serilog.Log.Warning(ex, "Inspections: days charged could not be read from Deltek.");
                return DeltekInspections.Missing("Deltek could not be read (" + ex.Message + ").");
            }
        }

        public Task<ReportsSource> LoadReportsAsync(DateOnly from, DateOnly to, DateOnly today, CancellationToken ct)
            => LoadReportsCoreAsync(from, to, today, ct);

        private async Task<ReportsSource> LoadReportsCoreAsync(DateOnly from, DateOnly to, DateOnly today, CancellationToken ct)
        {
            var folder = await ReportListsFolderAsync(ct).ConfigureAwait(false);
            return await Task.Run(() => ReadReportLists(folder, from, to, today, ct), ct).ConfigureAwait(false);
        }

        /// <summary>
        /// The folder FileSync writes the lists to: the constructor's override (tests), else the writer job's
        /// configured knob, else the shared default (review D12; <see cref="ReportListsLocation"/>).
        /// </summary>
        private async Task<string> ReportListsFolderAsync(CancellationToken ct)
        {
            if (_reportListsFolder is not null) return _reportListsFolder;
            if (_fileSync is null) return ReportListsLocation.DefaultFolder;
            try
            {
                var knobs = await _fileSync.GetKnobsAsync(ReportListsLocation.WriterJobName, ct).ConfigureAwait(false);
                return ReportListsLocation.Resolve(knobs.FirstOrDefault(k => string.Equals(k.KnobName, ReportListsLocation.KnobName, StringComparison.OrdinalIgnoreCase))?.KnobValue);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                // The knob is the override; with no knob row FileSync writes to the default too.
                Serilog.Log.Warning(ex, "Inspections: the FileSync reports-folder knob could not be read; using {Folder}.", ReportListsLocation.DefaultFolder);
                return ReportListsLocation.DefaultFolder;
            }
        }

        /// <summary>
        /// Every monthly list in <paramref name="folder"/>, each read on its own: a list that cannot be read, or has no
        /// FileName header, leaves ITS month uncovered (n/a) without touching any other month (review I02).
        /// </summary>
        internal static ReportsSource ReadReportLists(string folder, DateOnly from, DateOnly to, DateOnly today, CancellationToken ct)
        {
            try
            {
                if (!Directory.Exists(folder))
                    return new ReportsSource(null, "Reports issued unavailable: the monthly reports lists could not be reached.", null);
                var rows = new List<ReportListRow>();
                var listed = new HashSet<DateOnly>();
                var unreadable = new HashSet<DateOnly>();
                // The OS filters by name (rule 4); every list is read because a report can be listed late.
                foreach (var path in Directory.EnumerateFiles(folder, "Move_Reports_Audit_*.csv", SearchOption.TopDirectoryOnly))
                {
                    ct.ThrowIfCancellationRequested();
                    if (!InspectionCountRules.TryParseListMonth(Path.GetFileName(path), out var named)) continue;
                    var month = InspectionCountRules.ReportsMonthOf(named);
                    try
                    {
                        if (InspectionCountRules.TryParseReportList(ReadAllTextShared(path), out var listRows))
                        {
                            rows.AddRange(listRows);
                            listed.Add(month);
                        }
                        else
                        {
                            Serilog.Log.Warning("Inspections: the reports list {Path} has no FileName header; its month is n/a.", path);
                            unreadable.Add(month);
                        }
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        Serilog.Log.Warning(ex, "Inspections: the reports list {Path} could not be read; its month is n/a.", path);
                        unreadable.Add(month);
                    }
                }
                unreadable.ExceptWith(listed);
                return new ReportsSource(InspectionCountRules.CountReports(rows, from, to), null, new ReportListCoverage(listed, unreadable, today));
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                Serilog.Log.Warning(ex, "Inspections: the monthly reports lists could not be read.");
                return new ReportsSource(null, "Reports issued unavailable: the monthly reports lists could not be read (" + ex.Message + ").", null);
            }
        }

        /// <summary>Reads a list the FileSync service may hold open, without locking it.</summary>
        private static string ReadAllTextShared(string path)
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var sr = new StreamReader(fs, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: true);
            return sr.ReadToEnd();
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
