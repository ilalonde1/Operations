#nullable enable
using Kor.Operations.Financials;
using Kor.Operations.PMTools;

namespace Kor.Operations.Mcp.Smoke.Calibrators;

internal sealed class AtRiskProjectsCalibrator : CalibratorBase
{
    public AtRiskProjectsCalibrator(SmokeServices services)
        : base(services)
    {
    }

    public override async Task<CalibratedExpectation> CalibrateAsync(CancellationToken ct)
    {
        var svc = new ProjectAnalyticsService(Odbc, Financials);
        var rows = await Task.Run(() => svc.LoadProjectRowsSync(ct), ct).ConfigureAwait(false);
        // A7: the Overview's jobs and rule (DeliveryGapRule), not every job over 1.35 x its engineering budget.
        var atRiskCount = DeliveryGapRule.AtRiskOrCritical(rows).Count(x => x.Level == DeliveryGapRule.AtRisk);

        return new CalibratedExpectation(
            "At-risk project count",
            [new ExpectedToolCall("get_at_risk_projects", [])],
            [new ExpectedAnswerValue("at-risk project count", atRiskCount)]);
    }
}
