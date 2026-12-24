#nullable enable
using System;

namespace Kor.Operations.Financials;

/// <summary>
/// The one place each billing rule is written (row 10464, P1 of the Deltek proof, 21 Dec 2026). Two rules, two names:
///  - BILLED to date = the job's invoices: LedgerAR, TransType 'IN', accounts 4001, 4003, 4210, 4220 and 4240 (the settled
///    basis). Invoices are current, so nothing is added for months Deltek has not posted. The part of it in months with
///    no posted row for the job is returned beside it for information (nothing on 21 Dec 2026).
///  - EARNED = PRSummaryMain, row by row: BilledFee, or Revenue where BilledFee is 0. It is not billing: when Deltek moves
///    billing between phases, one phase holds the Revenue and the other the BilledFee, and a sum counts both. Read as
///    "billed", it was 18,806.96 too high over the active jobs.
/// A second copy of either expression fails OneDefinitionPerMetricTests.
/// </summary>
public static class BillingSql
{
    /// <summary>The five invoice accounts, as a SQL list of four-digit prefixes.</summary>
    public const string InvoiceAccountList = "'4001', '4003', '4210', '4220', '4240'";

    /// <summary>EARNED for one PRSummaryMain row.</summary>
    public static string Earned(string alias = "")
    {
        var p = Prefix(alias);
        return $"CASE WHEN {p}BilledFee <> 0 THEN {p}BilledFee ELSE COALESCE({p}Revenue, 0) END";
    }

    /// <summary>True for a LedgerAR row that is an invoice line on one of the five accounts.</summary>
    public static string IsInvoice(string alias = "")
    {
        var p = Prefix(alias);
        return $"{p}TransType = 'IN' AND LEFT(LTRIM(RTRIM(COALESCE({p}Account,''))), 4) IN ({InvoiceAccountList})";
    }

    /// <summary>
    /// BILLED to date, one row per WBS1: FeeBilled (invoices in months Deltek has posted for the job) and UnpostedFeeBilled
    /// (invoices in months with no posted row for the job). Their sum is every invoice, once. <paramref name="wbs1InList"/>
    /// is a list of ? placeholders; it appears TWICE, so bind the list twice. No trailing semicolon: usable as a subquery.
    /// </summary>
    public static string BilledPerWbs1(string catalog, string? wbs1InList = null)
    {
        var invoices = wbs1InList is null ? "" : $"WBS1 IN ({wbs1InList}) AND ";
        var posted = wbs1InList is null ? "" : $"WHERE WBS1 IN ({wbs1InList})";
        return $@"SELECT inv.WBS1,
       SUM(CASE WHEN posted.WBS1 IS NULL THEN 0 ELSE inv.InvAmt END) AS FeeBilled,
       SUM(CASE WHEN posted.WBS1 IS NULL THEN inv.InvAmt ELSE 0 END) AS UnpostedFeeBilled
FROM (
    SELECT WBS1, Period, SUM(-Amount) AS InvAmt
    FROM [{catalog}].dbo.LedgerAR
    WHERE {invoices}{IsInvoice()}
    GROUP BY WBS1, Period
) inv
LEFT JOIN (
    SELECT DISTINCT WBS1, Period
    FROM [{catalog}].dbo.PRSummaryMain
    {posted}
) posted ON posted.WBS1 = inv.WBS1 AND posted.Period = inv.Period
GROUP BY inv.WBS1";
    }

    /// <summary>
    /// The invoice lines of hourly work: those on a TASK (WBS2 and WBS3 both set) whose own fee is 0, as "FROM ... WHERE ..." with
    /// the ledger as l and the task as pr. A PHASE with a fee of 0 is not hourly work: KOR bills progress on the fixed fee
    /// there (job 40116-01: fee 49,000, all of it billed on 1.PD, whose own fee is 0), so counting it would double the fee.
    /// Hourly billing on such a phase, or on a job with no fee, still reaches the total through <see cref="JobFee.Total"/>.
    /// </summary>
    public static string HourlyInvoiceLines(string catalog) => $@"FROM [{catalog}].dbo.LedgerAR l
    INNER JOIN [{catalog}].dbo.PR pr ON pr.WBS1 = l.WBS1 AND pr.WBS2 = l.WBS2 AND pr.WBS3 = l.WBS3
    WHERE {IsInvoice("l")}
      AND pr.Fee = 0
      AND pr.WBS2 IS NOT NULL AND LTRIM(RTRIM(pr.WBS2)) <> ''
      AND pr.WBS3 IS NOT NULL AND LTRIM(RTRIM(pr.WBS3)) <> ''";

    /// <summary>(WBS1, amount) of each hourly invoice line on an extra (a phase starting with X); the list is bound once.</summary>
    public static string HourlyExtraLines(string catalog, string wbs1InList) => $@"SELECT l.WBS1, -l.Amount AS Amt
    {HourlyInvoiceLines(catalog)}
      AND l.WBS1 IN ({wbs1InList})
      AND LTRIM(pr.WBS2) LIKE 'X%'";

    /// <summary>Hourly billing per WBS1, above zero only. A given <paramref name="wbs1InList"/> is bound once. No trailing semicolon.</summary>
    public static string HourlyPerWbs1(string catalog, string? wbs1InList = null) => $@"SELECT l.WBS1, SUM(-l.Amount) AS HourlyRevenue
    {HourlyInvoiceLines(catalog)}{(wbs1InList is null ? "" : $"\n      AND l.WBS1 IN ({wbs1InList})")}
    GROUP BY l.WBS1
    HAVING SUM(-l.Amount) > 0";

    /// <summary>One job's invoices per phase and task (WBS2, WBS3; blank when the line is on the job or the phase itself).</summary>
    public static string BilledPerElement(string catalog) => $@"SELECT COALESCE(WBS2,''), COALESCE(WBS3,''), SUM(-Amount) AS Invoiced
FROM [{catalog}].dbo.LedgerAR
WHERE WBS1 = ? AND {IsInvoice()}
GROUP BY WBS2, WBS3
ORDER BY WBS2, WBS3";

    /// <summary>Invoices per (Period, WBS1), WBS1 as in LedgerAR: the billing history. No trailing semicolon.</summary>
    public static string BilledPerPeriodAndWbs1(string catalog) => $@"SELECT Period, WBS1, SUM(-Amount) AS InvAmt
FROM [{catalog}].dbo.LedgerAR
WHERE {IsInvoice()}
GROUP BY Period, WBS1";

    /// <summary>
    /// Row 10572, part 10: the invoices of the US-dollar jobs among <paramref name="wbs1InList"/> (a list of ? placeholders,
    /// bound once), one row per period of the invoice: Period, UsdInvoiced. The caller reads the year with the one period parser
    /// (FxRates.ReadPeriod), so 202513 is an amount of no year and not of 2025 (it was divided by 100 here). The same lines as BILLED to date
    /// (<see cref="BilledPerWbs1"/>: every invoice once, posted or not), so the years add up to those jobs' billed to date in
    /// US dollars. A job is US-dollar by its project record's Org, as everywhere. Read on demand for what a reader opens.
    /// </summary>
    public static string UsaBilledPerPeriod(string catalog, string wbs1InList) => $@"SELECT l.Period, SUM(-l.Amount) AS UsdInvoiced
FROM [{catalog}].dbo.LedgerAR l
JOIN [{catalog}].dbo.PR pr
  ON pr.WBS1 = l.WBS1 AND (pr.WBS2 IS NULL OR LTRIM(RTRIM(pr.WBS2)) = '') AND (pr.WBS3 IS NULL OR LTRIM(RTRIM(pr.WBS3)) = '')
WHERE l.WBS1 IN ({wbs1InList}) AND UPPER(LTRIM(RTRIM(COALESCE(pr.Org,'')))) = 'USA' AND {IsInvoice("l")}
GROUP BY l.Period";

    /// <summary>The latest accounting period (YYYYMM) with an invoice on a client job (PrSummaryPeriod.IsClientJob's rule).</summary>
    public static string LatestInvoicedPeriod(string catalog) => $@"SELECT MAX(Period) FROM [{catalog}].dbo.LedgerAR
WHERE {IsInvoice()}
  AND WBS1 NOT LIKE '[A-Z]%' AND WBS1 NOT LIKE '9[A-Z]%' AND WBS1 NOT LIKE '99%';";

    private static string Prefix(string alias) => string.IsNullOrEmpty(alias) ? "" : alias + ".";
}

/// <summary>
/// A job's total fee. Ian, 21 Dec 2026 (#158121): "what happens when there are overages past the original fixed fee - That's already
/// being calculated as part of the total fee." So it is the fixed fee, plus the work billed by the hour, plus anything billed
/// past those two: never less than what is billed, so nothing is unbilled below zero.
/// </summary>
public static class JobFee
{
    /// <param name="beforeOverage">The fixed fee plus the hourly work. Hours budgets and fee bands read this one: a budget made
    /// from billing already done proves nothing, so a job with no fee has no budget.</param>
    /// <param name="billed">Every invoice to date, in the same currency.</param>
    public static double Total(double beforeOverage, double billed) => Math.Max(beforeOverage, billed);
}

