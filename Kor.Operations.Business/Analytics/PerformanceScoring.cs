#nullable enable

namespace Kor.Operations.PMTools;

public static class PerformanceScoring
{
    /// <param name="estimation">The estimation error accuracy ranks and the number of jobs it is over: engineering for
    /// PMs (the default), drafting for drafting managers (D22, Ian 21 Dec, #157839).</param>
    public static void ScorePmDmGroups(List<PmPerformanceSummaryRow> groups,
        Func<PmPerformanceSummaryRow, (double MeanAbsError, int Jobs)>? estimation = null)
    {
        if (groups.Count == 0) return;
        var error = estimation ?? (r => (r.MeanAbsEngError, r.EstimatedEngJobs));

        // Estimation Accuracy: percentile rank of the error the caller gives (P7: total absolute error ÷ total estimated
        // hours; it was the mean ABSOLUTE per-job error in hours) — LOWER = HIGHER score. D22 (Codex
        // 20 Dec, round 2): it ranked |signed mean delta| and skipped a delta of exactly 0, so a perfect estimate was
        // unranked and +50 / -50 on two jobs looked perfect. Now every group with an estimated job is ranked, 0 the best.
        bool Ranked(PmPerformanceSummaryRow r) => error(r).Jobs > 0;
        var absDeltas = groups.Where(Ranked).Select(r => Math.Abs(error(r).MeanAbsError)).OrderBy(v => v).ToList();
        var nDelta = absDeltas.Count;

        // Revenue Efficiency: percentile rank of BilledPerHr — HIGHER = better
        var billedPerHrs = groups.Where(r => r.BilledPerHr > 0).Select(r => r.BilledPerHr).OrderBy(v => v).ToList();
        var nFee = billedPerHrs.Count;

        foreach (var row in groups)
        {
            // Estimation Accuracy — inverted percentile (lower delta = higher rank)
            // D22 (Codex 20 Dec): ties rank together at their midpoint (two equal rates used to both score 0).
            if (nDelta > 1 && Ranked(row))
            {
                var absDelta = Math.Abs(error(row).MeanAbsError);
                var above = absDeltas.Count(v => v > absDelta);
                var tiedOthers = absDeltas.Count(v => v == absDelta) - 1;
                row.EstimationAccuracyScore = Math.Min(100, ((above + 0.5 * tiedOthers) / (nDelta - 1)) * 100);
            }

            // Revenue Efficiency — standard percentile, ties at their midpoint (D22)
            if (nFee > 1 && row.BilledPerHr > 0)
            {
                var below = billedPerHrs.Count(v => v < row.BilledPerHr);
                var tiedOthers = billedPerHrs.Count(v => v == row.BilledPerHr) - 1;
                row.RevenueEfficiencyScore = Math.Min(100, ((below + 0.5 * tiedOthers) / (nFee - 1)) * 100);
            }

            // Composite: Delivery 30% + Estimation 30% + Revenue 20% + AR 20%. D23 (Codex 20 Dec): each part is held
            // within 0-100 first, so no part can lift or sink the grade beyond its weight.
            row.PerformanceScore = Math.Round(
                Math.Clamp(row.DeliveryHealthScore, 0, 100) * 0.30 +
                Math.Clamp(row.EstimationAccuracyScore, 0, 100) * 0.30 +
                Math.Clamp(row.RevenueEfficiencyScore, 0, 100) * 0.20 +
                Math.Clamp(row.ArManagementScore, 0, 100) * 0.20, 0);
        }
    }

    public static void ScoreEmployeesSecondPass(List<EmployeeSummaryRow> groups)
    {
        if (groups.Count > 0)
        {
            ScoreWithinRole(groups);
            foreach (var row in groups)
            {
                // "Workload Pattern" (CV of hours across projects) was removed 20 Dec on Ian's word "Remove the row" (#157089):
                // it labelled 20 of 20 graded people Erratic (LiveWorkloadPattern).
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


    /// <summary>The billable part's share of the score (the person's own time; row 10365, tune with Jim). A share, not the points a part moves
    /// the score by: that is the share times <see cref="Spread"/>.</summary>
    public const double BillableWeight = 0.40;
    /// <summary>The value-per-hour part's share of the score.</summary>
    public const double EfficiencyWeight = 0.60;
    /// <summary>How far a score moves from typical for each point its parts are from it: 2, twice the 1 it was (Ian, 24 Dec 2026: "make the
    /// grade spreads larger"). The shares, the typical score and the 0 to 100 limits are as they were; the likely range widens with it.</summary>
    public const double Spread = 2.0;
    /// <summary>The score of a person exactly typical for their role on both parts (a B).</summary>
    public const double TypicalScore = 75;

    /// <summary>The score from its two parts (each 100 = typical for the role): TypicalScore + 0.80 × (billable − 100)
    /// + 1.20 × (value − 100), within 0..100. Also the check that a stored snapshot was scored by this rule.</summary>
    public static double ScoreFromParts(double billablePart, double valuePart)
        => Math.Round(Math.Clamp(UnclampedFromParts(billablePart, valuePart), 0, 100), 0);

    /// <summary>The score before it is held within 0-100 and rounded (the review sheet says when it was held).</summary>
    public static double UnclampedFromParts(double billablePart, double valuePart)
        => TypicalScore + BillableWeight * Spread * (billablePart - 100) + EfficiencyWeight * Spread * (valuePart - 100);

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

            // D104 (Codex 20 Dec): a grade says "compared with the typical person in the role", so it needs someone
            // to compare with and a typical above zero. The only graded person in a role used to BE the typical and
            // score exactly 75 whatever they did; a zero typical scored everyone typical on that part.
            var noComparison = graded.Count < MinComparablePeople ? $"Fewer than {MinComparablePeople} graded people in {role.Key} to compare with"
                : typicalBillable <= 0 ? $"No typical billable time in {role.Key} to compare with"
                : typicalValue <= 0 ? $"No typical value of work in {role.Key} to compare with"
                : "";
            if (noComparison.Length > 0)
            {
                foreach (var row in graded)
                {
                    row.HasGrade = false;
                    row.NoGradeReason = noComparison;
                }
                graded.Clear();
            }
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

    /// <summary>D104: the fewest graded people in a role for a comparison to mean anything (the person and one other).</summary>
    public const int MinComparablePeople = 2;

    public static double Median(IReadOnlyList<double> values)
    {
        if (values.Count == 0) return 0;
        var sorted = new List<double>(values);
        sorted.Sort();
        var n = sorted.Count;
        return n % 2 == 1 ? sorted[n / 2] : (sorted[n / 2 - 1] + sorted[n / 2]) / 2.0;
    }
}
