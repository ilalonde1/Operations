#nullable enable
namespace Kor.Operations.PMTools
{
    internal sealed class FeeBandSummaryRow
    {
        public string Band { get; init; } = "";
        public int ProjectCount { get; init; }
        public double TotalFee { get; init; }
        public double AvgFeePerHr { get; init; }
        public double AvgNetFeePerHr { get; init; }
        public double WeightedEngPct { get; init; }
        public double WeightedDraftPct { get; init; }
        /// <summary>D103: no production hours (both shares 0) shows a dash in the cells; as YearTrendRow.HasProduction.</summary>
        public bool HasProduction => WeightedEngPct != 0 || WeightedDraftPct != 0;
        public double? EngPctCell => HasProduction ? WeightedEngPct : null;
        public double? DraftPctCell => HasProduction ? WeightedDraftPct : null;
        public double WeightedBillablePct { get; init; }
        public double AvgSubPct { get; init; }
        public double AvgOverheadRatio { get; init; }
        public double TotalArOutstanding { get; init; }
        public double BudgetAccuracyPct { get; init; }
        public double MedianFeePerHr { get; init; }
        public int ClosedProjectCount { get; init; }
    }
}
