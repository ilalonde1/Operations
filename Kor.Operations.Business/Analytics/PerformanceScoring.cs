#nullable enable

namespace Kor.Operations.PMTools;

public static class PerformanceScoring
{
    public static void ScorePmDmGroups(List<PmPerformanceSummaryRow> groups)
    {
        if (groups.Count == 0) return;

        // Estimation Accuracy: percentile rank of |AvgEngDelta| — LOWER absolute delta = HIGHER score
        var absDeltas = groups.Where(r => Math.Abs(r.AvgEngDelta) > 0).Select(r => Math.Abs(r.AvgEngDelta)).OrderBy(v => v).ToList();
        var nDelta = absDeltas.Count;

        // Revenue Efficiency: percentile rank of AvgFeePerHr — HIGHER = better
        var feePerHrs = groups.Where(r => r.AvgFeePerHr > 0).Select(r => r.AvgFeePerHr).OrderBy(v => v).ToList();
        var nFee = feePerHrs.Count;

        foreach (var row in groups)
        {
            // Estimation Accuracy — inverted percentile (lower delta = higher rank)
            if (nDelta > 1 && Math.Abs(row.AvgEngDelta) > 0)
            {
                var absDelta = Math.Abs(row.AvgEngDelta);
                var above = absDeltas.Count(v => v > absDelta);
                row.EstimationAccuracyScore = Math.Min(100, ((double)above / (nDelta - 1)) * 100);
            }

            // Revenue Efficiency — standard percentile
            if (nFee > 1 && row.AvgFeePerHr > 0)
            {
                var below = feePerHrs.Count(v => v < row.AvgFeePerHr);
                row.RevenueEfficiencyScore = Math.Min(100, ((double)below / (nFee - 1)) * 100);
            }

            // Composite: Delivery 30% + Estimation 30% + Revenue 20% + AR 20%
            row.PerformanceScore = Math.Round(
                row.DeliveryHealthScore * 0.30 +
                row.EstimationAccuracyScore * 0.30 +
                row.RevenueEfficiencyScore * 0.20 +
                row.ArManagementScore * 0.20, 0);
        }
    }

    public static void ScoreEmployeesSecondPass(
        List<EmployeeSummaryRow> groups,
        IReadOnlyList<EmployeeProjectHours> employeeProjectHours,
        Func<string, bool> projectIsKnown)
    {
        if (groups.Count > 0)
        {
            ScoreWithinRole(groups);
            foreach (var row in groups)
            {
                // Consistency: coefficient of variation of the period's hours across projects (lower = steadier)
                var hrsPerProject = employeeProjectHours
                    .Where(e => e.EmployeeId.Equals(row.EmployeeId, StringComparison.OrdinalIgnoreCase)
                        && projectIsKnown(e.Wbs1) && (e.RecentEngHrs + e.RecentDraftHrs) > 0)
                    // One value per project: a person with two Deltek IDs (row 10364) can have a row under each.
                    .GroupBy(e => e.Wbs1, StringComparer.OrdinalIgnoreCase)
                    .Select(g => g.Sum(e => e.RecentEngHrs + e.RecentDraftHrs))
                    .ToList();
                if (hrsPerProject.Count >= 3)
                {
                    var mean = hrsPerProject.Average();
                    var stdDev = Math.Sqrt(hrsPerProject.Sum(h => (h - mean) * (h - mean)) / hrsPerProject.Count);
                    row.ConsistencyScore = mean > 0 ? stdDev / mean : 0;
                }

                // Peer comparison: compare Fee/Hr against employees with the same primary construction type
                if (row.FeePerHr > 0 && !string.IsNullOrWhiteSpace(row.PrimaryConstructionType))
                {
                    var peerGroup = groups
                        .Where(p => p != row
                            && p.FeePerHr > 0 && p.HasGrade
                            && p.PrimaryConstructionType.Equals(row.PrimaryConstructionType, StringComparison.OrdinalIgnoreCase))
                        .Select(p => p.FeePerHr)
                        .ToList();

                    if (peerGroup.Count >= 2)
                    {
                        var median = Median(peerGroup);
                        row.PeerGroupMedianFeePerHr = median;
                        row.VsPeerPct = median > 0 ? (row.FeePerHr / median) * 100 : 0;
                        row.PeerCount = peerGroup.Count;
                    }
                }
            }
        }
    }


    /// <summary>Weight of the billable part (the person's own time) in the grade (row 10365; tune with Jim).</summary>
    public const double BillableWeight = 0.40;
    /// <summary>Weight of the value-per-hour part.</summary>
    public const double EfficiencyWeight = 0.60;
    /// <summary>The score of a person exactly typical for their role on both parts (a B).</summary>
    public const double TypicalScore = 75;

    /// <summary>The score from its two parts (each 100 = typical for the role): TypicalScore + 0.40 × (billable − 100)
    /// + 0.60 × (value − 100), within 0..100. Also the check that a stored snapshot was scored by this rule.</summary>
    public static double ScoreFromParts(double billablePart, double valuePart)
        => Math.Round(Math.Clamp(TypicalScore + BillableWeight * (billablePart - 100) + EfficiencyWeight * (valuePart - 100), 0, 100), 0);

    /// <summary>
    /// The one grading rule (row 10365), used by the live summary (the quarterly backfill was removed in d667904b). Within each
    /// GradeRole, the TYPICAL person is the median of the graded people: billable part = BillablePct ÷ typical
    /// BillablePct × 100; value part = ValueIndex ÷ typical ValueIndex × 100; score = ScoreFromParts. No ranking.
    /// A row without a grade (HasGrade false) scores 0, shown as "n/a" with its reason.
    /// </summary>
    public static void ScoreWithinRole(List<EmployeeSummaryRow> groups)
    {
        foreach (var role in groups.GroupBy(r => r.GradeRole ?? "", StringComparer.OrdinalIgnoreCase))
        {
            var graded = role.Where(r => r.HasGrade).ToList();
            var typicalBillable = Median(graded.Select(r => r.BillablePct).ToList());
            var typicalValue = Median(graded.Select(r => r.ValueIndex).ToList());
            foreach (var row in role)
            {
                row.RoleGroupSize = graded.Count;
                if (!row.HasGrade)
                {
                    row.BillableRateScore = 0; row.EfficiencyScore = 0; row.ProductivityScore = 0;
                    row.Band = "";
                    row.Reasoning = GradeReasoning.Write(row, typicalBillable, typicalValue);
                    row.Synopsis = GradeReasoning.Synopsis(row);
                    continue;
                }
                row.BillableRateScore = typicalBillable > 0 ? row.BillablePct / typicalBillable * 100 : 100;
                row.EfficiencyScore = typicalValue > 0 ? row.ValueIndex / typicalValue * 100 : 100;
                row.ProductivityScore = ScoreFromParts(row.BillableRateScore, row.EfficiencyScore);
                // The range comes from the value estimate's 80% range; billable % is measured, not estimated.
                row.ScoreLow = typicalValue > 0 ? ScoreFromParts(row.BillableRateScore, row.ValueLow / typicalValue * 100) : row.ProductivityScore;
                row.ScoreHigh = typicalValue > 0 ? ScoreFromParts(row.BillableRateScore, row.ValueHigh / typicalValue * 100) : row.ProductivityScore;
                row.Band = row.ScoreLow > TypicalScore ? "Above typical" : row.ScoreHigh < TypicalScore ? "Below typical" : "Typical";
                row.Reasoning = GradeReasoning.Write(row, typicalBillable, typicalValue);
                row.Synopsis = GradeReasoning.Synopsis(row);
                row.Actions = GradeReasoning.WriteActions(row, typicalBillable);
            }
        }
    }

    public static double Median(IReadOnlyList<double> values)
    {
        if (values.Count == 0) return 0;
        var sorted = new List<double>(values);
        sorted.Sort();
        var n = sorted.Count;
        return n % 2 == 1 ? sorted[n / 2] : (sorted[n / 2 - 1] + sorted[n / 2]) / 2.0;
    }
}
