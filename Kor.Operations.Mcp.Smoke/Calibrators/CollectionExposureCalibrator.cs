#nullable enable
using Kor.Operations.Financials;

namespace Kor.Operations.Mcp.Smoke.Calibrators;

internal sealed class CollectionExposureCalibrator : CalibratorBase
{
    public CollectionExposureCalibrator(SmokeServices services)
        : base(services)
    {
    }

    public override async Task<CalibratedExpectation> CalibrateAsync(CancellationToken ct)
    {
        var arSvc = new ArFinancialsService(Odbc, Financials);
        var billedSvc = new RecentBilledService(Odbc, Financials);
        var arTask = arSvc.LoadAsync(ct);
        var billedTask = billedSvc.LoadAsync(ct);
        await Task.WhenAll(arTask, billedTask).ConfigureAwait(false);
        // Third review, 1-14: with no recent billing, or none read, the tool gives no ratio and says why. An answer of 0 is then wrong.
        decimal? ratio = billedTask.Result.DataLoaded && billedTask.Result.Billed90 > 0.004
            ? (decimal)(arTask.Result.FirmwideOutstandingCadEquiv / billedTask.Result.Billed90)
            : null;
        // Item 8 (row 10464), after A8 (17b3c141): the tool no longer claims to match the Executive Summary tile. Its figure is FIRM-WIDE
        // (AR on every job with an open balance, active or closed, over the billing of every client job in the latest 3 closed periods),
        // which is what is computed above, and its description says the answer must always name that scope: the answer is held to it.
        return new CalibratedExpectation(
            "Collection exposure, firm-wide (closed jobs included)",
            [new ExpectedToolCall("get_collection_exposure", [])],
            ratio is { } exposure ? [new ExpectedAnswerValue("firm-wide collection exposure (not the Executive Summary tile, which counts active jobs in scope)", exposure)] : [])
        {
            RequiredWords = ratio is null ? ["firm-wide", "not"] : ["firm-wide"],   // "not known" or "not measurable", the tool's own words
        };
    }
}
