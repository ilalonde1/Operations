#nullable enable
#pragma warning disable SA1649
using System;
using System.Collections.Generic;
using System.Data.Odbc;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Kor.Operations.App.Options;
using Kor.Operations.Data;
using Serilog;

namespace Kor.Operations.Financials
{
    /// <summary>
    /// Firmwide recent billed AND earned roll-up anchored to the latest
    /// closed periods present in PRSummaryMain. Billed = SUM(PRSummaryMain.Billed).
    /// Earned = SUM(BilledFee else Revenue). Used by Collection Exposure
    /// and Earned-vs-Invoiced tools.
    /// </summary>
    public sealed class RecentBilledService
    {
        private readonly DeltekOdbcOptions _odbcOptions;
        private readonly FinancialsOptions _financialsOptions;
        private readonly string _catalog;

        public RecentBilledService(DeltekOdbcOptions odbcOptions, FinancialsOptions financialsOptions)
        {
            _odbcOptions = odbcOptions ?? throw new ArgumentNullException(nameof(odbcOptions));
            _financialsOptions = financialsOptions ?? throw new ArgumentNullException(nameof(financialsOptions));
            _catalog = DeltekCatalogValidator.ResolveCatalog(odbcOptions.Catalog);
        }

        public RecentBilledResult Load(OdbcConnection cn, FxRates fx, CancellationToken ct)
            => LoadCore(cn, fx, ct);

        public async Task<RecentBilledResult> LoadAsync(CancellationToken ct)
        {
            return await Task.Run(() =>
            {
                ct.ThrowIfCancellationRequested();
                using var cn = CreateConnection();
                cn.Open();
                var fx = FxRates.Load(_financialsOptions);
                return LoadCore(cn, fx, ct);
            }, ct).ConfigureAwait(false);
        }

        private RecentBilledResult LoadCore(OdbcConnection cn, FxRates fx, CancellationToken ct)
        {
            // D56 (Codex 20 Dec): a cancellation is not "no data"; it used to come back as Empty like a failure.
            List<string> periods;
            try { periods = LoadLatestPeriods(cn, ct); }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to load latest billed periods in {Service}.", nameof(RecentBilledService));
                return RecentBilledResult.Empty;
            }

            if (periods.Count < 1)
                return RecentBilledResult.Empty;

            Dictionary<(string Period, string Bucket), (double Billed, double Earned)> perPeriod;
            try { perPeriod = LoadPerPeriodFirmwide(cn, periods, ct); }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to load recent billed/earned totals in {Service}.", nameof(RecentBilledService));
                return RecentBilledResult.Empty;
            }

            double billed30 = 0.0;
            double billed90 = 0.0;
            double earned30 = 0.0;
            double earned90 = 0.0;
            for (var i = 0; i < periods.Count; i++)
            {
                var period = periods[i];
                perPeriod.TryGetValue((period, "CAD"), out var cad);
                perPeriod.TryGetValue((period, "USA"), out var usa);
                var billedTotal = cad.Billed + (usa.Billed * fx.RateForPeriod(period));
                var earnedTotal = cad.Earned + (usa.Earned * fx.RateForPeriod(period));
                if (i == 0)
                {
                    billed30 = billedTotal;
                    earned30 = earnedTotal;
                }
                billed90 += billedTotal;
                earned90 += earnedTotal;
            }

            return new RecentBilledResult(
                LatestPeriod: periods[0],
                Periods: periods,
                Billed30: billed30,
                Billed90: billed90,
                UsdToCadRate: fx.RateForPeriod(periods[0]),
                DataLoaded: true,
                Earned30: earned30,
                Earned90: earned90)
            {
                // 3-8: a period that is no month took this year's rate with nothing said.
                FxNote = string.Join(" ", new[] { fx.RatesNote(FxRates.YearOfPeriod(periods[^1]) ?? fx.Today.Year, FxRates.YearOfPeriod(periods[0]) ?? fx.Today.Year), fx.PeriodsNotReadNote() }.Where(n => n.Length > 0)),
            };
        }

        private List<string> LoadLatestPeriods(OdbcConnection cn, CancellationToken ct)
        {
            using var cmd = cn.CreateCommand();
            cmd.CommandTimeout = SqlTimeouts.Batch;
            // D62 (Codex 20 Dec): only CLOSED periods (before this calendar month), the same rule the Executive series
            // uses (period end on or before today). TOP 3 used to take an open or future-dated period as "latest".
            // D62b (third review, 23 Dec): only the latest is read; the two before it are months of the calendar (LastThreeMonths).
            cmd.CommandText = $@"
SELECT TOP 1 Period
FROM [{_catalog}].dbo.PRSummaryMain
WHERE Period IS NOT NULL AND LTRIM(RTRIM(Period)) <> ''
  AND LTRIM(RTRIM(Period)) < ?
  AND WBS1 NOT LIKE '[A-Z]%' AND WBS1 NOT LIKE '9[A-Z]%' AND WBS1 NOT LIKE '99%'
GROUP BY Period
ORDER BY Period DESC;";
            cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.VarChar, Value = DateTime.Today.ToString("yyyyMM", CultureInfo.InvariantCulture) });
            using var reg = ct.Register(() => { try { cmd.Cancel(); } catch { } });
            using var r = cmd.ExecuteReader();
            var latest = r.Read() ? GetTrimmed(r, 0) : string.Empty;
            return LastThreeMonths(latest).ToList();
        }

        /// <summary>
        /// D62b (third review, 23 Dec): the latest closed month that has a client row, and the two calendar months before it, newest
        /// first. They used to be the newest three months that HAVE a row, so a month in which nothing was billed was skipped
        /// and an older one stood in for it. A month with no row is a month of zero, as on the Executive trend. Empty when
        /// <paramref name="latest"/> is not a month.
        /// </summary>
        public static IReadOnlyList<string> LastThreeMonths(string latest)
            => DateTime.TryParseExact(latest, "yyyyMM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var month) && month.Year > 1
                ? Enumerable.Range(0, 3).Select(back => month.AddMonths(-back).ToString("yyyyMM", CultureInfo.InvariantCulture)).ToList()
                : Array.Empty<string>();

        private Dictionary<(string Period, string Bucket), (double Billed, double Earned)> LoadPerPeriodFirmwide(
            OdbcConnection cn, IReadOnlyList<string> periods, CancellationToken ct)
        {
            if (periods.Count == 0)
                return new Dictionary<(string Period, string Bucket), (double Billed, double Earned)>();

            using var cmd = cn.CreateCommand();
            cmd.CommandTimeout = SqlTimeouts.Batch;
            var periodPlaceholders = MakeInListPlaceholders(periods.Count);
            cmd.CommandText = $@"
SELECT
    sm.Period,
    sm.WBS1,
    CASE WHEN UPPER(LTRIM(RTRIM(COALESCE(pr.Org,'')))) = 'USA' THEN 'USA' ELSE 'CAD' END AS Bucket,
    SUM(COALESCE(sm.Billed, 0)) AS Billed,
    SUM({BillingSql.Earned("sm")}) AS Earned
FROM [{_catalog}].dbo.PRSummaryMain sm
LEFT JOIN [{_catalog}].dbo.PR pr
  ON pr.WBS1 = sm.WBS1 AND (pr.WBS2 IS NULL OR LTRIM(RTRIM(pr.WBS2)) = '') AND (pr.WBS3 IS NULL OR LTRIM(RTRIM(pr.WBS3)) = '')
WHERE sm.Period IN ({periodPlaceholders})
GROUP BY sm.Period, sm.WBS1, CASE WHEN UPPER(LTRIM(RTRIM(COALESCE(pr.Org,'')))) = 'USA' THEN 'USA' ELSE 'CAD' END;";
            AddInListParameters(cmd, periods);
            using var reg = ct.Register(() => { try { cmd.Cancel(); } catch { } });
            using var r = cmd.ExecuteReader();
            var rows = new List<(string Period, string Wbs1, string Bucket, double Billed, double Earned)>();
            while (r.Read())
            {
                ct.ThrowIfCancellationRequested();
                rows.Add((GetTrimmed(r, 0), GetTrimmed(r, 1), GetTrimmed(r, 2), GetDouble(r, 3), GetDouble(r, 4)));
            }
            return SumByPeriod(rows);
        }

        /// <summary>
        /// Billed and earned per (period, currency) over client jobs only, the jobs the periods are chosen from. Codex E7
        /// (row 10464, 21 Dec): the intercompany and overhead jobs were still in the sums, so "invoiced ahead" was mostly
        /// intercompany entries.
        /// </summary>
        public static Dictionary<(string Period, string Bucket), (double Billed, double Earned)> SumByPeriod(
            IEnumerable<(string Period, string Wbs1, string Bucket, double Billed, double Earned)> rows)
        {
            var result = new Dictionary<(string Period, string Bucket), (double Billed, double Earned)>();
            foreach (var row in rows)
            {
                if (row.Period.Length == 0 || row.Bucket.Length == 0 || !PrSummaryPeriod.IsClientJob(row.Wbs1)) continue;
                result.TryGetValue((row.Period, row.Bucket), out var sum);
                result[(row.Period, row.Bucket)] = (sum.Billed + row.Billed, sum.Earned + row.Earned);
            }
            return result;
        }

        private OdbcConnection CreateConnection()
        {
            var dsn = string.IsNullOrWhiteSpace(_odbcOptions.Dsn) ? "Deltek" : _odbcOptions.Dsn;
            var factory = new VpOdbcDsnFactory(dsn, _odbcOptions.User, _odbcOptions.Password, () => new Dictionary<string, string>());
            return factory.Create();
        }

        private static string GetTrimmed(OdbcDataReader r, int ordinal)
            => r.IsDBNull(ordinal) ? string.Empty : (Convert.ToString(r.GetValue(ordinal), CultureInfo.InvariantCulture) ?? string.Empty).Trim();

        private static double GetDouble(OdbcDataReader r, int ordinal)
            => r.IsDBNull(ordinal) ? 0.0 : Convert.ToDouble(r.GetValue(ordinal), CultureInfo.InvariantCulture);

        private static string MakeInListPlaceholders(int count)
            => string.Join(", ", Enumerable.Repeat("?", count));

        private static void AddInListParameters(OdbcCommand cmd, IEnumerable<string> values)
        {
            foreach (var v in values)
            {
                cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.VarChar, Value = v });
            }
        }
    }

    public sealed record RecentBilledResult(
        string LatestPeriod,
        IReadOnlyList<string> Periods,
        double Billed30,
        double Billed90,
        double UsdToCadRate,
        bool DataLoaded,
        double Earned30 = 0.0,
        double Earned90 = 0.0)
    {
        // The rate in words (FxRates): the year, the rate and, for a provisional one, the days it rests on and the last date.
        public string FxNote { get; init; } = "";

        public static readonly RecentBilledResult Empty = new(
            "n/a", Array.Empty<string>(), 0.0, 0.0, FxRates.UnloadedRate, DataLoaded: false);
    }
}
