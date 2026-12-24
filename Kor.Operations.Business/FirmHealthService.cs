#nullable enable
#pragma warning disable SA1649
using System;
using System.Collections.Generic;
using System.Data.Odbc;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Kor.Operations.App.Options;
using Kor.Operations.Data;
using Serilog;

namespace Kor.Operations.Financials
{
    /// <summary>
    /// Firm-level health metrics computed at the catalog level over a trailing
    /// 12-month window. Two AEC-industry standards live here:
    ///   - Net Multiplier = Net Service Revenue / Direct Labor Cost. The single
    ///     most-cited firm-health KPI in the structural engineering industry;
    ///     ZweigGroup benchmarks call &gt;= 3.0 healthy.
    ///   - DSO (Days Sales Outstanding) = AR / annualized billed * 365. The
    ///     receivables in days of billing. It is not the average time taken to
    ///     collect an invoice (round 2, accountant, A2).
    ///
    /// Both metrics share the trailing-12mo billed query so they are loaded
    /// together to avoid a redundant round-trip.
    /// </summary>
    public sealed class FirmHealthService
    {
        private readonly DeltekOdbcOptions _odbcOptions;
        private readonly FinancialsOptions _financialsOptions;
        private readonly string _catalog;

        public FirmHealthService(DeltekOdbcOptions odbcOptions, FinancialsOptions financialsOptions)
        {
            _odbcOptions = odbcOptions ?? throw new ArgumentNullException(nameof(odbcOptions));
            _financialsOptions = financialsOptions ?? throw new ArgumentNullException(nameof(financialsOptions));
            _catalog = DeltekCatalogValidator.ResolveCatalog(odbcOptions.Catalog);
        }

        public FirmHealthResult Load(
            OdbcConnection cn,
            double arOutstandingCadEquiv,
            FxRates fx,
            CancellationToken ct)
            => LoadCore(cn, arOutstandingCadEquiv, fx, ct);

        public async Task<FirmHealthResult> LoadAsync(CancellationToken ct)
        {
            return await Task.Run(() =>
            {
                ct.ThrowIfCancellationRequested();
                using var cn = CreateConnection();
                cn.Open();
                var fx = FxRates.Load(_financialsOptions);
                return LoadCore(cn, arOutstandingCadEquiv: 0.0, fx, ct);
            }, ct).ConfigureAwait(false);
        }

        private FirmHealthResult LoadCore(
            OdbcConnection cn,
            double arOutstandingCadEquiv,
            FxRates fx,
            CancellationToken ct)
        {
            // Anchor the trailing-12mo window to the first of the calendar month so
            // the date-based DLC filter (tkDetail.TransDate) covers exactly the same
            // span as the period-int-based NSR filter (LedgerAR.Period). Without this,
            // NSR includes the whole starting month while DLC starts on day-of-month
            // so the Net Multiplier denominator misses up to ~30 days of labor.
            // D57 (Codex 20 Dec): exactly the 12 whole months before this one, bounded at both ends, for revenue and
            // labor alike. "Period >= since" with no upper bound counted 13 months on 20 Dec (Dec 2025 - Dec 2026) and
            // any future-dated entry.
            var window = Trailing12MonthWindow(DateTime.Today);

            // D57a (third review, 23 Dec): each read is tried on its own. A failed labour read used to return Empty, so DSO,
            // which needs only the billing and the receivables, was withheld with the other two.
            double? nsr = null;
            try { nsr = LoadTrailing12MoBilled(cn, window.FromPeriod, window.ToPeriod, fx, ct); }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to load trailing-12mo billed in {Loader}.", nameof(FirmHealthService));
            }

            double? dlc = null;
            try { dlc = LoadTrailing12MoDirectLaborCost(cn, window.Start, window.EndExclusive, fx, ct); }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to load trailing-12mo direct labor cost in {Loader}.", nameof(FirmHealthService));
            }

            return Compose(nsr, dlc, arOutstandingCadEquiv, window.FromPeriod, window.ToPeriod);
        }

        /// <summary>
        /// The result of the two reads; null for a read that failed (D57a). Net Multiplier = billed / labour cost, and DSO =
        /// receivables / billed x 365. Each is null, never 0, when its read failed or it has no base to divide by (D57c):
        /// a zero labour cost used to give a multiplier of 0. Labor Margin (billed less labour cost) is 0 unless both were read.
        /// </summary>
        public static FirmHealthResult Compose(double? billed, double? labourCost, double arOutstandingCadEquiv, int fromPeriod, int toPeriod)
        {
            double? netMultiplier = billed is { } b && labourCost is { } l && l > AnalyticsThresholds.RoundingDollarFloor ? b / l : null;
            // NOT bottom-line profit: overhead (rent, software, admin staff, IT) is not subtracted; the dictionary says so.
            var netProfit = billed is { } nb && labourCost is { } nl ? nb - nl : 0.0;
            double? dso = billed is { } run && run > AnalyticsThresholds.RoundingDollarFloor ? (arOutstandingCadEquiv / run) * 365.0 : null;
            return new FirmHealthResult(billed ?? 0.0, labourCost ?? 0.0, netMultiplier, netProfit, dso,
                DataLoaded: billed is not null && labourCost is not null,
                FromPeriod: fromPeriod, ToPeriod: toPeriod,
                BilledLoaded: billed is not null, LabourLoaded: labourCost is not null);
        }

        /// <summary>
        /// D57 (Codex 20 Dec): the trailing 12 months are the 12 whole calendar months before today's month. Dates:
        /// Start inclusive, EndExclusive the first of this month; periods: FromPeriod..ToPeriod inclusive (yyyyMM).
        /// </summary>
        public static (DateTime Start, DateTime EndExclusive, int FromPeriod, int ToPeriod) Trailing12MonthWindow(DateTime today)
        {
            var endExclusive = new DateTime(today.Year, today.Month, 1);
            var start = endExclusive.AddMonths(-12);
            var last = endExclusive.AddMonths(-1);
            return (start, endExclusive, start.Year * 100 + start.Month, last.Year * 100 + last.Month);
        }

        /// <summary>
        /// Net Service Revenue proxy: trailing-12mo invoiced revenue from LedgerAR
        /// (TransType='IN', accounts 4001/4003/4210/4220/4240 - Daler's canonical
        /// list, 2026-05-05 transcript). Bucketed by Org so USA-org invoices are
        /// FX-converted to CAD-equivalent before summing.
        /// </summary>
        private double LoadTrailing12MoBilled(
            OdbcConnection cn, int sincePeriodInt, int toPeriodInt, FxRates fx, CancellationToken ct)
        {
            using var cmd = cn.CreateCommand();
            cmd.CommandTimeout = SqlTimeouts.Batch;
            // Account codes at KOR are stored with a ".00" suffix (e.g. '4001.00'),
            // and other Deltek installations may store them without padding or with
            // trailing spaces. Match on the 4-char prefix so the predicate works
            // regardless of catalog-level formatting choices.
            cmd.CommandText = $@"
SELECT
    CASE WHEN UPPER(LTRIM(RTRIM(COALESCE(Org,'')))) = 'USA' THEN 'USA' ELSE 'CAD' END AS Bucket,
    SUM(-Amount) AS Invoiced,
    Period / 100 AS Yr
FROM [{_catalog}].dbo.LedgerAR
WHERE TransType = 'IN'
  AND LEFT(LTRIM(RTRIM(COALESCE(Account,''))), 4) IN ('4001', '4003', '4210', '4220', '4240')
  AND Period >= ?
  AND Period <= ?
GROUP BY CASE WHEN UPPER(LTRIM(RTRIM(COALESCE(Org,'')))) = 'USA' THEN 'USA' ELSE 'CAD' END, Period / 100;";
            cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.Int, Value = sincePeriodInt });
            cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.Int, Value = toPeriodInt });

            using var reg = ct.Register(() => { try { cmd.Cancel(); } catch { } });
            using var r = cmd.ExecuteReader();
            var cadTotal = 0.0;
            var usaTotal = 0.0;
            while (r.Read())
            {
                var bucket = GetTrimmed(r, 0);
                var amt = GetDouble(r, 1);
                if (string.Equals(bucket, "USA", StringComparison.OrdinalIgnoreCase))
                    usaTotal += amt * fx.Rate(Convert.ToInt32(r.GetValue(2), System.Globalization.CultureInfo.InvariantCulture));
                else
                    cadTotal += amt;
            }
            return cadTotal + usaTotal; // each year of US dollars at its own rate (FxRates)
        }

        /// <summary>
        /// Direct Labor Cost: trailing-12mo SUM(RegAmt+OvtAmt+SpecialOvtAmt) for
        /// timesheet entries against direct (non-overhead) projects with billable
        /// LaborCodes (excludes Admin=70 and NonBillable=80, plus overhead WBS1
        /// prefixes 99%, 9[A-Z]%, [A-Z]%). Mirrors the billable-hours filter the
        /// rest of the financials surface uses for utilization headlines, so the
        /// numerator/denominator stay congruent.
        ///
        /// FX: tkDetail.RegAmt is denominated in the project's currency (verified
        /// 2026-05-06 against KOR's catalog - same employee charges to a CAD
        /// project at $53.90/hr and to a USA project at $39.51/hr approx 53.90/1.36).
        /// Bucket by pr.Org so USA-org charges are FX-converted to CAD-equivalent
        /// before summing - matches the LoadTrailing12MoBilled numerator and the
        /// rest of the financials surface.
        /// </summary>
        private double LoadTrailing12MoDirectLaborCost(
            OdbcConnection cn, DateTime since, DateTime endExclusive, FxRates fx, CancellationToken ct)
        {
            using var cmd = cn.CreateCommand();
            cmd.CommandTimeout = SqlTimeouts.Batch;
            // D57 (Codex 20 Dec): no EMCompany join and no active-status filter. The join repeated every cost row once
            // per company row, and the status filter dropped a leaver's historical labor while their billing stayed in
            // the revenue half. Every employee's labor in the window counts once.
            cmd.CommandText = $@"
SELECT
    CASE WHEN UPPER(LTRIM(RTRIM(COALESCE(pr.Org,'')))) = 'USA' THEN 'USA' ELSE 'CAD' END AS Bucket,
    SUM(COALESCE(t.RegAmt,0) + COALESCE(t.OvtAmt,0) + COALESCE(t.SpecialOvtAmt,0)) AS LaborCost,
    YEAR(t.TransDate) AS Yr
FROM [{_catalog}].dbo.tkDetail t
LEFT JOIN [{_catalog}].dbo.PR pr
       ON pr.WBS1 = t.WBS1
      AND (pr.WBS2 IS NULL OR LTRIM(RTRIM(pr.WBS2)) = '')
      AND (pr.WBS3 IS NULL OR LTRIM(RTRIM(pr.WBS3)) = '')
WHERE t.TransDate >= ?
  AND t.TransDate < ?
  AND t.LaborCode NOT IN ({Kor.Operations.Financials.LaborCodes.Admin}, {Kor.Operations.Financials.LaborCodes.NonBillable})
  AND t.WBS1 NOT LIKE '[A-Z]%'
  AND t.WBS1 NOT LIKE '9[A-Z]%'
  AND t.WBS1 NOT LIKE '99%'
  AND t.Employee IS NOT NULL
  AND LTRIM(RTRIM(t.Employee)) <> ''
  AND COALESCE(t.LineItemApprovalStatus,'') <> 'R'
GROUP BY CASE WHEN UPPER(LTRIM(RTRIM(COALESCE(pr.Org,'')))) = 'USA' THEN 'USA' ELSE 'CAD' END, YEAR(t.TransDate);";
            cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.DateTime, Value = since });
            cmd.Parameters.Add(new OdbcParameter { OdbcType = OdbcType.DateTime, Value = endExclusive });

            using var reg = ct.Register(() => { try { cmd.Cancel(); } catch { } });
            using var r = cmd.ExecuteReader();
            var cadTotal = 0.0;
            var usaTotal = 0.0;
            while (r.Read())
            {
                var bucket = GetTrimmed(r, 0);
                var amt = GetDouble(r, 1);
                if (string.Equals(bucket, "USA", StringComparison.OrdinalIgnoreCase))
                    usaTotal += amt * fx.Rate(Convert.ToInt32(r.GetValue(2), System.Globalization.CultureInfo.InvariantCulture));
                else
                    cadTotal += amt;
            }
            return cadTotal + usaTotal; // each year of US dollars at its own rate (FxRates)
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
    }

    public sealed record FirmHealthResult(
        double NetServiceRevenue12Mo,
        double DirectLaborCost12Mo,
        // D57c (third review): null when there is no base to divide by, or a read failed; never 0.
        double? NetMultiplier,
        double NetProfit12Mo,
        double? DaysSalesOutstanding,
        // True when both reads worked.
        bool DataLoaded,
        // D57 (Codex 20 Dec): the window measured, yyyyMM inclusive.
        int FromPeriod = 0,
        int ToPeriod = 0,
        // D57a (third review): which of the two reads worked. DSO needs only the billing.
        bool BilledLoaded = false,
        bool LabourLoaded = false)
    {
        public static readonly FirmHealthResult Empty = new(0.0, 0.0, null, 0.0, null, false);

        /// <summary>Which read failed, in words a tile or a tool can show (1-25); empty when both worked.</summary>
        public string NotLoadedReason => (BilledLoaded, LabourLoaded) switch
        {
            (true, true) => "",
            (false, true) => FailedBilled,
            (true, false) => FailedLabour,
            _ => DataLoaded ? "" : FailedBoth,
        };

        public const string FailedBilled = "The read of the last 12 months' invoices from Deltek failed";
        public const string FailedLabour = "The read of the last 12 months' timesheet labour cost from Deltek failed";
        public const string FailedBoth = "The reads of the last 12 months' invoices and timesheet labour cost from Deltek failed";
    }
}
