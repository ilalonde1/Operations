#nullable enable
using System.Data;
using System.Data.Odbc;
using System.Globalization;
using Kor.Operations.App.Options;
using Kor.Operations.Data;
using Kor.Operations.Financials;
using static Kor.Operations.Data.DataReaderHelpers;
using static Kor.Operations.Financials.LaborCodes;

namespace Kor.Operations.PMTools;

public sealed class ProjectAnalyticsService
{
    private readonly DeltekOdbcOptions _opts;
    private readonly string _catalog;
    // The US dollar rule (FxRates; row 10572), RE-READ at the top of every load of the project rows: this service lives as long
    // as the MCP server (a singleton there), so a read kept from the constructor would hold the start-up rate until a restart
    // and the old year after 1 January (code review 22 Dec, B1). A job's fee and totals to date are positions as of today and
    // convert at the rate of today's year; its billing by month converts each month at its own year's rate.
    // 3-9 (third review, 23 Dec): the read is handed back with the rows and passed on to AttachRevenueTimelines. It was held in a field
    // that every load replaced, so two requests at once could mix two reads in one answer. No field here may hold a rate.
    private readonly FinancialsOptions? _financialsOpts;
    private readonly double _overheadRate;
    private readonly HistoricalPeerBudgetEstimator? _peerBudgetEstimator;

    public ProjectAnalyticsService(
        DeltekOdbcOptions opts,
        FinancialsOptions? financialsOpts = null,
        HistoricalPeerBudgetEstimator? peerBudgetEstimator = null)
    {
        _opts = opts ?? throw new ArgumentNullException(nameof(opts));
        _catalog = DeltekCatalogValidator.ResolveCatalog(opts.Catalog);
        _financialsOpts = financialsOpts;
        _overheadRate = FinancialsOverheadRate.ParseOrDefault(financialsOpts?.PnLOverheadRate);
        _peerBudgetEstimator = peerBudgetEstimator;
    }

    /// <summary>The project rows and the US dollar rates they were converted at.</summary>
    public sealed record ProjectRowsRead(List<HistoricalProjectRow> Rows, FxRates Rates);

    public List<HistoricalProjectRow> LoadProjectRowsSync(CancellationToken ct, out FxRates rates)
    {
        rates = FxRates.Load(_financialsOpts);   // one read for this load; never the read of an earlier one
        var usdToCadRate = rates.PositionRate();
        var u1 = _opts.EngRate;
        var u2 = _opts.DraftRate;
        var u3 = (u1 > 0 && u2 > 0) ? 1.0 / (1.0 / u1 + 1.0 / u2) : 0.0;

        var rows = new List<HistoricalProjectRow>();
        using var cn = CreateConnection();
        cn.Open();

        using var cmd = cn.CreateCommand();
        cmd.CommandTimeout = SqlTimeouts.Batch;
        // "# Insp" is DAYS CHARGED (row 2417), from the ONE query InspectionDaysSql (D01, row 2451; shared
        // with FinancialsService; per WBS1 - the Inspections page aggregates per LEFT(WBS1,5) in
        // InspectionCountRules, on purpose). Its dates are this query's ONLY positional parameters.
        InspectionDaysSql.AddDateParameters(cmd, DateTime.Now);
        cmd.CommandText = $@"
SELECT
    pr.WBS1,
    pr.Name,
    em.FirstName,
    em.LastName,
    pr.ProjMgr,
    pctf.CustProjectPhase,
    pr.Status,
    pr.OpenDate,
    pr.CloseDate,
    pr.Fee,
    ISNULL(billed.FeeBilled, 0)   AS FeeBilled,
    ISNULL(labor.EngHrs, 0)       AS EngHrs,
    ISNULL(labor.DraftHrs, 0)     AS DraftHrs,
    ISNULL(labor.InspHrs, 0)      AS InspHrs,
    ISNULL(labor.DocPrepHrs, 0)   AS DocPrepHrs,
    ISNULL(labor.GenHrs, 0)       AS GenHrs,
    ISNULL(labor.AdminHrs, 0)     AS AdminHrs,
    ISNULL(labor.NonBillHrs, 0)   AS NonBillHrs,
    ISNULL(labor.TotalAllHrs, 0)  AS TotalAllHrs,
    ISNULL(labor.BillableHrs, 0)  AS BillableHrs,
    ISNULL(sub.SupplierCost, 0)   AS SubCost,
    ISNULL(ar.ArTotal, 0)         AS ArTotal,
    ISNULL(ar.ArCurrent, 0)       AS ArCurrent,
    ISNULL(ar.Ar31To60, 0)        AS Ar31To60,
    ISNULL(ar.Ar61To90, 0)        AS Ar61To90,
    ISNULL(ar.Ar90Plus, 0)        AS Ar90Plus,
    ISNULL(billed.UnpostedFeeBilled, 0) AS UnpostedFeeBilled,
    pctf.CustConstructionType,
    pctf.CustProjectCategory,
    pctf.CustDraftingType,
    em2.FirstName AS DmFirstName,
    em2.LastName AS DmLastName,
    pctf.CustDraftingManager,
    ISNULL(inspCnt.TotalInspections, 0) AS TotalInspections,
    ISNULL(inspCnt.LastMonthInspections, 0) AS LastMonthInspections,
    pr.ClientID,
    ISNULL(hourly.HourlyRevenue, 0) AS HourlyRevenue,
    pr.Org,
    ISNULL(owed.OpenDebit, 0) AS ArOpenDebit,
    ISNULL(owed.AgedDebit, 0) AS ArAgedDebit,
    ISNULL(labor.LaborCost, 0) + ISNULL(earlier.LaborCost, 0) AS LaborCost,
    ISNULL(earlier.LaborRows, 0) AS LaborRowsBeforeTimesheets,
    labor.FirstTime, labor.LastTime, invDates.FirstInv, invDates.LastInv,
    ISNULL(ar.ArUndated, 0)       AS ArUndated,
    ISNULL(owed.UndatedDebit, 0)  AS ArUndatedDebit
FROM [{_catalog}].dbo.PR pr
LEFT JOIN [{_catalog}].dbo.ProjectCustomTabFields pctf
    ON pctf.WBS1 = pr.WBS1
   AND (pctf.WBS2 IS NULL OR LTRIM(RTRIM(pctf.WBS2)) = '')
   AND (pctf.WBS3 IS NULL OR LTRIM(RTRIM(pctf.WBS3)) = '')
LEFT JOIN [{_catalog}].dbo.EMMain em
    ON em.Employee = pr.ProjMgr
LEFT JOIN [{_catalog}].dbo.EMMain em2
    ON em2.Employee = pctf.CustDraftingManager
LEFT JOIN (
    -- D17 (Codex 20 Dec) and the Deltek proof's P1 (21 Dec): issued invoices, the Overview's basis, one shared query.
{BillingSql.BilledPerWbs1(_catalog)}
) billed ON billed.WBS1 = pr.WBS1
LEFT JOIN (
    SELECT WBS1,
        SUM(CASE WHEN LaborCode IN ({Engineering}, {Checking}) THEN COALESCE(RegHrs,0)+COALESCE(OvtHrs,0)+COALESCE(SpecialOvtHrs,0) ELSE 0 END) AS EngHrs,
        SUM(CASE WHEN LaborCode = {Drafting} THEN COALESCE(RegHrs,0)+COALESCE(OvtHrs,0)+COALESCE(SpecialOvtHrs,0) ELSE 0 END) AS DraftHrs,
        SUM(CASE WHEN LaborCode = {Inspection} THEN COALESCE(RegHrs,0)+COALESCE(OvtHrs,0)+COALESCE(SpecialOvtHrs,0) ELSE 0 END) AS InspHrs,
        SUM(CASE WHEN LaborCode = {DocPrep} THEN COALESCE(RegHrs,0)+COALESCE(OvtHrs,0)+COALESCE(SpecialOvtHrs,0) ELSE 0 END) AS DocPrepHrs,
        SUM(CASE WHEN LaborCode = {General} THEN COALESCE(RegHrs,0)+COALESCE(OvtHrs,0)+COALESCE(SpecialOvtHrs,0) ELSE 0 END) AS GenHrs,
        SUM(CASE WHEN LaborCode = {Admin} THEN COALESCE(RegHrs,0)+COALESCE(OvtHrs,0)+COALESCE(SpecialOvtHrs,0) ELSE 0 END) AS AdminHrs,
        SUM(CASE WHEN LaborCode = {NonBillable} THEN COALESCE(RegHrs,0)+COALESCE(OvtHrs,0)+COALESCE(SpecialOvtHrs,0) ELSE 0 END) AS NonBillHrs,
        SUM(COALESCE(RegHrs,0)+COALESCE(OvtHrs,0)+COALESCE(SpecialOvtHrs,0))                                           AS TotalAllHrs,
        SUM(CASE WHEN LaborCode NOT IN ({Admin}, {NonBillable})
              AND WBS1 NOT LIKE '[A-Z]%'
              AND WBS1 NOT LIKE '9[A-Z]%'
              AND WBS1 NOT LIKE '99%'
             THEN COALESCE(RegHrs,0)+COALESCE(OvtHrs,0)+COALESCE(SpecialOvtHrs,0) ELSE 0 END) AS BillableHrs,
        SUM(CASE WHEN LaborCode IN ({Engineering}, {Checking}, {Drafting}, {Inspection}, {DocPrep}, {General})
             THEN COALESCE(RegAmt,0)+COALESCE(OvtAmt,0)+COALESCE(SpecialOvtAmt,0) ELSE 0 END) AS LaborCost,
        -- P1: the job's first and last timesheet date. Round 3, C4: of the lines that hold hours (54,279 of 287,609 lines hold none).
        MIN(CASE WHEN COALESCE(RegHrs,0)+COALESCE(OvtHrs,0)+COALESCE(SpecialOvtHrs,0) <> 0 THEN TransDate END) AS FirstTime,
        MAX(CASE WHEN COALESCE(RegHrs,0)+COALESCE(OvtHrs,0)+COALESCE(SpecialOvtHrs,0) <> 0 THEN TransDate END) AS LastTime
    FROM [{_catalog}].dbo.tkDetail
    WHERE COALESCE(LineItemApprovalStatus,'') <> 'R'
      AND {JobCostSql.NotAfterToday(DateTime.Today)} -- D31: nothing dated after today, as in the person's hours
    GROUP BY WBS1
) labor ON labor.WBS1 = pr.WBS1
LEFT JOIN (
{JobCostSql.LaborBeforeTimesheetsPerWbs1(_catalog)}
) earlier ON earlier.WBS1 = pr.WBS1
LEFT JOIN (
{JobCostSql.SuppliersPerWbs1(_catalog)}
) sub ON sub.WBS1 = pr.WBS1
LEFT JOIN (
    SELECT WBS1,
        SUM(COALESCE(InvBalanceSourceCurrency, 0)) AS ArTotal,
        SUM(CASE WHEN DATEDIFF(day, COALESCE(DueDate, InvoiceDate), {JobCostSql.Today(DateTime.Today)}) <= 30
                 THEN COALESCE(InvBalanceSourceCurrency,0) ELSE 0 END) AS ArCurrent,
        SUM(CASE WHEN DATEDIFF(day, COALESCE(DueDate, InvoiceDate), {JobCostSql.Today(DateTime.Today)}) BETWEEN 31 AND 60
                 THEN COALESCE(InvBalanceSourceCurrency,0) ELSE 0 END) AS Ar31To60,
        SUM(CASE WHEN DATEDIFF(day, COALESCE(DueDate, InvoiceDate), {JobCostSql.Today(DateTime.Today)}) BETWEEN 61 AND 90
                 THEN COALESCE(InvBalanceSourceCurrency,0) ELSE 0 END) AS Ar61To90,
        SUM(CASE WHEN DATEDIFF(day, COALESCE(DueDate, InvoiceDate), {JobCostSql.Today(DateTime.Today)}) > 90
                 THEN COALESCE(InvBalanceSourceCurrency,0) ELSE 0 END) AS Ar90Plus,
        -- 3-18 (third review, 23 Dec): with neither date an invoice is in no bucket above; it is shown apart.
        SUM(CASE WHEN COALESCE(DueDate, InvoiceDate) IS NULL
                 THEN COALESCE(InvBalanceSourceCurrency,0) ELSE 0 END) AS ArUndated
    FROM [{_catalog}].dbo.AR
    WHERE ABS(COALESCE(InvBalanceSourceCurrency, 0)) > 0.004
    GROUP BY WBS1
) ar ON ar.WBS1 = pr.WBS1
LEFT JOIN (
    -- D23: what is owed. Each invoice is netted first (an AR row is a phase's share of the balance); an invoice left in
    -- credit counts as nothing, so it never offsets another invoice's debt. The balances above are net.
    SELECT inv.WBS1,
        SUM(CASE WHEN inv.Balance > 0.004 THEN inv.Balance ELSE 0 END) AS OpenDebit,
        SUM(CASE WHEN inv.Balance > 0.004 AND inv.DaysPastDue > 90 THEN inv.Balance ELSE 0 END) AS AgedDebit,
        SUM(CASE WHEN inv.Balance > 0.004 AND inv.DaysPastDue IS NULL THEN inv.Balance ELSE 0 END) AS UndatedDebit
    FROM (
        SELECT WBS1, Invoice,
            SUM(COALESCE(InvBalanceSourceCurrency, 0)) AS Balance,
            DATEDIFF(day, MAX(COALESCE(DueDate, InvoiceDate)), {JobCostSql.Today(DateTime.Today)}) AS DaysPastDue
        FROM [{_catalog}].dbo.AR
        GROUP BY WBS1, Invoice
    ) inv
    GROUP BY inv.WBS1
) owed ON owed.WBS1 = pr.WBS1
LEFT JOIN (
{InspectionDaysSql.PerWbs1(_catalog)}
) inspCnt ON inspCnt.WBS1 = pr.WBS1
LEFT JOIN (
{BillingSql.HourlyPerWbs1(_catalog)}
) hourly ON hourly.WBS1 = pr.WBS1
LEFT JOIN (
    -- P1 (round 2): the first and last invoice date of the job, by the one invoice rule (BillingSql).
    SELECT WBS1, MIN(TransDate) AS FirstInv, MAX(TransDate) AS LastInv
    FROM [{_catalog}].dbo.LedgerAR
    WHERE {BillingSql.IsInvoice()}
    GROUP BY WBS1
) invDates ON invDates.WBS1 = pr.WBS1
WHERE (pr.WBS2 IS NULL OR LTRIM(RTRIM(pr.WBS2)) = '')
  AND (pr.WBS3 IS NULL OR LTRIM(RTRIM(pr.WBS3)) = '') -- 3-10b: the job's own row, as the Overview's reads hold it
  AND pr.WBS1 NOT LIKE '[A-Z]%'
  AND pr.WBS1 NOT LIKE '9[A-Z]%'
  AND pr.WBS1 NOT LIKE '99%'
ORDER BY pr.Fee DESC;";

        using var reg = ct.Register(() => { try { cmd.Cancel(); } catch { } });
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            ct.ThrowIfCancellationRequested();
            var wbs1 = GetTrimmed(r, 0);
            if (string.IsNullOrWhiteSpace(wbs1)) continue;

            var org = GetTrimmed(r, 37);
            var fx = OrgFx.IsUsaOrg(org) ? usdToCadRate : 1.0;
            var fee = GetDouble(r, 9) * fx;
            var hourlyRev = GetDouble(r, 36) * fx;

            // D18 (Ian 21 Dec, #157839): the Overview's budget rule, one method for both screens (fee + hourly in the
            // job's currency, converted to CAD inside the rule before it is divided by the CAD target rate).
            var feeInJobCurrency = GetDouble(r, 9) + GetDouble(r, 36);
            var estEng = AnalyticsThresholds.TargetRateBudgetHours(feeInJobCurrency, org, usdToCadRate, _opts.TargetBillingRate, u3, u1);
            var estDraft = AnalyticsThresholds.TargetRateBudgetHours(feeInJobCurrency, org, usdToCadRate, _opts.TargetBillingRate, u3, u2);

            rows.Add(new HistoricalProjectRow
            {
                Wbs1 = wbs1,
                Name = GetTrimmed(r, 1),
                Pm = BuildPmDisplay(GetTrimmed(r, 4), GetTrimmed(r, 2), GetTrimmed(r, 3)),
                PmId = GetTrimmed(r, 4),
                Phase = GetTrimmed(r, 5),
                Status = GetTrimmed(r, 6),
                OpenDate = GetDate(r, 7),
                CloseDate = GetDate(r, 8),
                FirstWorkDate = HistoricalProjectRow.Earliest(GetDate(r, 42), GetDate(r, 44)),
                LastWorkDate = HistoricalProjectRow.Latest(GetDate(r, 43), GetDate(r, 45)),
                Fee = fee,
                HourlyRevenue = hourlyRev,
                FeeBilled = GetDouble(r, 10) * fx,
                EngHrs = GetDouble(r, 11),
                DraftHrs = GetDouble(r, 12),
                InspHrs = GetDouble(r, 13),
                DocPrepHrs = GetDouble(r, 14),
                GenHrs = GetDouble(r, 15),
                AdminHrs = GetDouble(r, 16),
                NonBillHrs = GetDouble(r, 17),
                TotalAllHrs = GetDouble(r, 18),
                BillableHrs = GetDouble(r, 19),
                SubCost = GetDouble(r, 20) * fx,
                LaborCost = GetDouble(r, 40) * fx,
                LaborRowsBeforeTimesheets = (int)GetDouble(r, 41),
                OverheadRate = _overheadRate,
                ArTotal = GetDouble(r, 21) * fx,
                ArCurrent = GetDouble(r, 22) * fx,
                Ar31To60 = GetDouble(r, 23) * fx,
                Ar61To90 = GetDouble(r, 24) * fx,
                Ar90Plus = GetDouble(r, 25) * fx,
                ArOpenDebit = GetDouble(r, 38) * fx,
                ArAgedDebit = GetDouble(r, 39) * fx,
                ArUndated = GetDouble(r, 46) * fx,
                ArUndatedDebit = GetDouble(r, 47) * fx,
                UnpostedFeeBilled = GetDouble(r, 26) * fx,
                ConstructionType = GetTrimmed(r, 27),
                ProjectCategory = GetTrimmed(r, 28),
                DraftingType = GetTrimmed(r, 29),
                DraftingManager = BuildPmDisplay(GetTrimmed(r, 32), GetTrimmed(r, 30), GetTrimmed(r, 31)),
                DraftingManagerId = GetTrimmed(r, 32),
                TotalInspections = (int)GetDouble(r, 33),
                LastMonthInspections = (int)GetDouble(r, 34),
                ClientId = GetTrimmed(r, 35),
                EstEngBudget = estEng,
                EstDraftBudget = estDraft,
                Org = org,
            });
        }

        ApplyPeerBudgetEstimates(rows);
        return rows;
    }

    /// <summary>The rows alone, for a caller that attaches no invoice months.</summary>
    public List<HistoricalProjectRow> LoadProjectRowsSync(CancellationToken ct) => LoadProjectRowsSync(ct, out _);

    /// <summary>The rows with the rates they were converted at, for AttachRevenueTimelines (3-9).</summary>
    public ProjectRowsRead LoadProjectRowsAndRatesSync(CancellationToken ct)
    {
        var rows = LoadProjectRowsSync(ct, out var rates);
        return new ProjectRowsRead(rows, rates);
    }

    public Dictionary<string, List<PeriodRevenue>> LoadRevenueTimelineSync(CancellationToken ct)
    {
        var result = new Dictionary<string, List<PeriodRevenue>>(StringComparer.OrdinalIgnoreCase);
        using var cn = CreateConnection();
        cn.Open();
        using var cmd = cn.CreateCommand();
        cmd.CommandTimeout = SqlTimeouts.Batch;
        // Finding 9: the months are the job's invoices, the same rule as its Billed (BillingSql). They were PRSummaryMain's
        // "earned", which counts billing moved between phases twice (31113-02: 14,675 shown, 10,000 invoiced).
        cmd.CommandText = $"{BillingSql.BilledPerPeriodAndWbs1(_catalog)}\nORDER BY WBS1, Period;";

        using var reg = ct.Register(() => { try { cmd.Cancel(); } catch { } });
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            ct.ThrowIfCancellationRequested();
            var wbs1 = GetTrimmed(r, 1);
            if (string.IsNullOrWhiteSpace(wbs1)) continue;
            var billed = GetDouble(r, 2);
            if (billed == 0) continue;

            if (!result.TryGetValue(wbs1, out var list))
                result[wbs1] = list = new List<PeriodRevenue>();
            list.Add(new PeriodRevenue(GetTrimmed(r, 0), billed));
        }

        return result;
    }

    public void AttachRevenueTimelines(List<HistoricalProjectRow> rows, Dictionary<string, List<PeriodRevenue>> timeline)
        => AttachRevenueTimelines(rows, timeline, FxRates.Load(_financialsOpts));

    /// <param name="rates">The rates the rows were converted at (3-9).</param>
    public void AttachRevenueTimelines(List<HistoricalProjectRow> rows, Dictionary<string, List<PeriodRevenue>> timeline, FxRates rates)
    {
        foreach (var row in rows)
        {
            if (!timeline.TryGetValue(row.Wbs1, out var periods)) continue;
            if (OrgFx.IsUsaOrg(row.Org))
            {
                var fx = rates;
                var position = fx.PositionRate();
                row.RevenueTimeline = periods
                    .Select(p =>
                    {
                        // 3-8: the rate with its reason; a period of no year says that it has none.
                        var rate = fx.ForPeriod(p.Period);
                        return new PeriodRevenue(p.Period, p.Billed * rate.RateAsDouble)
                        {
                            BilledAtFeeRate = p.Billed * position,
                            RateNote = rate.Basis == FxRateBasis.CurrentYearForNoYear ? FinancialCaveats.NoYearInvoicesNote : "",
                        };
                    })
                    .ToList();
            }
            else
            {
                row.RevenueTimeline = periods;
            }
        }
    }

    /// <summary>The firm's billing by month, newest first, over client jobs only (PrSummaryPeriod.IsClientJob, the rule of the
    /// Forecast and get_earned_vs_invoiced), from rows that hold their months in CAD (AttachRevenueTimelines).</summary>
    public static IReadOnlyList<(string Period, double Billed, int Projects)> ClientBillingByPeriod(IEnumerable<HistoricalProjectRow> rows)
        => rows.Where(r => PrSummaryPeriod.IsClientJob(r.Wbs1))
            .SelectMany(r => r.RevenueTimeline ?? new List<PeriodRevenue>())
            .GroupBy(p => p.Period, StringComparer.Ordinal)
            .Select(g => (Period: g.Key, Billed: g.Sum(p => p.Billed), Projects: g.Count()))
            .OrderByDescending(p => p.Period, StringComparer.Ordinal)
            .ToList();

    private void ApplyPeerBudgetEstimates(List<HistoricalProjectRow> rows)
    {
        // D18 (Ian 21 Dec, #157839): Analytics follows the Overview's mode. In target-rate mode (the default) every
        // budget is the formula; peers replace it only when the Overview is in peer mode. Peers used to replace the
        // formula whenever 3+ existed, so the two screens showed different budgets for the same job.
        if (_peerBudgetEstimator == null || _opts.UseTargetRateBudget)
            return;

        var peerPool = PeerPool(rows);
        foreach (var row in rows)
        {
            var (peerEng, peerDraft, pc) = _peerBudgetEstimator(
                row.TotalFee,   // 3-10a: the fee the pool and the "similar jobs" list compare
                row.Phase,
                row.ConstructionType,
                row.ProjectCategory,
                peerPool,
                row.Wbs1);
            if (pc >= AnalyticsThresholds.MinPeerCount)
            {
                row.EstEngBudget = peerEng;
                row.EstDraftBudget = peerDraft;
                row.BudgetPeerCount = pc;
            }
        }
    }

    /// <summary>The jobs a budget from similar jobs may be taken from: the ones the screen's "similar jobs" list is drawn from, by the
    /// same test and on the same fee (3-10a, third review, 23 Dec). It kept jobs with labour before 2019, whose hours are not whole, and
    /// compared the fee before overage. Used only when the Overview's budgets are set to similar jobs.</summary>
    public static List<HistoricalPeerProject> PeerPool(IReadOnlyList<HistoricalProjectRow> rows)
    {
        var peerPool = new List<HistoricalPeerProject>();
        foreach (var row in rows)
        {
            if (!row.IsSimilarJobCandidate) continue;
            peerPool.Add(new HistoricalPeerProject
            {
                Wbs1 = row.Wbs1,
                Fee = row.TotalFee,
                Phase = (row.Phase ?? "").Trim(),
                ConstructionType = (row.ConstructionType ?? "").Trim(),
                ProjectCategory = (row.ProjectCategory ?? "").Trim(),
                EngHrs = row.EngHrs,
                DraftHrs = row.DraftHrs,
            });
        }
        return peerPool;
    }

    private OdbcConnection CreateConnection()
    {
        var dsn = string.IsNullOrWhiteSpace(_opts.Dsn) ? "Deltek" : _opts.Dsn;
        var factory = new VpOdbcDsnFactory(dsn, _opts.User ?? "", _opts.Password ?? "", () => new Dictionary<string, string>());
        return factory.Create();
    }

    internal static string BuildPmDisplay(string pmId, string first, string last)
    {
        var full = $"{first} {last}".Trim();
        return !string.IsNullOrWhiteSpace(full) ? full : pmId;
    }

    private static DateTime? GetDate(IDataRecord r, int i)
    {
        if (r.IsDBNull(i)) return null;
        var v = r.GetValue(i);
        if (v is DateTime dt) return dt;
        return DateTime.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
            ? parsed
            : null;
    }
}
