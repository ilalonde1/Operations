#nullable enable

namespace Kor.Operations.PMTools;

public static class YearTrendService
{
    public static List<YearTrendRow> Build(
        IReadOnlyList<HistoricalProjectRow> visible,
        FirmUtilizationStats? firmUtilization = null)
    {
        return visible
            .Where(r => r.OpenYear.HasValue)
            .GroupBy(r => r.OpenYear!.Value)
            .Select(g =>
            {
                var rows = g.ToList();
                var totalEng = rows.Sum(r => r.EngHrs);
                var totalDraft = rows.Sum(r => r.DraftHrs);
                var totalProd = totalEng + totalDraft;
                var totalAll = rows.Sum(r => r.TotalAllHrs);
                var totalFee = rows.Sum(r => r.TotalFee);
                var overheadHrs = rows.Sum(r => r.AdminHrs + r.NonBillHrs);
                var activeFee = rows.Where(r => ProjectStatus.IsActive(r.Status)).Sum(r => r.TotalFee);
                var rated = RatedJobs.From(rows);
                return new YearTrendRow
                {
                    Year = g.Key,
                    ProjectCount = rows.Count,
                    TotalFee = totalFee,
                    AvgFee = rows.Count > 0 ? totalFee / rows.Count : 0,
                    AvgFeePerHr = rated.FeePerHr,
                    UnratedJobs = rated.LeftOut,
                    AvgNetFeePerHr = rated.NetFeePerHr,
                    WeightedEngPct = totalProd > 0 ? totalEng / totalProd : 0,
                    WeightedDraftPct = totalProd > 0 ? totalDraft / totalProd : 0,
                    WeightedBillablePct = totalAll > 0 ? rows.Sum(r => r.BillableHrs) / totalAll : 0,
                    AvgSubPct = totalFee > 0 ? rows.Sum(r => r.SubCost) / totalFee : 0,
                    WeightedOverheadRatio = totalAll > 0 ? overheadHrs / totalAll : 0,
                    TotalArOutstanding = rows.Sum(r => r.ArTotal),
                    FirmBillablePct = firmUtilization?.ByYear.TryGetValue(g.Key, out var u) == true && u.Total > 0
                        ? u.Billable / u.Total : null,
                    ActiveFeePct = totalFee > 0 ? activeFee / totalFee : 0,
                };
            })
            .OrderByDescending(r => r.Year)
            .ToList();
    }
}

/// <summary>
/// Dollars per hour of a group of jobs (a fee band, a construction type, a year opened) under HistoricalProjectRow.RateRule:
/// the fee of the jobs with whole hours over their production hours. The group's other columns still count every job.
/// </summary>
public readonly record struct RatedJobs(double Fee, double Net, double Hours, int LeftOut, int Jobs)
{
    public double FeePerHr => Hours > 0 ? Fee / Hours : 0;
    public double NetFeePerHr => Hours > 0 ? Net / Hours : 0;
    public string Note => HistoricalProjectRow.RateNote(LeftOut, Jobs);

    public static RatedJobs From(IReadOnlyCollection<HistoricalProjectRow> rows)
    {
        var rated = rows.Where(r => !r.HoursIncomplete).ToList();
        return new RatedJobs(rated.Sum(r => r.TotalFee), rated.Sum(r => r.TotalFee - r.SubCost), rated.Sum(r => r.TotalEngDraft), rows.Count - rated.Count, rows.Count);
    }
}
