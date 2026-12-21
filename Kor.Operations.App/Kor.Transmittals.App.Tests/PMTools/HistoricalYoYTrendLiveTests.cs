#nullable enable
using System;
using System.Linq;
using System.Threading;
using Kor.Operations.PMTools;
using Xunit;
using Xunit.Abstractions;

namespace Kor.Operations.App.Tests.PMTools;

/// <summary>
/// Ian 20 Dec: the YoY Trend view shows $729/hr for 2026 against $270-330 for other years - why? Read-only, with
/// KOR_FINANCIALS_RENDER_LIVE=1: the Historical loader's project rows under the screen's default Data filter (hours and a
/// fee), grouped by open year as YearTrendService does, with the $/hr as built (contract fee / production hours to date)
/// beside: billed $/hr (fee billed / hours), the same for closed jobs only, the share of fee billed, the active share; then
/// the latest year's biggest jobs by unbilled fee. Asserts only that the $/hr printed equals YearTrendService's.
/// DOES NOT COVER: the other Data filters, the window's binding. Without the variable it does nothing.
/// </summary>
[Trait("Speed", "Slow")]
public sealed class HistoricalYoYTrendLiveTests
{
    private readonly ITestOutputHelper _out;
    public HistoricalYoYTrendLiveTests(ITestOutputHelper output) => _out = output;

    [Fact]
    public async System.Threading.Tasks.Task LiveYoYFeePerHour()
    {
        if (Environment.GetEnvironmentVariable("KOR_FINANCIALS_RENDER_LIVE") != "1") return;

        using var sp = InspectionsWindowRenderTests.BuiltAppServices();
        var odbc = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<Kor.Operations.App.Options.DeltekOdbcOptions>(sp);
        var fin = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetService<Kor.Operations.App.Options.FinancialsOptions>(sp);
        var (all, util, _, _, _) = await new HistoricalAnalyticsService(odbc, fin).LoadAsync(CancellationToken.None);
        var rows = all.Where(r => r.TotalEngDraft > 0 && r.TotalFee > 0).ToList();   // the screen's default Data filter
        var trend = YearTrendService.Build(rows, util).ToDictionary(t => t.Year);
        static bool Active(HistoricalProjectRow r) => ProjectStatus.IsActive(r.Status);   // the screen's own rule (review 5786)

        _out.WriteLine($"LIVE {all.Count} rows, {rows.Count} with hours and a fee. Run {DateTime.Now:yyyy-MM-dd HH:mm}.");
        // D97 (Codex 20 Dec): the $/hr assert runs once per year, so no years at all used to pass.
        LiveReport.RequireSample("open years since 2015 with jobs that have hours and a fee",
            rows.Where(r => r.OpenYear >= 2015).Select(r => r.OpenYear).Distinct().Count(), 2);
        _out.WriteLine("year  jobs active   fee($k)   hrs   $/hr-asbuilt  billed%  billed$/hr  closed-jobs $/hr (n)  active-jobs $/hr (n)");
        foreach (var g in rows.Where(r => r.OpenYear >= 2015).GroupBy(r => r.OpenYear!.Value).OrderBy(g => g.Key))
        {
            var fee = g.Sum(r => r.TotalFee); var hrs = g.Sum(r => r.TotalEngDraft); var billed = g.Sum(r => r.FeeBilled);
            var closed = g.Where(r => !Active(r)).ToList(); var act = g.Where(Active).ToList();
            double Rate(System.Collections.Generic.List<HistoricalProjectRow> s) { var h = s.Sum(r => r.TotalEngDraft); return h > 0 ? s.Sum(r => r.TotalFee) / h : 0; }
            Assert.Equal(trend[g.Key].AvgFeePerHr, fee / hrs, 6);
            _out.WriteLine($"{g.Key}  {g.Count(),4} {act.Count,6} {fee / 1000,9:N0} {hrs,6:N0}  {fee / hrs,12:N0}  {billed / fee,7:P0}  {billed / hrs,10:N0}  {Rate(closed),14:N0} ({closed.Count,3})  {Rate(act),14:N0} ({act.Count,3})" +
                           $"  active-fee {act.Sum(r => r.TotalFee) / fee,4:P0}  status " +
                           string.Join(" ", g.GroupBy(r => (r.Status ?? "").Trim()).OrderBy(s => s.Key).Select(s => $"{s.Key}:{s.Count()}/${s.Sum(r => r.TotalFee) / 1000:N0}k")));
        }

        var latest = rows.Where(r => r.OpenYear.HasValue).Max(r => r.OpenYear!.Value);
        var y = rows.Where(r => r.OpenYear == latest).ToList();
        _out.WriteLine($"\n{latest}: biggest 15 jobs by unbilled fee (fee - billed):");
        foreach (var r in y.OrderByDescending(r => r.TotalFee - r.FeeBilled).Take(15))
            _out.WriteLine($"  {r.Wbs1,-12} {Trunc(r.Name, 34),-34} {r.Status,-2} fee {r.TotalFee,10:N0} billed {r.PercentBilled,5:P0} hrs {r.TotalEngDraft,6:N0} $/hr {r.FeePerHr,7:N0}");

        // Which jobs carry the excess: fee above what the job's hours would earn at $300/hr (the other years' level).
        foreach (var yr in new[] { latest - 1, latest })
        {
            var s = rows.Where(r => r.OpenYear == yr).ToList();
            var excess = s.Sum(r => Math.Max(0, r.TotalFee - 300 * r.TotalEngDraft));
            _out.WriteLine($"\n{yr}: fee above $300/hr x hours = {excess:N0} of {s.Sum(r => r.TotalFee):N0}; top 12 jobs by that excess:");
            foreach (var r in s.OrderByDescending(r => r.TotalFee - 300 * r.TotalEngDraft).Take(12))
                _out.WriteLine($"  {r.Wbs1,-12} {Trunc(r.Name, 30),-30} {r.Status,-2} {r.ProjectCategory,-14} fee {r.TotalFee,10:N0} (lump {r.Fee,10:N0} hourly {r.HourlyRevenue,9:N0}) billed {r.PercentBilled,5:P0} sub {r.SubCost,9:N0} eng+draft {r.TotalEngDraft,5:N0} all-hrs {r.TotalAllHrs,6:N0} $/hr {r.FeePerHr,7:N0}");
        }
        var hrsAll = y.Sum(r => r.TotalEngDraft);
        foreach (var cut in new[] { 0.25, 0.5, 0.9 })
        {
            var s = y.Where(r => r.PercentBilled >= cut).ToList(); var h = s.Sum(r => r.TotalEngDraft);
            _out.WriteLine($"  {latest} jobs billed >= {cut:P0}: {s.Count} of {y.Count}, $/hr {(h > 0 ? s.Sum(r => r.TotalFee) / h : 0):N0}");
        }
        _out.WriteLine($"  {latest} share of fee on jobs over $1M: {y.Where(r => r.TotalFee > 1_000_000).Sum(r => r.TotalFee) / y.Sum(r => r.TotalFee):P0}; hours {hrsAll:N0}");
    }

    private static string Trunc(string s, int n) => s.Length <= n ? s : s[..(n - 1)] + "…";
}
