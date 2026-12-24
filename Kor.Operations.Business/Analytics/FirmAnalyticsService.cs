#nullable enable
using System.Data.Odbc;
using Kor.Operations.App.Options;
using Kor.Operations.Data;
using Kor.Operations.Financials;
using static Kor.Operations.Data.DataReaderHelpers;
using static Kor.Operations.Financials.LaborCodes;

namespace Kor.Operations.PMTools;

public sealed class FirmAnalyticsService
{
    private readonly DeltekOdbcOptions _opts;
    private readonly string _catalog;

    public FirmAnalyticsService(DeltekOdbcOptions opts)
    {
        _opts = opts ?? throw new ArgumentNullException(nameof(opts));
        _catalog = DeltekCatalogValidator.ResolveCatalog(opts.Catalog);
    }

    public FirmUtilizationStats LoadFirmUtilizationSync(CancellationToken ct)
        => LoadFirmUtilizationSync(null, null, ct);

    /// <summary>3-29 (third review, 23 Dec): the dates read when a caller gives none: everything up to the end of <paramref name="today"/>.
    /// Hours dated later (booked leave, on 23 Dec 135 hours of 2026 and 7.5 of 2027) are not worked yet and were counted.</summary>
    public static (DateTime? From, DateTime Until) Window(DateTime? from, DateTime? until, DateTime today)
        => (from, until ?? today.Date.AddDays(1));

    /// <summary>The stats of the hours read, one row a year. A share of no hours is null, never 0%.</summary>
    public static FirmUtilizationStats Compose(IEnumerable<(int Year, double Total, double Billable)> years)
    {
        var rows = years.ToList();
        var (total, billable) = (rows.Sum(y => y.Total), rows.Sum(y => y.Billable));
        return new FirmUtilizationStats
        {
            TotalHrs = total,
            BillableHrs = billable,
            BillablePct = FirmUtilizationStats.Share(billable, total),
            ByYear = rows.Where(y => y.Year > 0).ToDictionary(y => y.Year, y => (y.Total, y.Billable)),
        };
    }

    /// <summary>The same firmwide definition, restricted to [from, until) when both dates are supplied; up to today when neither is.</summary>
    public FirmUtilizationStats LoadFirmUtilizationSync(DateTime? from, DateTime? until, CancellationToken ct)
    {
        if (from.HasValue != until.HasValue || (from.HasValue && from.Value >= until!.Value))
            throw new ArgumentException("Supply an increasing pair of dates, or neither date.");
        var window = Window(from, until, DateTime.Today);
        using var cn = CreateConnection();
        cn.Open();
        using var cmd = cn.CreateCommand();
        cmd.CommandTimeout = SqlTimeouts.Batch;
        cmd.CommandText = $@"
SELECT
    YEAR(TransDate) AS Yr,
    SUM(COALESCE(RegHrs,0)+COALESCE(OvtHrs,0)+COALESCE(SpecialOvtHrs,0)) AS TotalHrs,
    SUM(CASE WHEN LaborCode NOT IN ({Admin}, {NonBillable})
              AND WBS1 NOT LIKE '[A-Z]%'
              AND WBS1 NOT LIKE '9[A-Z]%'
              AND WBS1 NOT LIKE '99%'
             THEN COALESCE(RegHrs,0)+COALESCE(OvtHrs,0)+COALESCE(SpecialOvtHrs,0) ELSE 0 END) AS BillableHrs
FROM [{_catalog}].dbo.tkDetail
WHERE TransDate IS NOT NULL
  {(window.From.HasValue ? "AND TransDate >= ?" : "")}
  AND TransDate < ?
  AND COALESCE(LineItemApprovalStatus,'') <> 'R'
GROUP BY YEAR(TransDate)
ORDER BY YEAR(TransDate);";

        if (window.From.HasValue)
            cmd.Parameters.Add("from", OdbcType.DateTime).Value = window.From.Value;
        cmd.Parameters.Add("until", OdbcType.DateTime).Value = window.Until;

        using var reg = ct.Register(() => { try { cmd.Cancel(); } catch { } });
        var years = new List<(int Year, double Total, double Billable)>();
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            ct.ThrowIfCancellationRequested();
            years.Add(((int)GetDouble(r, 0), GetDouble(r, 1), GetDouble(r, 2)));
        }

        return Compose(years);
    }

    private OdbcConnection CreateConnection()
    {
        var dsn = string.IsNullOrWhiteSpace(_opts.Dsn) ? "Deltek" : _opts.Dsn;
        var factory = new VpOdbcDsnFactory(dsn, _opts.User ?? "", _opts.Password ?? "", () => new Dictionary<string, string>());
        return factory.Create();
    }
}
