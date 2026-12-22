#nullable enable
namespace Kor.Operations.PMTools;

public sealed class YearTrendRow
{
    public int Year { get; init; }
    /// <summary>C6 (round 3): months of the year that Deltek holds opening dates for: 12, fewer for the first year it
    /// holds them, 0 for a year before that (the row is then a stray dated job or two).</summary>
    public int MonthsCovered { get; init; } = 12;
    public bool IsPartYear => MonthsCovered < 12;
    /// <summary>The Year cell: "2021 (2 mo)" for a part year, "2014 (stray)" for a year before the dates begin.</summary>
    public string YearText => MonthsCovered switch
    {
        >= 12 => Year.ToString(System.Globalization.CultureInfo.InvariantCulture),
        0 => $"{Year} (stray)",
        _ => $"{Year} ({MonthsCovered} mo)",
    };
    public string YearNote => MonthsCovered switch
    {
        >= 12 => "Year the project was opened",
        0 => $"Deltek holds no opening dates for {Year}: this row is only the {ProjectCount} {(ProjectCount == 1 ? "job that happens" : "jobs that happen")} to carry one, not that year's jobs. Do not compare it with any year.",
        _ => $"Only {MonthsCovered} {(MonthsCovered == 1 ? "month" : "months")} of {Year}: Deltek holds no opening date before then. Not a full year: do not compare its totals with later years.",
    };
    public int ProjectCount { get; init; }
    public double TotalFee { get; init; }
    public double AvgFee { get; init; }
    public double AvgFeePerHr { get; init; }
    public double AvgNetFeePerHr { get; init; }
    /// <summary>How many of the year's jobs its dollars per hour leaves out (HistoricalProjectRow.RateRule).</summary>
    public int UnratedJobs { get; init; }
    public string RateNote => HistoricalProjectRow.RateNote(UnratedJobs, ProjectCount);
    public double WeightedEngPct { get; init; }
    /// <summary>Drafting as a share of production hours (eng + draft); 0 when there are none. Jim, 18 Dec (X33).</summary>
    public double WeightedDraftPct { get; init; }
    /// <summary>D103 (Codex 20 Dec): false when the year has no production hours (both shares 0; they add to 1 otherwise),
    /// the rule HistoricalAnalyticsViewModel.SplitText uses. The Eng% / Draft% cells then show a dash, not 0% / 0%.</summary>
    public bool HasProduction => WeightedEngPct != 0 || WeightedDraftPct != 0;
    /// <summary>The Eng% cell: null (a dash) without production hours.</summary>
    public double? EngPctCell => HasProduction ? WeightedEngPct : null;
    /// <summary>The Draft% cell: null (a dash) without production hours.</summary>
    public double? DraftPctCell => HasProduction ? WeightedDraftPct : null;
    public double WeightedBillablePct { get; init; }
    public double AvgSubPct { get; init; }
    public double WeightedOverheadRatio { get; init; }
    public double TotalArOutstanding { get; init; }
    /// <summary>Firm-wide billable % for this year (from ALL tkDetail, not just filtered projects); null (a dash) for a
    /// year with no time records, which start in 2019.</summary>
    public double? FirmBillablePct { get; init; }

    /// <summary>Share of this year's fee on jobs still active in Deltek (Ian 20 Dec: 2026 showed $729/hr against $270-330
    /// other years). $/hr is contract fee over the hours logged SO FAR, so a year whose jobs have just started reads high
    /// until their hours land: live 20 Dec, 94% of 2026's fee and 74% of 2025's was on active jobs, 34-56% for 2022-24.</summary>
    public double ActiveFeePct { get; init; }

    /// <summary>More than this share of the fee still on active jobs marks the year's $/hr as in progress.</summary>
    public const double InProgressThreshold = 0.5;

    /// <summary>The year's $/hr is not settled yet: most of its fee is on jobs still being worked.</summary>
    public bool IsInProgress => ActiveFeePct > InProgressThreshold;

    /// <summary>The $/hr cell's note, in plain words.</summary>
    public string FeePerHrNote => (IsInProgress
        ? $"In progress: {ActiveFeePct:P0} of this year's fee is on jobs still active. $/hr is fee ÷ hours logged so far, so it falls as those jobs' hours are logged."
        : "Total fee of the jobs opened this year ÷ their engineering + drafting hours logged so far, finished or not.") + " " + RateNote;
}
