#nullable enable

namespace Kor.Operations.PMTools;

public static class YearTrendService
{
    public static List<YearTrendRow> Build(
        IReadOnlyList<HistoricalProjectRow> visible,
        FirmUtilizationStats? firmUtilization = null,
        DateTime? openDatesBegin = null)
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
                    // C6 (round 3): the first year Deltek holds opening dates for is part of a year.
                    MonthsCovered = MonthsCovered(g.Key, openDatesBegin),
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

    /// <summary>A month counts as the start of Deltek's opening dates when at least this many jobs were opened in it. Live
    /// 21 Dec 2026, of 10,019 client jobs: 1 job dated July 2014, 1 November 2015, 1 January 2017, then 37 in November 2021
    /// and every month after; 7,862 have no date.</summary>
    public const int JobsOfAKeptMonth = 5;

    /// <summary>C6 (round 3, row 10464): Deltek holds an opening date only from a first month, so that year's row is part
    /// of a year, and a row before it is a stray dated job or two, not that year's jobs. Begin is the first month with
    /// <see cref="JobsOfAKeptMonth"/> dated jobs; Earlier counts the dated jobs before it. Read from ALL the loaded jobs,
    /// never from the filtered ones.</summary>
    public static (DateTime? Begin, int Undated, int Total, int Earlier) OpenDateCoverage(IReadOnlyList<HistoricalProjectRow> all)
    {
        var begin = all.Where(r => r.OpenDate.HasValue)
            .GroupBy(r => new DateTime(r.OpenDate!.Value.Year, r.OpenDate.Value.Month, 1))
            .Where(g => g.Count() >= JobsOfAKeptMonth)
            .Select(g => (DateTime?)g.Key)
            .Min();
        return (begin, all.Count(r => !r.OpenDate.HasValue), all.Count, begin is { } b ? all.Count(r => r.OpenDate < b) : 0);
    }

    /// <summary>The months of a year that Deltek holds opening dates for: 12, the months left in the first year, or 0
    /// for a year before it.</summary>
    public static int MonthsCovered(int year, DateTime? openDatesBegin)
        => openDatesBegin is not { } b || year > b.Year ? 12 : year == b.Year ? 13 - b.Month : 0;

    /// <summary>The words of that fact, for the screen and for get_project_yoy_trend alike. Empty when no month has
    /// <see cref="JobsOfAKeptMonth"/> dated jobs.</summary>
    public static string OpenDateCoverageNote(IReadOnlyList<HistoricalProjectRow> all)
    {
        var (begin, undated, total, earlier) = OpenDateCoverage(all);
        if (begin is not { } b) return "";
        var months = 13 - b.Month;
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        // 3-20 (third review, 23 Dec): it said Deltek holds a date "only from" that month, which is the first with 5, not the first.
        return string.Create(inv, $"The year rows start at {b:MMMM yyyy}, the first month with {JobsOfAKeptMonth} or more dated jobs. The opening date is empty on {undated:N0} of all {total:N0} client jobs, which are in no year row. ")
            + (months < 12 ? string.Create(inv, $"So the {b.Year} row is {months} {(months == 1 ? "month" : "months")} of jobs, not a year: do not compare it with the years after it. ") : "")
            + (earlier > 0
                ? string.Create(inv, $"A row before {b.Year} is not that year's jobs: {earlier:N0} {(earlier == 1 ? "job carries" : "jobs carry")} an earlier date.")
                : string.Create(inv, $"No year before {b.Year} has a row."));
    }
}

/// <summary>
/// Dollars per hour of a group of jobs (a fee band, a construction type, a year opened) under HistoricalProjectRow.RateRule:
/// the fee of the jobs with whole hours over their production hours. The group's other columns still count every job, but for a band's or type's budget accuracy.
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
