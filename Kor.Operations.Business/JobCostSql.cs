#nullable enable
using System;
using System.Globalization;

namespace Kor.Operations.Financials;

/// <summary>
/// The one place each cost rule of a job is written (row 10464, findings 2 and 12). In the job's currency, one row per WBS1.
///  - SUPPLIER COSTS = the job's expense lines (accounts 5000 to 8999) in LedgerAP (supplier invoices), LedgerEX (staff expense
///    claims) and LedgerMisc (corrections, and the history loaded when Deltek was set up). Left out: lines Deltek does not post
///    (the second copy on a USA job, and the payment of an invoice), what KOR charges itself (units and in-house plotting:
///    5070, 5080, 6070) and bad debt (6930). It was SUM(apDetail.Amount), which is always CAD, sales tax and client refunds
///    (2005.01) included, and was multiplied by the USD rate again on a USA job.
///  - LABOUR BEFORE 2019 = PRSummaryMain.LaborCost up to 201812. Deltek's timesheets begin in January 2019; the labour before
///    that exists only as this posted total.
/// </summary>
public static class JobCostSql
{
    /// <summary>What KOR charges itself (plotting) and bad debt: an expense on the job, but no supplier is paid.</summary>
    public const string NotSupplierAccounts = "'5070', '5080', '6070', '6930'";

    /// <summary>The ledgers read; <see cref="SuppliersPerWbs1"/> binds a given list once for each.</summary>
    public static readonly string[] Ledgers = { "LedgerAP", "LedgerEX", "LedgerMisc" };

    /// <summary>(WBS1, SupplierCost). No trailing semicolon: usable as a subquery.</summary>
    public static string SuppliersPerWbs1(string catalog, string? wbs1InList = null)
        => "SELECT s.WBS1, SUM(s.Amount) AS SupplierCost\nFROM (\n"
           + string.Join("\n    UNION ALL\n", Array.ConvertAll(Ledgers, t => $@"    SELECT l.WBS1, l.Amount
    FROM [{catalog}].dbo.{t} l
    WHERE LTRIM(l.Account) LIKE '[5-8][0-9][0-9][0-9]%'
      AND LEFT(LTRIM(l.Account), 4) NOT IN ({NotSupplierAccounts})
      AND l.TransType <> 'UN'
      AND ({LedgerSql.PostsToGl("l")} OR l.TransType = 'HE'){(wbs1InList is null ? "" : $"\n      AND l.WBS1 IN ({wbs1InList})")}"))
           + "\n) s\nGROUP BY s.WBS1";

    /// <summary>(WBS1, LaborCost, LaborRows) posted before the timesheets begin; LaborRows counts the rows that hold labour, so a
    /// job whose early labour nets to zero is still known to have had some (A3). A given list is bound once. No trailing semicolon.</summary>
    public static string LaborBeforeTimesheetsPerWbs1(string catalog, string? wbs1InList = null) => $@"SELECT WBS1, SUM(COALESCE(LaborCost, 0)) AS LaborCost,
       SUM(CASE WHEN COALESCE(LaborCost, 0) <> 0 THEN 1 ELSE 0 END) AS LaborRows
FROM [{catalog}].dbo.PRSummaryMain
WHERE Period < 201901{(wbs1InList is null ? "" : $" AND WBS1 IN ({wbs1InList})")}
GROUP BY WBS1";

    /// <summary>Today, in SQL: the PC's local date (the caller passes DateTime.Today), written into the text as a date.
    /// Round 3, C2 (21 Dec 2026): it was the Deltek server's own date, already the next day late in the evening, so these
    /// reads covered a day more than the screens and the proof beside them. No SQL asks its server for the date
    /// (class check OneClockInSqlTests).</summary>
    public static string Today(DateTime today)
        => $"CAST('{today.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture)}' AS date)";

    /// <summary>A timesheet line up to today (the PC's date): a line dated later is not a cost yet.</summary>
    public static string NotAfterToday(DateTime today, string column = "TransDate") => $"{column} < DATEADD(day, 1, {Today(today)})";

    /// <summary>(WBS1, LaborCost): the direct labour of a job's profit, every job. The timesheet cost of labor codes 10 to 60, less
    /// rejected lines and lines dated after today (the date the caller passes), plus the labour before 2019. No trailing semicolon: usable as a subquery.</summary>
    public static string DirectLaborPerWbs1(string catalog, DateTime today) => $@"SELECT d.WBS1, SUM(d.LaborCost) AS LaborCost
FROM (
    SELECT WBS1, SUM(COALESCE(RegAmt,0) + COALESCE(OvtAmt,0) + COALESCE(SpecialOvtAmt,0)) AS LaborCost
    FROM [{catalog}].dbo.tkDetail
    WHERE LaborCode IN ({LaborCodes.Engineering}, {LaborCodes.Drafting}, {LaborCodes.Checking}, {LaborCodes.Inspection}, {LaborCodes.DocPrep}, {LaborCodes.General})
      AND COALESCE(LineItemApprovalStatus,'') <> 'R'
      AND {NotAfterToday(today)}
    GROUP BY WBS1
    UNION ALL
    -- Two columns on both sides of the UNION: the earlier-labour read also returns LaborRows (round 3, 21 Dec 2026:
    -- with three columns here SQL Server refused the whole Clients read).
    SELECT e.WBS1, e.LaborCost
    FROM (
    {LaborBeforeTimesheetsPerWbs1(catalog)}
    ) e
) d
GROUP BY d.WBS1";
}

/// <summary>
/// A job's profit, the same on every screen (finding 12: the Overview and Analytics gave 71 of 368 jobs opposite signs):
/// billed, less direct labour (labor codes 10 to 60), less supplier costs, less overhead at the firm's rate on that labour.
/// </summary>
public static class JobProfit
{
    public static double Of(double billed, double directLabor, double suppliers, double overheadRate)
        => billed - directLabor - suppliers - (directLabor * overheadRate);

    /// <summary>Profit as a share of billed; 0 when nothing is billed, or the billing is a net credit (finding 17).</summary>
    public static double Margin(double profit, double billed)
        => billed > AnalyticsThresholds.RoundingDollarFloor ? profit / billed : 0.0;
}

public static class FinancialsOverheadRate
{
    // AEC-industry typical overhead multiplier on direct labor: 1.50-1.75.
    // 1.65 is the midpoint. This comment used to say it is "what KOR's accountant
    // uses as the published firmwide rate"; no record of that was found on
    // 22 Dec 2026 (row 10572), and the review of the books put the implied rate
    // at about 1.10, so the rate is marked on screen as an assumption not yet
    // confirmed by accounting (FinancialCaveats.AssumeOverheadRate) and is NOT
    // changed. If Financials.PnL.OverheadRate is set in App.config,
    // that value wins. This is a multiplier on direct labor, not margin.
    public const double Default = 1.65;

    public static double ParseOrDefault(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return Default;
        if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v >= 0.0)
            return v;
        if (double.TryParse(raw, NumberStyles.Float, CultureInfo.CurrentCulture, out v) && v >= 0.0)
            return v;
        return Default;
    }
}
