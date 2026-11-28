#nullable enable
using System;
using System.Data.Odbc;

namespace Kor.Operations.PMTools;

/// <summary>
/// D01 (row 2451): the ONE Deltek query for "# Insp" = DAYS CHARGED (row 2417): distinct dates with
/// inspection time (labour code 40) on the project, hours &gt; 0, not rejected, not in the future, in
/// total and in the previous calendar month. It was written out twice, identically, in
/// FinancialsService.LoadInspectionCountsSync and ProjectAnalyticsService.
///
/// Keyed PER WBS1, deliberately: the Financials and Workload Meeting grids and Historical Analytics show
/// one row per WBS1, so a root-project key would put the whole job's days on every sub-number row and
/// double count when summed. The Inspections page (PMTools/Inspections/InspectionCountRules) is the
/// other implementation and aggregates per LEFT(WBS1,5), because it reports one number per job; that is
/// right for it. Do not "fix" either into the other.
/// </summary>
public static class InspectionDaysSql
{
    /// <summary>SELECT WBS1, TotalInspections, LastMonthInspections ... GROUP BY WBS1. It takes three
    /// positional DateTime parameters, first and in this order (<see cref="AddDateParameters"/>): last
    /// month's start, this month's start, tomorrow. <paramref name="andWhere"/> (e.g. "AND WBS1 IN (?,?)")
    /// goes after them, so its parameters are added after the dates.</summary>
    public static string PerWbs1(string catalog, string andWhere = "") => $@"
SELECT WBS1,
    COUNT(DISTINCT TransDate) AS TotalInspections,
    COUNT(DISTINCT CASE WHEN TransDate >= ? AND TransDate < ? THEN TransDate END) AS LastMonthInspections
FROM [{catalog}].dbo.tkDetail
WHERE LaborCode = {Kor.Operations.Financials.LaborCodes.Inspection}
  AND COALESCE(LineItemApprovalStatus,'') <> 'R'
  AND RegHrs + OvtHrs + SpecialOvtHrs > 0
  AND TransDate < ?
  {andWhere}
GROUP BY WBS1";

    /// <summary>
    /// Row 2454: the inspection allowance, read BESIDE the days charged (the one copy of this SELECT; the
    /// Inspections page reads it too). One row per WBS1 at project level (WBS2 blank): WBS1,
    /// CustInspectionsIncludedinFee, CustHasInspectionVisitLimit. Classify with <see cref="InspectionAllowanceRules"/>.
    /// <paramref name="andWhere"/> (e.g. "AND WBS1 IN (?,?)") is its only parameterised part.
    /// </summary>
    public static string AllowancePerWbs1(string catalog, string andWhere = "") => $@"
SELECT WBS1, CustInspectionsIncludedinFee, CustHasInspectionVisitLimit
FROM [{catalog}].dbo.ProjectCustomTabFields
WHERE ISNULL(WBS2, '') = ''
  {andWhere}";

    /// <summary>The three dates <see cref="PerWbs1"/> binds, as DateTime: an OdbcType.Date parameter binds
    /// silently empty against Deltek.</summary>
    public static void AddDateParameters(OdbcCommand cmd, DateTime now)
    {
        var thisMonth = new DateTime(now.Year, now.Month, 1);
        cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.DateTime, Value = thisMonth.AddMonths(-1) });
        cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.DateTime, Value = thisMonth });
        cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.DateTime, Value = now.Date.AddDays(1) });
    }
}
