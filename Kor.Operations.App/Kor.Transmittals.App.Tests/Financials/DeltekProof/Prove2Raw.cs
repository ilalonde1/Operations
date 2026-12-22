#nullable enable
using System;
using System.Collections.Generic;
using System.Configuration;
using System.Data.Common;
using System.Data.Odbc;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Kor.Operations.Core;
using Microsoft.Data.SqlClient;

namespace Kor.Operations.App.Tests.Financials.DeltekProof;

/// <summary>
/// Row 10574, groups 2 of 2: the raw rows the secondary figures need beyond <see cref="RawDeltek.Sql"/>, kept in the same folder and
/// read back by RawDeltek.Rows. Plain SELECTs of single tables, no join and no rule. The Deltek ones: time with its phase, task and
/// category; the project fields the Overview shows; deadlines; the ledgers' document columns, from three months back (the limit only
/// keeps the read small: every drill compared is inside it). The KOR ones (a figure of a KOR database is compared with its own rows):
/// bookings, workload meetings and their jobs (never the notes), the weekly portfolio counts, the monthly reports lists.
/// </summary>
internal static class Prove2Raw
{
    internal static readonly string[] Ledgers = { "LedgerAR", "LedgerAP", "LedgerEX", "LedgerMisc" };

    internal static async Task ReadAsync(OdbcConnection cn, string db, string dir, DateTime today, Action<string> log)
    {
        var from = today.AddMonths(-3);
        var period = (from.Year * 100 + from.Month).ToString(CultureInfo.InvariantCulture);
        var deltek = new List<(string, string)>
        {
            ("P2Time", $"SELECT Employee, WBS1, WBS2, WBS3, LaborCode, Category, TransDate, RegHrs, OvtHrs, SpecialOvtHrs, LineItemApprovalStatus FROM {db}.tkDetail"),
            ("P2Custom", $"SELECT WBS1, WBS2, WBS3, CustProjectPhase, CustConstructionType, CustProjectCategory, CustDraftingType, CustInspectionsIncludedinFee FROM {db}.ProjectCustomTabFields"),
            ("P2Deadlines", $"SELECT WBS1, CustDateExpected, CustDateCompleted, CustIssue, CustRemarks FROM {db}.Projects_Deadlines"),
            ("P2Vendors", $"SELECT ClientID, Vendor, Name FROM {db}.Clendor"),
        };
        foreach (var t in Ledgers)
            deltek.Add(("P2" + t, $"SELECT Period, WBS1, Account, Org, TransType, RefNo, TransDate, Amount, Invoice, Voucher, Employee, Vendor, PostSeq, SkipGL FROM {db}.{t} WHERE Period >= {period}"));
        foreach (var (name, sql) in deltek)
        {
            using var cmd = cn.CreateCommand();
            cmd.CommandText = sql;
            Write(cmd, dir, name, log);
        }

        Table("P2Bookings", ConfigurationManager.ConnectionStrings[Kor.Operations.Services.AppConfigKeys.ConnectionStrings.KorInspections]!.ConnectionString,
            "SELECT ProjectNumber, Status, StartUtc FROM Bookings");
        var transmittals = CompositionHelpers.GetDatabaseOptions().KorTransmittalsDb;
        Table("P2Meetings", transmittals, "SELECT Id, MeetingDate, CONVERT(varchar(33), CreatedAt, 126) FROM dbo.WorkloadMeetings");
        Table("P2MeetingJobs", transmittals, "SELECT MeetingId, Wbs1, Priority FROM dbo.WorkloadMeetingProjects");
        Table("P2Weekly", transmittals, "SELECT SnapshotDate, Scope, HealthyCount, WatchCount, CriticalCount, TotalProjects FROM dbo.FinancialPortfolioSnapshot");

        // The lists lie where the FileSync job is told to write them; where they are is not a figure.
        var knobs = await new Kor.Operations.App.FileSync.FileSyncControlPlaneReader(transmittals).GetKnobsAsync(ReportListsLocation.WriterJobName, CancellationToken.None);
        var folder = ReportListsLocation.Resolve(knobs.FirstOrDefault(k => string.Equals(k.KnobName, ReportListsLocation.KnobName, StringComparison.OrdinalIgnoreCase))?.KnobValue);
        using var lists = new StreamWriter(Path.Combine(dir, "P2ReportLists.tsv"));
        using var reports = new StreamWriter(Path.Combine(dir, "P2Reports.tsv"));
        var n = 0;
        foreach (var path in Directory.EnumerateFiles(folder, "Move_Reports_Audit_*.csv"))
        {
            string text;
            using (var s = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))) text = s.ReadToEnd();
            var rows = Csv(text);
            var head = rows.Count == 0 ? new List<string>() : rows[0].Select(h => h.Trim().Trim('\uFEFF').ToUpperInvariant()).ToList();
            var at = new[] { "PROJECT", "FILENAME", "STATUS", "SIMULATED" }.Select(h => head.IndexOf(h)).ToArray();
            lists.WriteLine(Path.GetFileName(path) + "\t" + (at[1] >= 0 ? "1" : "0"));
            if (at[1] < 0) continue;
            foreach (var r in rows.Skip(1)) { reports.WriteLine(Path.GetFileName(path) + "\t" + string.Join("\t", at.Select(i => i >= 0 && i < r.Count ? Clean(r[i]) : ""))); n++; }
        }
        log($"    raw P2Reports: {n:N0} rows");

        void Table(string name, string cs, string sql)
        {
            using var k = new SqlConnection(cs);
            k.Open();
            using var cmd = k.CreateCommand();
            cmd.CommandText = sql;
            Write(cmd, dir, name, log);
        }
    }

    private static void Write(DbCommand cmd, string dir, string name, Action<string> log)
    {
        var started = DateTime.Now;
        cmd.CommandTimeout = 600;
        using var r = cmd.ExecuteReader();
        using var w = new StreamWriter(Path.Combine(dir, name + ".tsv"), false, new UTF8Encoding(false));
        var n = 0;
        while (r.Read())
        {
            w.WriteLine(string.Join('\t', Enumerable.Range(0, r.FieldCount).Select(i => r.IsDBNull(i) ? "" : r.GetValue(i) switch
            {
                DateTime d => d.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture),
                IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
                var v => Clean(v.ToString() ?? ""),
            })));
            n++;
        }
        log($"    raw {name}: {n:N0} rows in {(DateTime.Now - started).TotalSeconds:N0} s");
    }

    /// <summary>One line, so a key or a cell survives the tab-separated file.</summary>
    internal static string Clean(string? s) => (s ?? "").Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ').Trim();

    /// <summary>A plain CSV reader of this file's own: quotes, doubled quotes, commas and line ends inside quotes.</summary>
    private static List<List<string>> Csv(string text)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var cell = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted) { if (c != '"') cell.Append(c); else if (i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; } else quoted = false; }
            else if (c == '"') quoted = true;
            else if (c == ',') { row.Add(cell.ToString()); cell.Clear(); }
            else if (c == '\n') { row.Add(cell.ToString().TrimEnd('\r')); cell.Clear(); if (row.Any(x => x.Trim().Length > 0)) rows.Add(row); row = new List<string>(); }
            else cell.Append(c);
        }
        row.Add(cell.ToString());
        if (row.Any(x => x.Trim().Length > 0)) rows.Add(row);
        return rows;
    }
}
