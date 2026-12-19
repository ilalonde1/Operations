#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Kor.Operations.PMTools;
using Xunit;
using Xunit.Abstractions;

namespace Kor.Operations.App.Tests.PMTools;

/// <summary>
/// Board row 10364 (X32). With KOR_FINANCIALS_RENDER_LIVE=1 this reads LIVE Deltek, read-only, through the
/// Historical screen's own loader (HistoricalAnalyticsService: the project rows and the per-employee hours) and the
/// Employee Summary's own builder (EmployeePerformanceService.Build, the app's excluded IDs), and prints the summary
/// sorted by score, as Employee Summary shows it, with each person's Deltek IDs, hire date and hours. It asserts
/// that every person holds at most one summary row, and that a folded person's row carries more than one ID.
/// Without the variable it does nothing (no Deltek on a build machine).
///
/// WHAT IT COVERS: the loader's SQL and the fold run end to end against the real catalog; the rows a person sees.
/// WHAT IT DOES NOT: the screen's filters (it uses every project row, as the "All" filters do; a filter that hides
/// projects changes the numbers), the quarterly trend (that reads the app database), the layout. A same-class
/// fault it would NOT catch: one person whose name is spelled differently on two IDs (two rows, by the rule's design).
/// </summary>
[Trait("Speed", "Slow")]
public sealed class HistoricalEmployeeSummaryLiveTests
{
    private readonly ITestOutputHelper _out;
    public HistoricalEmployeeSummaryLiveTests(ITestOutputHelper output) => _out = output;

    [Fact]
    public async System.Threading.Tasks.Task LiveEmployeeSummaryHasOneRowPerPerson()
    {
        if (Environment.GetEnvironmentVariable("KOR_FINANCIALS_RENDER_LIVE") != "1") return;

        using var sp = InspectionsWindowRenderTests.BuiltAppServices();
        var odbc = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<Kor.Operations.App.Options.DeltekOdbcOptions>(sp);
        var fin = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetService<Kor.Operations.App.Options.FinancialsOptions>(sp);
        var (rows, _, hours, _, _) = await new HistoricalAnalyticsService(odbc, fin).LoadAsync(CancellationToken.None);

        var excluded = (System.Configuration.ConfigurationManager.AppSettings["EmployeeSummaryExcludedIds"] ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var summary = EmployeePerformanceService.Build(rows, hours, excluded);

        var folded = hours.Where(h => !h.EmployeeId.Equals(h.SourceEmployeeId, StringComparison.OrdinalIgnoreCase))
            .GroupBy(h => (h.SourceEmployeeId, h.EmployeeId))
            .Select(g => $"{g.Key.SourceEmployeeId} -> {g.Key.EmployeeId}: {g.Sum(h => h.TotalHrs):N1} h on {g.Count()} projects")
            .ToList();
        _out.WriteLine($"LIVE {rows.Count} project rows, {hours.Count} employee-project rows, {summary.Count} summary rows; folded IDs:");
        foreach (var f in folded) _out.WriteLine("  " + f);

        var rank = 0;
        foreach (var r in summary.OrderBy(r => r.GradeRole).ThenByDescending(r => r.ProductivityScore).ThenByDescending(r => r.AttributedFee))
            _out.WriteLine($"#{++rank,2} {r.EmployeeName,-24} {r.GradeRole,-11} ({r.RoleGroupSize,2}) score {r.ProductivityScore,3:N0} {r.ProductivityGrade,-3} " +
                           $"bill% {r.BillablePct,4:P0} (vs typ {r.BillableRateScore,3:N0}) value {r.ValueIndex,4:0.00} raw {r.RawValueIndex,4:0.00} (vs typ {r.EfficiencyScore,3:N0}) leave {r.LeaveHrs,4:N0} {r.NoGradeReason} " +
                           $"prod24 {r.TotalEngHrs + r.TotalDraftHrs,7:N0} career {r.CareerProductionHrs,7:N0} @ ${r.CareerFeePerHr,4:N0} projects {r.ProjectCount}");

        Assert.Equal(summary.Count, summary.Select(r => r.EmployeeName.Trim().ToUpperInvariant()).Distinct().Count());
        var foldedInto = hours.Where(h => !h.EmployeeId.Equals(h.SourceEmployeeId, StringComparison.OrdinalIgnoreCase))
            .Select(h => h.EmployeeId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.All(summary.Where(r => foldedInto.Contains(r.EmployeeId)),
            r => Assert.True(r.DeltekIds.Count > 1, $"{r.EmployeeName} has folded hours but one ID"));
    }

    /// <summary>
    /// Ian, 18 Dec: "make the grading more accurate ... rock solid empirical evidence". Read-only evidence of what
    /// drives each person's grade today, printed per person and firm-wide: the share of their production hours on
    /// ACTIVE projects (full contract fee over hours so far), their fee/hr on all projects vs closed projects only vs
    /// fee BILLED so far, and the hour-weighted open year of their projects; firm-wide, the median closed-project
    /// fee/hr by open year, and the rank correlation of the grade with each. It asserts nothing about the numbers.
    /// </summary>
    [Fact]
    public async System.Threading.Tasks.Task LiveGradingEvidence()
    {
        if (Environment.GetEnvironmentVariable("KOR_FINANCIALS_RENDER_LIVE") != "1") return;

        using var sp = InspectionsWindowRenderTests.BuiltAppServices();
        var odbc = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<Kor.Operations.App.Options.DeltekOdbcOptions>(sp);
        var fin = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetService<Kor.Operations.App.Options.FinancialsOptions>(sp);
        var (rows, _, hours, _, _) = await new HistoricalAnalyticsService(odbc, fin).LoadAsync(CancellationToken.None);
        var excluded = (System.Configuration.ConfigurationManager.AppSettings["EmployeeSummaryExcludedIds"] ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var summary = EmployeePerformanceService.Build(rows, hours, excluded);
        var proj = rows.GroupBy(r => r.Wbs1, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        static bool Active(HistoricalProjectRow p) => (p.Status ?? "").Trim().Equals("A", StringComparison.OrdinalIgnoreCase);

        _out.WriteLine($"EVIDENCE excluded={string.Join(",", excluded)}; {summary.Count} people graded; {rows.Count} projects ({rows.Count(Active)} active)");
        _out.WriteLine("name                     score  fee/hr  closed$/hr billed$/hr  active%  meanYr  prodHrs  bill%  eff  health");
        var stats = new List<(double Score, double ActiveShare, double MeanYear, double FeePerHr, double ClosedFph)>();
        foreach (var r in summary.OrderByDescending(r => r.ProductivityScore))
        {
            var mine = hours.Where(h => h.EmployeeId.Equals(r.EmployeeId, StringComparison.OrdinalIgnoreCase) && proj.ContainsKey(h.Wbs1))
                .Select(h => (H: h.EngHrs + h.DraftHrs, P: proj[h.Wbs1])).Where(x => x.H > 0 && x.P.TotalEngDraft > 0).ToList();
            var prod = mine.Sum(x => x.H);
            if (prod <= 0) { _out.WriteLine($"{r.EmployeeName,-24} no production hours"); continue; }
            var activeShare = mine.Where(x => Active(x.P)).Sum(x => x.H) / prod;
            var closed = mine.Where(x => !Active(x.P)).ToList();
            var closedFph = closed.Sum(x => x.H) > 0 ? closed.Sum(x => x.P.TotalFee * x.H / x.P.TotalEngDraft) / closed.Sum(x => x.H) : 0;
            var billedFph = mine.Sum(x => x.P.FeeBilled * x.H / x.P.TotalEngDraft) / prod;
            var dated = mine.Where(x => x.P.OpenDate.HasValue).ToList();
            var meanYear = dated.Sum(x => x.H) > 0 ? dated.Sum(x => x.P.OpenDate!.Value.Year * x.H) / dated.Sum(x => x.H) : 0;
            stats.Add((r.ProductivityScore, activeShare, meanYear, r.FeePerHr, closedFph));
            _out.WriteLine($"{r.EmployeeName,-24} {r.ProductivityScore,4:N0}  {r.FeePerHr,7:N0}  {closedFph,9:N0}  {billedFph,9:N0}  {activeShare,6:P0}  {meanYear,6:N1}  {prod,7:N0}  {r.BillableRateScore,4:N0}  {r.EfficiencyScore,3:N0}  {r.ProjectHealthScore,5:N0}");
        }

        _out.WriteLine("FIRM closed projects with 50+ production hours: median fee/hr by open year (n)");
        foreach (var y in rows.Where(p => !Active(p) && p.OpenDate.HasValue && p.TotalEngDraft >= 50 && p.TotalFee > 0)
                     .GroupBy(p => p.OpenDate!.Value.Year).OrderBy(g => g.Key))
            _out.WriteLine($"  {y.Key}: ${PerformanceScoring.Median(y.Select(p => p.TotalFee / p.TotalEngDraft).ToList()),5:N0} ({y.Count()})");
        _out.WriteLine("FIRM active projects with 50+ production hours: median fee/hr " +
                       $"${PerformanceScoring.Median(rows.Where(p => Active(p) && p.TotalEngDraft >= 50 && p.TotalFee > 0).Select(p => p.TotalFee / p.TotalEngDraft).ToList()):N0}, " +
                       $"median billed/hr ${PerformanceScoring.Median(rows.Where(p => Active(p) && p.TotalEngDraft >= 50 && p.TotalFee > 0).Select(p => p.FeeBilled / p.TotalEngDraft).ToList()):N0}");

        _out.WriteLine($"SPEARMAN over {stats.Count} people: score~active% {Spearman(stats.Select(s => s.Score), stats.Select(s => s.ActiveShare)):N2}; " +
                       $"score~meanYear {Spearman(stats.Select(s => s.Score), stats.Select(s => s.MeanYear)):N2}; " +
                       $"fee/hr~meanYear {Spearman(stats.Select(s => s.FeePerHr), stats.Select(s => s.MeanYear)):N2}; " +
                       $"fee/hr~closed fee/hr {Spearman(stats.Select(s => s.FeePerHr), stats.Select(s => s.ClosedFph)):N2}");
    }

    /// <summary>
    /// Row 10365: split-half reliability of each grade component. Each person's quarterly hours (tkDetail by year and
    /// quarter, folded per person) are split into odd and even quarters; each component is computed on each half and
    /// the two halves are rank-correlated across the people graded. A component that ranks people differently on two
    /// halves of their own work measures the work's luck, not the person. Read-only; asserts nothing.
    /// </summary>
    [Fact]
    public async System.Threading.Tasks.Task LiveSplitHalfReliability()
    {
        if (Environment.GetEnvironmentVariable("KOR_FINANCIALS_RENDER_LIVE") != "1") return;

        using var sp = InspectionsWindowRenderTests.BuiltAppServices();
        var odbc = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<Kor.Operations.App.Options.DeltekOdbcOptions>(sp);
        var fin = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetService<Kor.Operations.App.Options.FinancialsOptions>(sp);
        var svc = new HistoricalAnalyticsService(odbc, fin);
        var (rows, _, hours, _, _) = await svc.LoadAsync(CancellationToken.None);
        var quarterly = svc.LoadQuarterlyEmployeeHoursSync(CancellationToken.None);
        var excluded = (System.Configuration.ConfigurationManager.AppSettings["EmployeeSummaryExcludedIds"] ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        // The same people the summary grades, with their folded IDs.
        var people = EmployeePerformanceService.Build(rows, hours, excluded)
            .Where(r => r.TotalEngHrs + r.TotalDraftHrs >= 500).ToList();
        var idToPerson = people.SelectMany(p => p.DeltekIds.Select(id => (id, p.EmployeeId)))
            .ToDictionary(x => x.id, x => x.EmployeeId, StringComparer.OrdinalIgnoreCase);
        var proj = rows.GroupBy(r => r.Wbs1, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var medianBilledByType = rows.Where(p => p.TotalEngDraft >= 50 && p.FeeBilled > 0)
            .GroupBy(p => string.IsNullOrWhiteSpace(p.ConstructionType) ? "(none)" : p.ConstructionType.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => PerformanceScoring.Median(g.Select(p => p.FeeBilled / p.TotalEngDraft).ToList()), StringComparer.OrdinalIgnoreCase);

        var comps = new Dictionary<string, Func<List<QuarterlyEmployeeHours>, double?>>
        {
            ["billable % (own time)"] = q => q.Sum(h => h.TotalHrs) > 100 ? q.Sum(h => h.BillableHrs) / q.Sum(h => h.TotalHrs) : null,
            ["contract fee/hr (today's 40%)"] = q => Share(q, p => p.TotalFee),
            ["billed fee/hr"] = q => Share(q, p => p.FeeBilled),
            ["billed fee/hr vs same-type median"] = q => Share(q, p =>
                medianBilledByType.TryGetValue(string.IsNullOrWhiteSpace(p.ConstructionType) ? "(none)" : p.ConstructionType.Trim(), out var m) && m > 0
                    ? p.FeeBilled / m : 0, perHourIndex: true),
            ["project health (today's 30%)"] = q =>
            {
                var on = q.Where(h => proj.ContainsKey(h.Wbs1) && h.EngHrs + h.DraftHrs > 0).ToList();
                var tot = on.Sum(h => h.EngHrs + h.DraftHrs);
                if (tot < 100) return null;
                return on.Where(h => proj[h.Wbs1].EstEngBudget <= 0 || proj[h.Wbs1].EngHrs <= proj[h.Wbs1].EstEngBudget * Kor.Operations.Financials.AnalyticsThresholds.OverBudgetFactor)
                         .Sum(h => h.EngHrs + h.DraftHrs) / tot;
            },
        };

        double? Share(List<QuarterlyEmployeeHours> q, Func<HistoricalProjectRow, double> value, bool perHourIndex = false)
        {
            var on = q.Where(h => proj.TryGetValue(h.Wbs1, out var p) && p.TotalEngDraft > 0 && h.EngHrs + h.DraftHrs > 0).ToList();
            var tot = on.Sum(h => h.EngHrs + h.DraftHrs);
            if (tot < 100) return null;
            // fee share = value x (my hours / project hours); per hour = / my hours. For the index, value is already
            // billed fee / (type median $/hr), so value / project hours is the project's $/hr as a multiple of its type.
            return on.Sum(h => value(proj[h.Wbs1]) * (h.EngHrs + h.DraftHrs) / proj[h.Wbs1].TotalEngDraft) / tot;
        }

        var byPerson = quarterly.Where(h => idToPerson.ContainsKey(h.EmployeeId))
            .GroupBy(h => idToPerson[h.EmployeeId], StringComparer.OrdinalIgnoreCase).ToList();
        _out.WriteLine($"SPLIT-HALF over {byPerson.Count} people with 500+ production hours; quarters {quarterly.Min(h => h.Year)}-{quarterly.Max(h => h.Year)}; odd vs even quarter index");
        foreach (var (name, f) in comps)
        {
            var pairs = byPerson.Select(g =>
            {
                var odd = g.Where(h => ((h.Year * 4 + h.Quarter) % 2) == 1).ToList();
                var even = g.Where(h => ((h.Year * 4 + h.Quarter) % 2) == 0).ToList();
                return (A: f(odd), B: f(even));
            }).Where(p => p.A.HasValue && p.B.HasValue).ToList();
            _out.WriteLine($"  {name,-38} rho {Spearman(pairs.Select(p => p.A!.Value), pairs.Select(p => p.B!.Value)),5:N2}  (n {pairs.Count})");
        }
        // Split by PROJECT (stable hash of WBS1): the two halves are different work, so a project-level figure cannot
        // agree with itself just because the same projects sit in both halves (they do in the quarter split).
        static int Half(string wbs1) { unchecked { var h = 17; foreach (var c in wbs1.Trim().ToUpperInvariant()) h = h * 31 + c; return h & 1; } }
        _out.WriteLine("SPLIT-HALF BY PROJECT (different work in each half):");
        foreach (var (name, f) in comps)
        {
            var pairs = byPerson.Select(g => (A: f(g.Where(h => Half(h.Wbs1) == 0).ToList()), B: f(g.Where(h => Half(h.Wbs1) == 1).ToList())))
                .Where(p => p.A.HasValue && p.B.HasValue).ToList();
            _out.WriteLine($"  {name,-38} rho {Spearman(pairs.Select(p => p.A!.Value), pairs.Select(p => p.B!.Value)),5:N2}  (n {pairs.Count})");
        }
        // Recent vs older: the same component on the last 8 quarters vs everything before.
        var cut = quarterly.Max(h => h.Year * 4 + h.Quarter) - 8;
        _out.WriteLine($"RECENT (last 8 quarters) vs EARLIER, same people:");
        foreach (var (name, f) in comps)
        {
            var pairs = byPerson.Select(g => (A: f(g.Where(h => h.Year * 4 + h.Quarter > cut).ToList()), B: f(g.Where(h => h.Year * 4 + h.Quarter <= cut).ToList())))
                .Where(p => p.A.HasValue && p.B.HasValue).ToList();
            _out.WriteLine($"  {name,-38} rho {Spearman(pairs.Select(p => p.A!.Value), pairs.Select(p => p.B!.Value)),5:N2}  (n {pairs.Count})");
        }
    }

    /// <summary>
    /// Row 10365: one person's grade, line by line (KOR_GRADE_PERSON = part of the name). Every project with their
    /// production hours in the review period: their hours, the project's production hours, contract fee, posted
    /// billed, unposted billed, % billed and status; and where their non-production time went. Read-only.
    /// </summary>
    [Fact]
    public async System.Threading.Tasks.Task LivePersonBreakdown()
    {
        var who = Environment.GetEnvironmentVariable("KOR_GRADE_PERSON");
        if (Environment.GetEnvironmentVariable("KOR_FINANCIALS_RENDER_LIVE") != "1" || string.IsNullOrWhiteSpace(who)) return;

        using var sp = InspectionsWindowRenderTests.BuiltAppServices();
        var odbc = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<Kor.Operations.App.Options.DeltekOdbcOptions>(sp);
        var fin = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetService<Kor.Operations.App.Options.FinancialsOptions>(sp);
        var (rows, _, hours, _, _) = await new HistoricalAnalyticsService(odbc, fin).LoadAsync(CancellationToken.None);
        var proj = rows.GroupBy(r => r.Wbs1, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var mine = hours.Where(h => h.EmployeeName.Contains(who, StringComparison.OrdinalIgnoreCase)).ToList();
        _out.WriteLine($"PERSON {who}: {mine.Select(h => h.EmployeeName).Distinct().FirstOrDefault()} ids {string.Join("+", mine.Select(h => h.SourceEmployeeId).Distinct())}; " +
                       $"period hours all {mine.Sum(h => h.RecentTotalHrs):N1}, billable {mine.Sum(h => h.RecentBillableHrs):N1}, production {mine.Sum(h => h.RecentEngHrs + h.RecentDraftHrs):N1}");
        _out.WriteLine("wbs1       st  myHrs  projProd   contract     posted   unposted  %billed  posted$/hr  incl.unposted$/hr  name");
        foreach (var h in mine.Where(h => h.RecentEngHrs + h.RecentDraftHrs > 0 && proj.ContainsKey(h.Wbs1)).OrderByDescending(h => h.RecentEngHrs + h.RecentDraftHrs))
        {
            var p = proj[h.Wbs1];
            var my = h.RecentEngHrs + h.RecentDraftHrs;
            _out.WriteLine($"{p.Wbs1,-10} {p.Status,-2} {my,6:N0} {p.TotalEngDraft,9:N0} {p.TotalFee,10:N0} {p.FeeBilled,10:N0} {p.UnpostedFeeBilled,10:N0} {p.PercentBilledWithUnposted,7:P0} " +
                           $"{(p.TotalEngDraft > 0 ? p.FeeBilled / p.TotalEngDraft : 0),10:N0} {(p.TotalEngDraft > 0 ? p.FeeBilledWithUnposted / p.TotalEngDraft : 0),17:N0}  {p.Name}");
        }
        _out.WriteLine("NON-PRODUCTION hours in the period by project number (top 15):");
        foreach (var h in mine.Where(h => h.RecentTotalHrs - (h.RecentEngHrs + h.RecentDraftHrs) > 0)
                     .OrderByDescending(h => h.RecentTotalHrs - h.RecentEngHrs - h.RecentDraftHrs).Take(15))
            _out.WriteLine($"  {h.Wbs1,-10} total {h.RecentTotalHrs,7:N1} prod {h.RecentEngHrs + h.RecentDraftHrs,7:N1} billable {h.RecentBillableHrs,7:N1}  {(proj.TryGetValue(h.Wbs1, out var q) ? q.Name : "(not a project row)")}");
    }

    private static double Spearman(IEnumerable<double> a, IEnumerable<double> b)
    {
        static double[] Ranks(double[] v)
        {
            var order = v.Select((x, i) => (x, i)).OrderBy(t => t.x).ToArray();
            var r = new double[v.Length];
            for (var k = 0; k < order.Length;)
            {
                var j = k;
                while (j + 1 < order.Length && order[j + 1].x == order[k].x) j++;
                for (var m = k; m <= j; m++) r[order[m].i] = (k + j) / 2.0 + 1;
                k = j + 1;
            }
            return r;
        }
        var ra = Ranks(a.ToArray()); var rb = Ranks(b.ToArray());
        var n = ra.Length; if (n < 3) return 0;
        double ma = ra.Average(), mb = rb.Average();
        var cov = ra.Zip(rb, (x, y) => (x - ma) * (y - mb)).Sum();
        var den = Math.Sqrt(ra.Sum(x => (x - ma) * (x - ma)) * rb.Sum(y => (y - mb) * (y - mb)));
        return den > 0 ? cov / den : 0;
    }
}
