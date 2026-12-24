#nullable enable
#pragma warning disable SA1649
using System;
using System.Collections.Generic;
using System.Data.Odbc;
using System.Globalization;
using System.Linq;
using System.Threading;
using Kor.Operations.Data;
using Serilog;

namespace Kor.Operations.Financials.Loaders;

internal sealed record RevenueLoadResult(
    Dictionary<string, PrAgg> PrByPeriod,
    BuiltSeries Series,
    double Revenue30,
    double Revenue90,
    double Billed30,
    double Billed90,
    IReadOnlyList<TrendPayerAmountRow> RevenuePayerRows,
    IReadOnlyList<TrendPayerAmountRow> BilledPayerRows,
    Dictionary<string, string> PayerByWbs,
    // Real-time invoiced from LedgerAR for periods AFTER the latest closed
    // PRSummaryMain period — fills the gap between posted close and today.
    double LedgerArInvoicedSinceLatestPosted = 0.0,
    int LedgerArInvoicedSincePeriod = 0,
    // D56 (Codex 20 Dec): which parts were read. A failed part used to become empty data.
    bool SeriesLoaded = true,
    bool PayerRowsLoaded = true,
    bool RealtimeLoaded = true,
    // 1-11a (third review, 23 Dec): false when the accounting calendar could not be read. The months are then taken as
    // calendar months, which is right only if the accounting periods are calendar months, so the banner says it.
    bool CalendarLoaded = true)
{
    internal static readonly RevenueLoadResult Empty = new(
        new Dictionary<string, PrAgg>(StringComparer.OrdinalIgnoreCase),
        new BuiltSeries(new List<SeriesPeriod>()),
        0.0,
        0.0,
        0.0,
        0.0,
        new List<TrendPayerAmountRow>(),
        new List<TrendPayerAmountRow>(),
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
        SeriesLoaded: false,
        PayerRowsLoaded: false,
        RealtimeLoaded: false,
        CalendarLoaded: false);
}

internal static class RevenueLoader
{
    // D69 (Codex 20 Dec): the catalog is an argument (the loader's own, resolved once), not a process-wide static that
    // the last constructed loader overwrote for every other one.
    public static RevenueLoadResult Load(OdbcConnection cn, List<string> wbs1, FxRates rates, CancellationToken ct, string? catalog = null)
    {
        catalog = DeltekCatalogValidator.ResolveCatalog(catalog);
        Dictionary<string, CalRow> calendar;
        var calendarLoaded = true;
        // D56 (Codex 20 Dec): a cancellation is rethrown (it used to become empty data), and every failed part is
        // reported on the result (SeriesLoaded / PayerRowsLoaded / RealtimeLoaded) instead of arriving as zeros.
        try { calendar = TryLoadCalendar(cn, catalog, ct); }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            // BuildSeries falls back to calendar months for a yyyyMM period; 1-11a: the fallback is reported, not only logged.
            calendarLoaded = false;
            Log.Error(ex, "Failed to load accounting calendar in {Loader}.", nameof(RevenueLoader));
            calendar = new Dictionary<string, CalRow>(StringComparer.OrdinalIgnoreCase);
        }

        var seriesLoaded = true;
        Dictionary<string, PrAgg> prByPeriod;
        try { prByPeriod = LoadPrSummaryByPeriod(cn, catalog, wbs1, rates, ct); }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to load PR summary data by period in {Loader}.", nameof(RevenueLoader));
            prByPeriod = new Dictionary<string, PrAgg>(StringComparer.OrdinalIgnoreCase);
            seriesLoaded = false;
        }

        BuiltSeries series;
        try { series = BuildSeries(prByPeriod, calendar, points: 12); }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to build revenue series in {Loader}.", nameof(RevenueLoader));
            series = new BuiltSeries(new List<SeriesPeriod>());
            seriesLoaded = false;
        }

        // PRSummaryMain holds amounts by accounting PERIOD, not by date, so a calendar
        // window (today−30 / today−90) would take part of a month, or a month that has no
        // row yet, as $0. Use the latest periods it holds instead. (There is no 3-month
        // posting lag: see the note on the LedgerAR read below.)
        // 30d slot → latest 1 period; 90d slot → last 3 closed periods.
        var sortedPeriods = series.Periods
            .OrderBy(p => p.EndDate)
            .ToList();
        var lastPeriod = sortedPeriods.Count == 0 ? null : sortedPeriods[^1];
        var last3 = sortedPeriods.TakeLast(3).ToList();

        var revenue30 = lastPeriod?.Revenue ?? 0.0;
        var revenue90 = last3.Sum(p => p.Revenue);
        var billed30 = lastPeriod?.Billed ?? 0.0;
        var billed90 = last3.Sum(p => p.Billed);
        var recentPeriods = last3
            .Select(p => (p.Period ?? string.Empty).Trim())
            .Where(p => p.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var payerRowsLoaded = true;
        Dictionary<string, string> payerByWbs;
        try { payerByWbs = LoadPayerByWbs1(cn, catalog, wbs1, ct); }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to load payer mapping by project in {Loader}.", nameof(RevenueLoader));
            payerByWbs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            payerRowsLoaded = false;
        }

        IReadOnlyList<TrendPayerAmountRow> revenuePayerRows;
        IReadOnlyList<TrendPayerAmountRow> billedPayerRows;
        try
        {
            revenuePayerRows = LoadPrAmountByProjectForPeriods(cn, catalog, wbs1, recentPeriods, amountField: "Revenue", payerByWbs, rates, ct);
            billedPayerRows = LoadPrAmountByProjectForPeriods(cn, catalog, wbs1, recentPeriods, amountField: "Billed", payerByWbs, rates, ct);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to load revenue and billing payer breakdowns in {Loader}.", nameof(RevenueLoader));
            revenuePayerRows = new List<TrendPayerAmountRow>();
            billedPayerRows = new List<TrendPayerAmountRow>();
            payerRowsLoaded = false;
        }

        // Real-time invoiced from LedgerAR for periods after the latest closed
        // PRSummaryMain period. (C9, round 3: there is no 3-month posting lag; on 21 Dec 2026 the posted GL summary ran
        // behind its ledgers only inside the running month.)
        // LedgerAR captures invoices the moment they're cut. This fills the gap.
        var ledgerArSinceLatestPosted = 0.0;
        var ledgerArSincePeriodInt = 0;
        var realtimeLoaded = true;
        if (lastPeriod != null && wbs1.Count > 0)
        {
            if (int.TryParse((lastPeriod.Period ?? string.Empty).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var latestInt) && latestInt > 0)
            {
                try
                {
                    ledgerArSinceLatestPosted = LoadLedgerArInvoicedSince(cn, catalog, wbs1, NextPeriodInt(latestInt), rates, ct);
                    ledgerArSincePeriodInt = NextPeriodInt(latestInt);
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                {
                    // D56: the "since" period is no longer left set, so no "$0 since ..." is shown for a failed read.
                    Log.Error(ex, "Failed to load real-time LedgerAR invoicing in {Loader}.", nameof(RevenueLoader));
                    ledgerArSinceLatestPosted = 0.0;
                    realtimeLoaded = false;
                }
            }
        }

        return new RevenueLoadResult(
            prByPeriod,
            series,
            revenue30,
            revenue90,
            billed30,
            billed90,
            revenuePayerRows,
            billedPayerRows,
            payerByWbs,
            LedgerArInvoicedSinceLatestPosted: ledgerArSinceLatestPosted,
            LedgerArInvoicedSincePeriod: ledgerArSincePeriodInt,
            SeriesLoaded: seriesLoaded,
            PayerRowsLoaded: payerRowsLoaded,
            RealtimeLoaded: realtimeLoaded,
            CalendarLoaded: calendarLoaded);
    }

    private static int NextPeriodInt(int yyyymm)
    {
        var year = yyyymm / 100;
        var month = yyyymm % 100;
        if (month >= 12) return (year + 1) * 100 + 1;
        return year * 100 + (month + 1);
    }

    // Sums LedgerAR invoiced revenue (TransType='IN', accounts 4001/4003/4210/4220/4240)
    // for the scoped WBS1 set, restricted to Period >= sincePeriodInt.
    // Buckets by Org so USA-org rows can be FX-converted to CAD-equivalent.
    // Revenue stored as -Amount per Deltek convention; SUM(-Amount) recovers the
    // positive invoiced figure.
    private static double LoadLedgerArInvoicedSince(
        OdbcConnection cn,
        string catalog,
        List<string> wbs1,
        int sincePeriodInt,
        FxRates rates,
        CancellationToken ct)
    {
        var cadTotal = 0.0;
        var usaTotal = 0.0;

        foreach (var chunk in ExecutiveSummaryLoaderSupport.Chunk(wbs1, ExecutiveSummaryLoaderSupport.OdbcParameterChunkSize))
        {
            using var cmd = cn.CreateCommand();
            cmd.CommandTimeout = SqlTimeouts.Batch;
            // Account codes at KOR are stored with a ".00" suffix (e.g. '4001.00').
            // Match on 4-char prefix so the predicate is robust to catalog-level
            // formatting choices (some installations store as '4001', some padded).
            cmd.CommandText = $@"
SELECT
    CASE WHEN UPPER(LTRIM(RTRIM(COALESCE(Org,'')))) = 'USA' THEN 'USA' ELSE 'CAD' END AS Bucket,
    SUM(-Amount) AS Invoiced,
    Period / 100 AS Yr
FROM [{catalog}].dbo.LedgerAR
WHERE TransType = 'IN'
  AND LEFT(LTRIM(RTRIM(COALESCE(Account,''))), 4) IN ('4001', '4003', '4210', '4220', '4240')
  AND Period >= ?
  AND WBS1 IN ({ExecutiveSummaryLoaderSupport.MakeInListPlaceholders(chunk.Count)})
GROUP BY CASE WHEN UPPER(LTRIM(RTRIM(COALESCE(Org,'')))) = 'USA' THEN 'USA' ELSE 'CAD' END, Period / 100;";

            cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.Int, Value = sincePeriodInt });
            ExecutiveSummaryLoaderSupport.AddInListParameters(cmd, chunk);

            using var reg = ct.Register(() => { try { cmd.Cancel(); } catch { /* best-effort cancel; may race with disposal */ } });
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                ct.ThrowIfCancellationRequested();
                var bucket = ExecutiveSummaryLoaderSupport.GetTrimmed(r, 0);
                var amt = ExecutiveSummaryLoaderSupport.GetDouble(r, 1);
                if (string.Equals(bucket, "USA", StringComparison.OrdinalIgnoreCase))
                    usaTotal += amt * rates.Rate(Convert.ToInt32(r.GetValue(2), System.Globalization.CultureInfo.InvariantCulture)); // each year at its own rate
                else
                    cadTotal += amt;
            }
        }

        return cadTotal + usaTotal;
    }

    private static Dictionary<string, CalRow> TryLoadCalendar(OdbcConnection cn, string catalog, CancellationToken ct)
    {
        var map = new Dictionary<string, CalRow>(StringComparer.OrdinalIgnoreCase);

        using var cmd = cn.CreateCommand();
        cmd.CommandTimeout = SqlTimeouts.Batch;
        cmd.CommandText = $@"
SELECT Period, StartDate, EndDate
FROM [{catalog}].dbo.CFGAcctngCalendarData
ORDER BY Period;";

        using var reg = ct.Register(() => { try { cmd.Cancel(); } catch { /* best-effort cancel; may race with disposal */ } });
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            ct.ThrowIfCancellationRequested();

            var period = ExecutiveSummaryLoaderSupport.GetTrimmed(r, 0);
            if (period.Length == 0) continue;

            var start = ExecutiveSummaryLoaderSupport.GetDate(r, 1);
            var end = ExecutiveSummaryLoaderSupport.GetDate(r, 2);
            if (start == DateTime.MinValue || end == DateTime.MinValue) continue;

            map[period] = new CalRow(period, start, end);
        }

        return map;
    }

    private static Dictionary<string, PrAgg> LoadPrSummaryByPeriod(OdbcConnection cn, string catalog, List<string> wbs1, FxRates rates, CancellationToken ct)
    {
        var acc = new Dictionary<string, PrAgg>(StringComparer.OrdinalIgnoreCase);

        foreach (var chunk in ExecutiveSummaryLoaderSupport.Chunk(wbs1, ExecutiveSummaryLoaderSupport.OdbcParameterChunkSize))
        {
            using var cmd = cn.CreateCommand();
            cmd.CommandTimeout = SqlTimeouts.Batch;
            // Bucket by Org so USA-org per-period sums can be FX-converted before being added
            // to the period total (Revenue, Billed, AR). Otherwise the series
            // inherits a CAD+USD mix.
            cmd.CommandText = $@"
SELECT sm.Period,
       CASE WHEN UPPER(LTRIM(RTRIM(COALESCE(pr.Org,'')))) = 'USA' THEN 'USA' ELSE 'CAD' END AS Bucket,
       SUM({BillingSql.Earned("sm")}) AS Revenue,
       SUM(COALESCE(sm.Billed,0))   AS Billed,
       SUM(COALESCE(sm.AR,0))       AS AR
FROM [{catalog}].dbo.PRSummaryMain sm
LEFT JOIN [{catalog}].dbo.PR pr
  ON pr.WBS1 = sm.WBS1 AND (pr.WBS2 IS NULL OR LTRIM(RTRIM(pr.WBS2)) = '') AND (pr.WBS3 IS NULL OR LTRIM(RTRIM(pr.WBS3)) = '')
WHERE sm.WBS1 IN ({ExecutiveSummaryLoaderSupport.MakeInListPlaceholders(chunk.Count)})
GROUP BY sm.Period, CASE WHEN UPPER(LTRIM(RTRIM(COALESCE(pr.Org,'')))) = 'USA' THEN 'USA' ELSE 'CAD' END;";
            ExecutiveSummaryLoaderSupport.AddInListParameters(cmd, chunk);

            using var reg = ct.Register(() => { try { cmd.Cancel(); } catch { /* best-effort cancel; may race with disposal */ } });
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                ct.ThrowIfCancellationRequested();

                var period = ExecutiveSummaryLoaderSupport.GetTrimmed(r, 0);
                if (period.Length == 0) continue;

                var bucket = ExecutiveSummaryLoaderSupport.GetTrimmed(r, 1);
                var fx = string.Equals(bucket, "USA", StringComparison.OrdinalIgnoreCase) ? rates.RateForPeriod(period) : 1.0;

                var rev = ExecutiveSummaryLoaderSupport.GetDouble(r, 2) * fx;
                var billed = ExecutiveSummaryLoaderSupport.GetDouble(r, 3) * fx;
                // Receivables are a balance: every month's change converts at the rate of today's year, so the trend adds up to the
                // AR Outstanding tile beside it (a balance at a date, not a year's activity; FxRates.Position).
                var ar = ExecutiveSummaryLoaderSupport.GetDouble(r, 4) * (string.Equals(bucket, "USA", StringComparison.OrdinalIgnoreCase) ? rates.PositionRate() : 1.0);

                if (acc.TryGetValue(period, out var existing))
                {
                    acc[period] = existing with
                    {
                        Revenue = existing.Revenue + rev,
                        Billed = existing.Billed + billed,
                        Ar = existing.Ar + ar
                    };
                }
                else
                {
                    acc[period] = new PrAgg(period, rev, billed, ar);
                }
            }
        }

        return acc;
    }

    private static List<TrendPayerAmountRow> LoadPrAmountByProjectForPeriods(
        OdbcConnection cn,
        string catalog,
        List<string> wbs1,
        List<string> periods,
        string amountField,
        IReadOnlyDictionary<string, string> payerByWbs,
        FxRates rates,
        CancellationToken ct)
    {
        if (wbs1.Count == 0 || periods.Count == 0)
            return new List<TrendPayerAmountRow>();

        var field = string.Equals(amountField, "Billed", StringComparison.OrdinalIgnoreCase)
            ? "COALESCE(sm.Billed, 0)"
            : BillingSql.Earned("sm");
        var byWbs = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);

        foreach (var chunk in ExecutiveSummaryLoaderSupport.Chunk(wbs1, ExecutiveSummaryLoaderSupport.OdbcParameterChunkSize))
        {
            using var cmd = cn.CreateCommand();
            cmd.CommandTimeout = SqlTimeouts.Batch;

            var periodPlaceholders = ExecutiveSummaryLoaderSupport.MakeInListPlaceholders(periods.Count);
            cmd.CommandText = $@"
SELECT
    sm.WBS1,
    CASE WHEN UPPER(LTRIM(RTRIM(COALESCE(pr.Org,'')))) = 'USA' THEN 'USA' ELSE 'CAD' END AS Bucket,
    SUM({field}) AS Amount,
    sm.Period
FROM [{catalog}].dbo.PRSummaryMain sm
LEFT JOIN [{catalog}].dbo.PR pr
  ON pr.WBS1 = sm.WBS1 AND (pr.WBS2 IS NULL OR LTRIM(RTRIM(pr.WBS2)) = '') AND (pr.WBS3 IS NULL OR LTRIM(RTRIM(pr.WBS3)) = '')
WHERE sm.WBS1 IN ({ExecutiveSummaryLoaderSupport.MakeInListPlaceholders(chunk.Count)})
  AND sm.Period IN ({periodPlaceholders})
GROUP BY sm.WBS1, CASE WHEN UPPER(LTRIM(RTRIM(COALESCE(pr.Org,'')))) = 'USA' THEN 'USA' ELSE 'CAD' END, sm.Period;";

            ExecutiveSummaryLoaderSupport.AddInListParameters(cmd, chunk);
            foreach (var period in periods)
            {
                cmd.Parameters.Add(new OdbcParameter
                {
                    OdbcType = OdbcType.VarChar,
                    Value = period
                });
            }

            using var reg = ct.Register(() => { try { cmd.Cancel(); } catch { /* best-effort cancel; may race with disposal */ } });
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                ct.ThrowIfCancellationRequested();
                var w = ExecutiveSummaryLoaderSupport.GetTrimmed(r, 0);
                if (w.Length == 0) continue;
                var bucket = ExecutiveSummaryLoaderSupport.GetTrimmed(r, 1);
                var fx = string.Equals(bucket, "USA", StringComparison.OrdinalIgnoreCase) ? rates.RateForPeriod(ExecutiveSummaryLoaderSupport.GetTrimmed(r, 3)) : 1.0;
                var amt = ExecutiveSummaryLoaderSupport.GetDouble(r, 2) * fx;
                if (Math.Abs(amt) < AnalyticsThresholds.RoundingDollarFloor) continue;

                if (byWbs.TryGetValue(w, out var existing))
                    byWbs[w] = existing + amt;
                else
                    byWbs[w] = amt;
            }
        }

        return byWbs
            .Where(kvp => Math.Abs(kvp.Value) > AnalyticsThresholds.RoundingDollarFloor)
            .Select(kvp =>
            {
                payerByWbs.TryGetValue(kvp.Key, out var payer);
                payer = string.IsNullOrWhiteSpace(payer) ? kvp.Key : payer.Trim();
                return new TrendPayerAmountRow(kvp.Key, payer, kvp.Value);
            })
            .OrderByDescending(r => r.Amount)
            .ThenBy(r => r.PayerName, StringComparer.OrdinalIgnoreCase)
            // D63 (Codex 20 Dec): no top-250 cut: the trends look projects up across lists by key, and a cut one read as $0.
            .ToList();
    }

    private static Dictionary<string, string> LoadPayerByWbs1(OdbcConnection cn, string catalog, List<string> wbs1, CancellationToken ct)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (wbs1.Count == 0)
            return map;

        foreach (var chunk in ExecutiveSummaryLoaderSupport.Chunk(wbs1, ExecutiveSummaryLoaderSupport.OdbcParameterChunkSize))
        {
            using var cmd = cn.CreateCommand();
            cmd.CommandTimeout = SqlTimeouts.Batch;
            cmd.CommandText = $@"
SELECT
    WBS1,
    COALESCE(NULLIF(LTRIM(RTRIM(Name)),''), WBS1) AS PayerName
FROM [{catalog}].dbo.PR
WHERE WBS1 IN ({ExecutiveSummaryLoaderSupport.MakeInListPlaceholders(chunk.Count)})
  AND (WBS2 IS NULL OR LTRIM(RTRIM(WBS2)) = '')
  AND (WBS3 IS NULL OR LTRIM(RTRIM(WBS3)) = '');";
            ExecutiveSummaryLoaderSupport.AddInListParameters(cmd, chunk);

            using var reg = ct.Register(() => { try { cmd.Cancel(); } catch { /* best-effort cancel; may race with disposal */ } });
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                ct.ThrowIfCancellationRequested();
                var w = ExecutiveSummaryLoaderSupport.GetTrimmed(r, 0);
                if (w.Length == 0) continue;
                var payer = ExecutiveSummaryLoaderSupport.GetTrimmed(r, 1);
                map[w] = payer.Length == 0 ? w : payer;
            }
        }

        return map;
    }

    /// <summary>
    /// PRSummaryMain.AR is each period's CHANGE in receivables, not its balance: on 17 Oct 2026 the trend printed
    /// −21,687 "outstanding" against an open balance of 1,365,977. The balance at a period is the running total of
    /// every change up to it, in period order, including period "0" (the opening balance, which has no end date).
    /// </summary>
    internal static Dictionary<string, double> RunningArBalance(IEnumerable<KeyValuePair<string, double>> arChangeByPeriod)
    {
        var balance = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        var total = 0.0;
        foreach (var period in arChangeByPeriod.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            total += period.Value;
            balance[period.Key] = total;
        }
        return balance;
    }

    internal static BuiltSeries BuildSeries(Dictionary<string, PrAgg> prByPeriod, Dictionary<string, CalRow> cal, int points, DateTime? today = null)
    {
        var asOf = (today ?? DateTime.Today).Date;
        // Accumulate before any period is dropped, so period "0" and unparseable periods still count.
        var arBalance = RunningArBalance(prByPeriod.Values.Select(p => new KeyValuePair<string, double>(p.Period, p.Ar)));

        DateTime PeriodEnd(string period)
        {
            if (cal.TryGetValue(period, out var c)) return c.EndDate.Date;

            if (period.Length == 6 &&
                int.TryParse(period.Substring(0, 4), NumberStyles.None, CultureInfo.InvariantCulture, out var y) &&
                int.TryParse(period.Substring(4, 2), NumberStyles.None, CultureInfo.InvariantCulture, out var m) &&
                m >= 1 && m <= 12 && y >= 1 && y <= 9998)   // 1-11b: period "000001" used to throw in the date and take the whole series down
            {
                return new DateTime(y, m, 1).AddMonths(1).AddDays(-1);
            }

            return DateTime.MinValue;
        }

        var list = prByPeriod.Values
            .Select(p => new SeriesPeriod(p.Period, PeriodEnd(p.Period), p.Revenue, p.Billed, arBalance[p.Period]))
            .Where(p => p.EndDate != DateTime.MinValue)
            .OrderBy(p => p.EndDate)
            .ToList();

        // D62 (Codex 20 Dec): closed periods only, on one calendar with no holes. A future-only history used to stand in
        // for closed periods ("closed.Count > 0 ? closed : list"), and a job billed in January and April skipped
        // February and March, so "the last 3 periods" spanned four months. A missing month is now a zero-flow month
        // that carries the AR balance forward.
        // E7 (second review 21 Dec): a month is closed the day after it ends. On its last day it is still open, the same
        // rule RecentBilledService uses.
        var closed = FillMonthGaps(list.Where(p => p.EndDate < asOf).ToList(), cal);
        var use = closed;

        if (use.Count > points)
            use = use.TakeLast(points).ToList();

        return new BuiltSeries(use);
    }

    /// <summary>D62: inserts each calendar month missing between the first and last yyyyMM period, with zero flows and
    /// the previous month's AR balance. Periods that are not yyyyMM are kept as they are.</summary>
    private static List<SeriesPeriod> FillMonthGaps(List<SeriesPeriod> ordered, Dictionary<string, CalRow> cal)
    {
        var filled = new List<SeriesPeriod>(ordered.Count);
        SeriesPeriod? prev = null;
        foreach (var p in ordered)
        {
            if (prev != null && TryMonth(prev.Period, out var pm) && TryMonth(p.Period, out var cm))
            {
                for (var m = pm.AddMonths(1); m < cm; m = m.AddMonths(1))
                {
                    var key = m.ToString("yyyyMM", CultureInfo.InvariantCulture);
                    var end = cal.TryGetValue(key, out var c) ? c.EndDate.Date : m.AddMonths(1).AddDays(-1);
                    filled.Add(new SeriesPeriod(key, end, 0.0, 0.0, prev.Ar));
                }
            }
            filled.Add(p);
            prev = p;
        }
        return filled;

        static bool TryMonth(string period, out DateTime month)
        {
            month = default;
            var t = (period ?? string.Empty).Trim();
            if (t.Length != 6 ||
                !int.TryParse(t.Substring(0, 4), NumberStyles.None, CultureInfo.InvariantCulture, out var y) ||
                !int.TryParse(t.Substring(4, 2), NumberStyles.None, CultureInfo.InvariantCulture, out var m) ||
                m < 1 || m > 12 || y < 1 || y > 9998) return false;
            month = new DateTime(y, m, 1);
            return true;
        }
    }
}
