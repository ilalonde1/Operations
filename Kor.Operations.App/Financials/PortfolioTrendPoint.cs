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

        public PortfolioTrendPoint(DateTime snapshotDate, int healthy, int watch, int critical, int total)
        {
            SnapshotDate = snapshotDate.Date;
            DateLabel = snapshotDate.ToString("MM-dd");
            HealthyCount = healthy;
            WatchCount = watch;
            CriticalCount = critical;
            TotalProjects = total;
        }
    }
}
