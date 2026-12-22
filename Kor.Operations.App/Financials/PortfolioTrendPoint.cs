#nullable enable
using System;

namespace Kor.Operations.Financials
{
    public sealed class PortfolioTrendPoint
    {
        public DateTime SnapshotDate { get; }
        public string DateLabel { get; }
        public int HealthyCount { get; }
        public int WatchCount { get; }
        public int CriticalCount { get; }
        public int TotalProjects { get; }

        // D92 (Codex 20 Dec): the stored series has three buckets; the names say which levels each one holds.
        public const string HealthyLabel = "High Confidence or Watch";
        public const string WatchLabel = "At Risk";
        public const string CriticalLabel = "Critical";

        public string HealthyTooltip => $"{HealthyCount} projects - {HealthyLabel}";
        public string WatchTooltip => $"{WatchCount} projects - {WatchLabel}";
        public string CriticalTooltip => $"{CriticalCount} projects - {CriticalLabel}";

        /// <summary>When the day's count was last saved, on the PC's clock; null when the row's time was not read (row 10574).</summary>
        public DateTime? StoredAt { get; }

        /// <summary>
        /// The Monday of the week the counting rule changed (row 10574, 22 Dec 2026). The stored history is not rewritten: weeks
        /// saved before it keep the older rule's counts (the 22 Dec all-active row: 781 projects, 672 healthy; the rule since
        /// rates 294 of them and leaves 487 with no hours budget unrated), so the chart says where the change is.
        /// It is the week of the release that first saves under the new rule; if that release moves to another week, move this.
        /// </summary>
        public static readonly DateTime RuleChangeWeek = new(2026, 12, 21);

        /// <summary>The words that mark the change, wherever the stored weekly counts are shown or explained.</summary>
        public const string RuleChangeNote =
            "Rule change in the week of 21 Dec 2026: the points before it were saved under the older rule, which counted a job with no hours budget " +
            "among the rated; from that week on a job with no hours budget is not rated and is in no count, so the line can step there for that reason alone.";

        public PortfolioTrendPoint(DateTime snapshotDate, int healthy, int watch, int critical, int total, DateTime? storedAt = null)
        {
            StoredAt = storedAt;
            SnapshotDate = snapshotDate.Date;
            DateLabel = snapshotDate.ToString("MM-dd");
            HealthyCount = healthy;
            WatchCount = watch;
            CriticalCount = critical;
            TotalProjects = total;
        }
    }
}
