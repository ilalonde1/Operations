#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace Kor.Operations.Shared
{
    /// <summary>
    /// Peer-based budget estimation shared between FinancialsService and HistoricalAnalyticsService.
    /// Finds similar completed projects (fee ±15%, then ±30% when fewer than 3; tiered on construction type/category/phase)
    /// and uses their median eng/draft hours as the budget estimate. <see cref="Choose{T}"/> is the one copy of the
    /// similar-jobs rule: the Analytics "similar completed projects" list calls it too.
    /// </summary>
    internal static class PeerBudgetEstimator
    {
        public sealed class PeerProject
        {
            public string Wbs1 { get; set; } = "";
            public double Fee { get; set; }
            public string Phase { get; set; } = "";
            public string ConstructionType { get; set; } = "";
            public string ProjectCategory { get; set; } = "";
            public double EngHrs { get; set; }
            public double DraftHrs { get; set; }
        }

        /// <summary>
        /// Find similar peers and return median eng/draft hours.
        /// Adaptive fee range (±15% then ±30%), tiered matching on type/category/phase, the 8 closest in fee.
        /// Returns (0,0,0) if fewer than 3 peers found.
        /// </summary>
        public static (double engHrs, double draftHrs, int peerCount) Estimate(
            double fee, string? phase, string? constructionType, string? projectCategory,
            List<PeerProject> allPeers, string excludeWbs1)
        {
            if (fee <= 0 || allPeers.Count == 0) return (0, 0, 0);

            var peers = Choose(
                allPeers.Where(p => !p.Wbs1.Equals(excludeWbs1, StringComparison.OrdinalIgnoreCase)),
                fee, phase, constructionType, projectCategory,
                p => p.Fee, p => p.Phase, p => p.ConstructionType, p => p.ProjectCategory, p => p.Wbs1);
            if (peers.Count < MinPeers) return (0, 0, 0);

            return (Median(peers.Select(p => p.EngHrs).ToList()),
                    Median(peers.Select(p => p.DraftHrs).ToList()),
                    peers.Count);
        }

        private const int MinPeers = 3;

        /// <summary>A fee in dollars to four places, so a limit is worked in decimal; null when it is no amount.</summary>
        private static decimal? Money(double fee)
            => double.IsFinite(fee) && Math.Abs(fee) < 1e20 ? Math.Round((decimal)fee, 4) : null;

        /// <summary>
        /// The similar jobs of a job with this fee, among the candidates given (the caller has already taken out the job
        /// itself and whatever else may not be a peer). The rule, in order:
        /// 1. Fee within ±15% of the job's; when fewer than 3 are that close, within ±30%. A fee exactly on a limit is
        ///    inside it: the limits are worked in decimal (board row 10574: in binary, 100 × 1.15 is 114.99999999999999,
        ///    and a job at exactly 115 fell out).
        /// 2. The first of these groups that holds 3 or more: same type + category + phase, type + phase,
        ///    type + category, type, phase, all of them.
        /// 3. The 8 closest in fee; equally close, the lower job number first (so the list does not depend on the order
        ///    Deltek returned the rows in).
        /// Empty when fewer than 3 are within ±30%.
        /// </summary>
        public static List<T> Choose<T>(
            IEnumerable<T> candidates, double fee, string? phase, string? constructionType, string? projectCategory,
            Func<T, double> feeOf, Func<T, string?> phaseOf, Func<T, string?> typeOf, Func<T, string?> categoryOf, Func<T, string> jobOf)
        {
            if (Money(fee) is not decimal target || target <= 0) return new List<T>();

            var ph = (phase ?? "").Trim();
            var ct = (constructionType ?? "").Trim();
            var cat = (projectCategory ?? "").Trim();
            var hasPhase = ph.Length > 0;
            var hasType = ct.Length > 0;
            var hasCat = cat.Length > 0;
            static bool Same(string? value, string wanted) => (value ?? "").Trim().Equals(wanted, StringComparison.OrdinalIgnoreCase);

            var priced = new List<(T Job, decimal Fee)>();
            foreach (var c in candidates)
                if (Money(feeOf(c)) is decimal f) priced.Add((c, f));

            // Adaptive fee range: try tight first, widen if not enough peers found.
            //   ±15%  →  e.g. $200K project matches $170K–$230K  (best quality peers)
            //   ±30%  →  e.g. $200K project matches $140K–$260K  (fallback if tight pool is too small)
            // Requires 3+ peers at each tier before accepting the pool.
            foreach (var pct in new[] { 0.15m, 0.30m })
            {
                var feeMin = target * (1m - pct);
                var feeMax = target * (1m + pct);
                var near = priced.Where(c => c.Fee >= feeMin && c.Fee <= feeMax).ToList();
                if (near.Count < MinPeers) continue;

                // Tiered: type+cat+phase → type+phase → type+cat → type → phase → all
                var pools = new List<List<(T Job, decimal Fee)>>();
                if (hasType && hasCat && hasPhase)
                    pools.Add(near.Where(c => Same(typeOf(c.Job), ct) && Same(categoryOf(c.Job), cat) && Same(phaseOf(c.Job), ph)).ToList());
                if (hasType && hasPhase)
                    pools.Add(near.Where(c => Same(typeOf(c.Job), ct) && Same(phaseOf(c.Job), ph)).ToList());
                if (hasType && hasCat)
                    pools.Add(near.Where(c => Same(typeOf(c.Job), ct) && Same(categoryOf(c.Job), cat)).ToList());
                if (hasType)
                    pools.Add(near.Where(c => Same(typeOf(c.Job), ct)).ToList());
                if (hasPhase)
                    pools.Add(near.Where(c => Same(phaseOf(c.Job), ph)).ToList());
                pools.Add(near);

                // Top 8 by fee proximity; the job number settles a tie.
                return pools.First(p => p.Count >= MinPeers)
                    .OrderBy(c => Math.Abs(c.Fee - target))
                    .ThenBy(c => jobOf(c.Job), StringComparer.Ordinal)
                    .Take(8)
                    .Select(c => c.Job)
                    .ToList();
            }

            return new List<T>();
        }

        public static double Median(List<double> values)
        {
            if (values.Count == 0) return 0;
            var sorted = new List<double>(values);
            sorted.Sort();
            int mid = sorted.Count / 2;
            return sorted.Count % 2 == 0 ? (sorted[mid - 1] + sorted[mid]) / 2.0 : sorted[mid];
        }
    }
}
