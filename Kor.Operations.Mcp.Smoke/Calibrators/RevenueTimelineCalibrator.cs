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
        var read = await Task.Run(() => svc.LoadProjectRowsAndRatesSync(ct), ct).ConfigureAwait(false);
        var rows = read.Rows;
        svc.AttachRevenueTimelines(rows, byWbs, read.Rates);   // 3-9: the months at the rates of their own rows
        var firmwide = ProjectAnalyticsService.ClientBillingByPeriod(rows);

        var mostRecent = firmwide.FirstOrDefault();
        if (firmwide.Count == 0)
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
