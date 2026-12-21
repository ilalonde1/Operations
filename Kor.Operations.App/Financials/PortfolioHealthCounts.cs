#nullable enable
using System.Collections.Generic;
using System.Linq;

namespace Kor.Operations.Financials
{
    /// <summary>
    /// The one definition of the portfolio trend's three buckets, shared by the Financials screen and the morning
    /// composer: Healthy = High Confidence + Watch, Watch = At Risk, Critical = Critical. A job with no hours budget is not
    /// rated: it is in none of the three nor in the Total they are shares of, and is counted in NoBudget.
    /// </summary>
    public sealed record PortfolioHealthCounts(int Healthy, int Watch, int Critical, int Total, int NoBudget = 0)
    {
        public static PortfolioHealthCounts From(IEnumerable<UtilizationRow> rows) => FromLevels(rows.Select(r => r.ConfidenceLevel));

        public static PortfolioHealthCounts FromLevels(IEnumerable<DeliveryConfidenceLevel> levels)
        {
            int healthy = 0, watch = 0, critical = 0, noBudget = 0;
            foreach (var level in levels)
            {
                switch (level)
                {
                    case DeliveryConfidenceLevel.Critical: critical++; break;
                    case DeliveryConfidenceLevel.AtRisk: watch++; break;
                    case DeliveryConfidenceLevel.NoBudget: noBudget++; break;
                    default: healthy++; break;
                }
            }
            return new PortfolioHealthCounts(healthy, watch, critical, healthy + watch + critical, noBudget);
        }

        /// <summary>The words shown beside the counts wherever they are shown; empty when every job is rated.</summary>
        public static string NoBudgetNote(int noBudget) => noBudget > 0 ? $"{noBudget} with no budget (not rated)" : "";
    }
}
