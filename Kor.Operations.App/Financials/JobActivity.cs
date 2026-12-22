#nullable enable
using System;
using System.Collections.Generic;
using System.Data.Odbc;
using System.Globalization;
using System.Threading;
using Kor.Operations.Data;

namespace Kor.Operations.Financials;

/// <summary>When a job was first and last invoiced and last had time booked, from Deltek (round 2, accountant: A5, A10).</summary>
public sealed record JobActivity(DateTime? FirstInvoice, DateTime? LastInvoice, DateTime? LastTime)
{
    /// <summary>The later of the last invoice and the last time entry; null when the job has neither.</summary>
    public DateTime? Last => LastInvoice is DateTime i && LastTime is DateTime t ? (i > t ? i : t) : LastInvoice ?? LastTime;
}

/// <summary>
/// One read of job activity for the Financials snapshot: per job, its invoice dates and last time entry; and the number of
/// people who logged production time lately (A6). Invoices are BillingSql's (LedgerAR, the five accounts); time is tkDetail,
/// rejected lines left out, nothing dated after today.
/// </summary>
public sealed class JobActivitySet
{
    public const int HeadcountWeeks = 12;
    public const int IdleMonths = 6;

    public Dictionary<string, JobActivity> ByWbs1 { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>People with engineering, drafting or checking hours above zero in the last <see cref="HeadcountWeeks"/> weeks.</summary>
    public int ProductionHeadcount { get; set; }

    public JobActivity? Of(string wbs1) => ByWbs1.TryGetValue((wbs1 ?? "").Trim(), out var a) ? a : null;

    /// <summary>A10: no time and no invoice since <paramref name="today"/> less <see cref="IdleMonths"/> months (or never).</summary>
    public static bool IsIdle(DateTime? lastActivity, DateTime today) => !(lastActivity >= today.Date.AddMonths(-IdleMonths));

    internal static string InvoiceDatesSql(string catalog) => $@"SELECT WBS1, MIN(TransDate), MAX(TransDate)
FROM [{catalog}].dbo.LedgerAR
WHERE {BillingSql.IsInvoice()}
GROUP BY WBS1";

    internal static string TimeDatesSql(string catalog, DateTime today) => $@"SELECT WBS1, MAX(TransDate)
FROM [{catalog}].dbo.tkDetail
WHERE COALESCE(LineItemApprovalStatus,'') <> 'R'
  AND COALESCE(RegHrs,0) + COALESCE(OvtHrs,0) + COALESCE(SpecialOvtHrs,0) <> 0
  AND TransDate < DATEADD(day, 1, {JobCostSql.Today(today)})
GROUP BY WBS1";

    internal static string ProductionHeadcountSql(string catalog, DateTime today) => $@"SELECT COUNT(*) FROM (
    SELECT Employee
    FROM [{catalog}].dbo.tkDetail
    WHERE COALESCE(LineItemApprovalStatus,'') <> 'R'
      AND LaborCode IN ({LaborCodes.Engineering}, {LaborCodes.Drafting}, {LaborCodes.Checking})
      AND TransDate > DATEADD(day, -{HeadcountWeeks * 7}, {JobCostSql.Today(today)})
      AND TransDate < DATEADD(day, 1, {JobCostSql.Today(today)})
    GROUP BY Employee
    HAVING SUM(COALESCE(RegHrs,0) + COALESCE(OvtHrs,0) + COALESCE(SpecialOvtHrs,0)) > 0
) people";

    internal static JobActivitySet Load(VpOdbcDsnFactory factory, string catalog, DateTime today, CancellationToken ct)
    {
        var set = new JobActivitySet();
        using var cn = factory.Create();
        try { cn.Open(); }
        catch (OdbcException ex) { throw new InvalidOperationException("ODBC connection failed (job activity).", ex); }

        var invoices = new Dictionary<string, (DateTime? First, DateTime? Last)>(StringComparer.OrdinalIgnoreCase);
        using (var cmd = cn.CreateCommand())
        {
            cmd.CommandTimeout = SqlTimeouts.Batch;
            cmd.CommandText = InvoiceDatesSql(catalog);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                ct.ThrowIfCancellationRequested();
                if (r.IsDBNull(0)) continue;
                invoices[Convert.ToString(r.GetValue(0), CultureInfo.InvariantCulture)!.Trim()] = (Date(r, 1), Date(r, 2));
            }
        }
        var time = new Dictionary<string, DateTime?>(StringComparer.OrdinalIgnoreCase);
        using (var cmd = cn.CreateCommand())
        {
            cmd.CommandTimeout = SqlTimeouts.Batch;
            cmd.CommandText = TimeDatesSql(catalog, today);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                ct.ThrowIfCancellationRequested();
                if (r.IsDBNull(0)) continue;
                time[Convert.ToString(r.GetValue(0), CultureInfo.InvariantCulture)!.Trim()] = Date(r, 1);
            }
        }
        using (var cmd = cn.CreateCommand())
        {
            cmd.CommandTimeout = SqlTimeouts.Batch;
            cmd.CommandText = ProductionHeadcountSql(catalog, today);
            set.ProductionHeadcount = Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
        }
        foreach (var (wbs1, i) in invoices)
            set.ByWbs1[wbs1] = new JobActivity(i.First, i.Last, time.TryGetValue(wbs1, out var t) ? t : null);
        foreach (var (wbs1, t) in time)
            if (!set.ByWbs1.ContainsKey(wbs1)) set.ByWbs1[wbs1] = new JobActivity(null, null, t);
        return set;

        static DateTime? Date(OdbcDataReader r, int i) => r.IsDBNull(i) ? null : Convert.ToDateTime(r.GetValue(i), CultureInfo.InvariantCulture);
    }
}
