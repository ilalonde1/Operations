#nullable enable

namespace Kor.Operations.PMTools;

/// <summary>
/// The billable-time TREND on Performance Summary: shown, never scored (Ian 20 Dec, #157085: "Do 1 and 2. And be clear -
/// I'm not trying to influence you to include BAD data").
///
/// Billable % (the grade's own definition: project billable + BD at <see cref="EmployeePerformanceService.BdCreditWeight"/>,
/// over available hours with leave out) on the last <see cref="QuartersPerHalf"/> quarters vs the
/// <see cref="QuartersPerHalf"/> before, each as % of the role's typical (median graded person) in that period. A change is
/// called only when it is bigger than the noise band: the <see cref="NoisePercentile"/> percentile, across the graded
/// people, of the gap between their odd and their even quarters over the same 8 quarters (two halves of one period,
/// where there is no real change to find).
///
/// Measured live 20 Dec (HistoricalEmployeeSummaryLiveTests.LiveTrendAndConsistency): band 3.1 points of typical, the
/// two years rank people alike (Spearman 0.91), 11 of 19 people beyond the band. NOT built, because the same test failed
/// them: the value trend (band 12.9 points, and the recent half reads low while its jobs are still being billed - 12 of
/// 19 changes were drops) and a "rests on N jobs" consistency label (the label agreed on two disjoint halves of a
/// person's jobs for 11 of 20 people, about chance).
/// </summary>
public static class EmployeeTrend
{
    public const int QuartersPerHalf = 4;
    public const double NoisePercentile = 0.8;
    /// <summary>Fewer available hours than this in a half: no figure for that half.</summary>
    public const double MinAvailableHours = 300;

    public const string Improving = "Improving";
    public const string Steady = "Steady";
    public const string Slipping = "Slipping";

    /// <summary>Billable % of a set of quarter rows, the grade's definition; null under <see cref="MinAvailableHours"/>.</summary>
    public static double? BillablePct(IEnumerable<QuarterlyEmployeeHours> rows)
    {
        var l = rows.ToList();
        var leave = EmployeePerformanceService.LeaveWbs1;
        var available = l.Where(h => !leave.Contains(h.Wbs1, StringComparer.OrdinalIgnoreCase)).Sum(h => h.TotalHrs - h.LeaveHrs);   // an office closure is leave on an overhead code
        if (available < MinAvailableHours) return null;
        var bd = l.Where(h => EmployeePerformanceService.IsBd(h.Wbs1)).Sum(h => h.TotalHrs);
        return (l.Sum(h => h.BillableHrs) + EmployeePerformanceService.BdCreditWeight * bd) / available;
    }

    /// <summary>Sets each graded row's trend from the quarterly hours; returns the noise band (points of typical), or
    /// null when there is too little data to set one. Rows without both halves get no trend.</summary>
    public static double? Apply(IReadOnlyList<EmployeeSummaryRow> rows, IReadOnlyList<QuarterlyEmployeeHours> quarterly, DateTime? today = null)
    {
        foreach (var r in rows)
        {
            r.BillableEarlierVsTypical = null; r.BillableRecentVsTypical = null; r.BillableTrend = ""; r.TrendBand = null;
            r.TrendRecentSpan = ""; r.TrendEarlierSpan = "";
            r.NoTrendReason = quarterly.Count == 0 ? EmployeeSummaryRow.NotReadYet : !r.HasGrade ? "no grade, so no trend" : "no year of hours on each side to compare";
        }
        var graded = rows.Where(r => r.HasGrade).ToList();
        if (graded.Count == 0 || quarterly.Count == 0) return null;

        var idToPerson = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in graded)
            foreach (var id in r.DeltekIds.Count > 0 ? r.DeltekIds : new[] { r.EmployeeId })
                idToPerson.TryAdd(id, r.EmployeeId);
        var mine = quarterly.Where(q => idToPerson.ContainsKey(q.EmployeeId))
            .GroupBy(q => idToPerson[q.EmployeeId], StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
        static int Qi(QuarterlyEmployeeHours q) => q.Year * 4 + (q.Quarter - 1);
        // The newest quarter with time, never past today's (a future-dated entry must not move the window; review 5797).
        var asOf = today ?? DateTime.Today;
        var thisQuarter = asOf.Year * 4 + (asOf.Month - 1) / 3;
        var last = Math.Min(quarterly.Max(Qi), thisQuarter);
        static string Name(int q) => $"Q{q % 4 + 1} {q / 4}";
        var recentSpan = $"{Name(last - QuartersPerHalf + 1)} to {Name(last)}" + (last == thisQuarter ? ", the last one so far" : "");
        var earlierSpan = $"{Name(last - 2 * QuartersPerHalf + 1)} to {Name(last - QuartersPerHalf)}";

        Dictionary<string, double?> VsTypical(Func<QuarterlyEmployeeHours, bool> slice)
        {
            var raw = graded.ToDictionary(r => r.EmployeeId,
                r => mine.TryGetValue(r.EmployeeId, out var l) ? BillablePct(l.Where(slice)) : null, StringComparer.OrdinalIgnoreCase);
            var typical = graded.GroupBy(r => r.GradeRole).ToDictionary(g => g.Key,
                g => PerformanceScoring.Median(g.Where(r => raw[r.EmployeeId].HasValue).Select(r => raw[r.EmployeeId]!.Value).ToList()));
            return graded.ToDictionary(r => r.EmployeeId,
                r => raw[r.EmployeeId] is double v && typical[r.GradeRole] > 0 ? v / typical[r.GradeRole] * 100 : (double?)null,
                StringComparer.OrdinalIgnoreCase);
        }

        var recent = VsTypical(q => Qi(q) > last - QuartersPerHalf && Qi(q) <= last);
        var earlier = VsTypical(q => Qi(q) <= last - QuartersPerHalf && Qi(q) > last - 2 * QuartersPerHalf);
        var odd = VsTypical(q => Qi(q) > last - 2 * QuartersPerHalf && Qi(q) <= last && Qi(q) % 2 == 1);
        var even = VsTypical(q => Qi(q) > last - 2 * QuartersPerHalf && Qi(q) <= last && Qi(q) % 2 == 0);
        var gaps = graded.Where(r => odd[r.EmployeeId].HasValue && even[r.EmployeeId].HasValue)
            .Select(r => Math.Abs(odd[r.EmployeeId]!.Value - even[r.EmployeeId]!.Value)).OrderBy(x => x).ToList();
        if (gaps.Count < 5)
        {
            foreach (var r in graded) r.NoTrendReason = "too few people with two years of hours to tell a change from the normal wobble";
            return null;
        }
        var band = gaps[(int)Math.Floor(NoisePercentile * (gaps.Count - 1))];

        foreach (var r in graded)
        {
            if (recent[r.EmployeeId] is not double now || earlier[r.EmployeeId] is not double before) continue;
            r.BillableRecentVsTypical = now;
            r.BillableEarlierVsTypical = before;
            r.TrendBand = band;
            r.TrendRecentSpan = recentSpan;
            r.TrendEarlierSpan = earlierSpan;
            var change = now - before;
            r.BillableTrend = Math.Abs(change) <= band ? Steady : change > 0 ? Improving : Slipping;
        }
        return band;
    }
}
