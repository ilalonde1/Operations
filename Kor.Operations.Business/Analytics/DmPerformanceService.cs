#nullable enable

namespace Kor.Operations.PMTools;

public static class DmPerformanceService
{
    /// <summary>The PM summary, grouped by drafting manager. D22 (Codex 20 Dec): it used to be a line-for-line copy of
    /// PmPerformanceService.Build; it now calls that one builder, so a fix there reaches both views.</summary>
    public static List<PmPerformanceSummaryRow> Build(IReadOnlyList<HistoricalProjectRow> visible)
        => PmPerformanceService.BuildBy(visible, r => r.DraftingManager, scoreOnDrafting: true);
}
