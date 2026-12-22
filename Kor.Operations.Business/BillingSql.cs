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

    /// <summary>Invoices per (Period, WBS1), WBS1 as in LedgerAR: the billing history. No trailing semicolon.</summary>
    public static string BilledPerPeriodAndWbs1(string catalog) => $@"SELECT Period, WBS1, SUM(-Amount) AS InvAmt
FROM [{catalog}].dbo.LedgerAR
WHERE {IsInvoice()}
GROUP BY Period, WBS1";

    /// <summary>The latest accounting period (YYYYMM) with an invoice on a client job (PrSummaryPeriod.IsClientJob's rule).</summary>
    public static string LatestInvoicedPeriod(string catalog) => $@"SELECT MAX(Period) FROM [{catalog}].dbo.LedgerAR
WHERE {IsInvoice()}
  AND WBS1 NOT LIKE '[A-Z]%' AND WBS1 NOT LIKE '9[A-Z]%' AND WBS1 NOT LIKE '99%';";

    private static string Prefix(string alias) => string.IsNullOrEmpty(alias) ? "" : alias + ".";
}
