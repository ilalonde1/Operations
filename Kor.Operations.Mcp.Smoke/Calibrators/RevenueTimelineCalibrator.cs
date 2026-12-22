#nullable enable
using Kor.Operations.PMTools;

namespace Kor.Operations.Mcp.Smoke.Calibrators;

internal sealed class RevenueTimelineCalibrator : CalibratorBase
{
    public RevenueTimelineCalibrator(SmokeServices services)
        : base(services)
    {
    }

    public override async Task<CalibratedExpectation> CalibrateAsync(CancellationToken ct)
    {
        var svc = new ProjectAnalyticsService(Odbc, Financials);
        var byWbs = await Task.Run(() => svc.LoadRevenueTimelineSync(ct), ct).ConfigureAwait(false);

        // As the tool: client jobs, USA jobs in CAD.
        var rows = await Task.Run(() => svc.LoadProjectRowsSync(ct), ct).ConfigureAwait(false);
        svc.AttachRevenueTimelines(rows, byWbs);
        var firmwide = rows
            .SelectMany(r => r.RevenueTimeline ?? new List<PeriodRevenue>())
            .GroupBy(p => p.Period, StringComparer.Ordinal)
            .Select(g => new { Period = g.Key, Billed = g.Sum(p => p.Billed) })
            .OrderByDescending(p => p.Period, StringComparer.Ordinal)
            .ToList();

        var mostRecent = firmwide.FirstOrDefault();
        if (mostRecent == null)
        {
            return new CalibratedExpectation(
                "Revenue timeline (no data)",
                [new ExpectedToolCall("get_revenue_timeline", [])],
                []);
        }

        return new CalibratedExpectation(
            $"Most-recent-period firmwide billing ({mostRecent.Period})",
            [new ExpectedToolCall("get_revenue_timeline", [])],
            [new ExpectedAnswerValue($"{mostRecent.Period} firmwide billing", (decimal)mostRecent.Billed)]);
    }
}
