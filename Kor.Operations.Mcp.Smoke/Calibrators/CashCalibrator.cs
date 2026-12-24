#nullable enable
using Kor.Operations.Financials;

namespace Kor.Operations.Mcp.Smoke.Calibrators;

internal sealed class CashCalibrator : CalibratorBase
{
    public CashCalibrator(SmokeServices services)
        : base(services)
    {
    }

    public override async Task<CalibratedExpectation> CalibrateAsync(CancellationToken ct)
    {
        var svc = new CashFinancialsService(Odbc, Financials);
        var result = await svc.LoadAsync(ct).ConfigureAwait(false);
        return new CalibratedExpectation(
            "Current cash position",
            [new ExpectedToolCall("get_cash_position", [])],
            result.DataLoaded ? [new ExpectedAnswerValue("combined cash", (decimal)result.CombinedCadEquivalent)] : [])   // 1-9a: no bank account is no figure, not 0
        {
            RequiredWords = result.DataLoaded ? [] : ["not"],   // the answer has to say that cash was not read
        };
    }
}
