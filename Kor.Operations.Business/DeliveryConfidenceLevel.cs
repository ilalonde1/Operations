#nullable enable
namespace Kor.Operations.Financials
{
    public enum DeliveryConfidenceLevel
    {
        Critical = 0,
        AtRisk = 1,
        Watch = 2,
        HighConfidence = 3,
        /// <summary>No hours budget, so there is nothing to rate: no colour, and in none of the counts (row 10464).</summary>
        NoBudget = 4
    }
}
