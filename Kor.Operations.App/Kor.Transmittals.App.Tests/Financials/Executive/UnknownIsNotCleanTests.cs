#nullable enable
using System.Collections.Generic;
using Kor.Operations.App.Tests.Financials.ClassChecks;
using AppFin = Kor.Operations.Financials;
using Xunit;

namespace Kor.Operations.Tests.Financials.Executive;

/// <summary>
/// Codex 20 Dec D12 (Executive half): a lookup that could not run is shown as UNKNOWN on the Executive Summary - never
/// as a clean result (nothing in collections). Compares: the three outcomes of the collections-case lookup (missing /
/// null / throwing provider = unknown with why; an empty set = known) and the AR Outstanding tile's texts for each.
/// Does NOT compare: the XAML binding of the tile texts; GetExecutiveSummaryAsync passing the reason on (read in code: one
/// `with` after the loader). Same-class fault it would miss: another tile that uses the collections split (only the AR
/// Outstanding tile does, read in ExecutiveSummaryService on 21 Dec).
/// </summary>
public sealed class UnknownIsNotCleanTests
{
    [Fact]
    public void D12_AFailedCollectionsLookup_IsUnknownOnTheArTile_NotZeroInCollections()
    {
        var deltek = FailedReadExecutiveSummaryClassTests.With(SyntheticDeltekData.Default(),
            new Dictionary<string, object?> { ["CollectionsSplitUnknownReason"] = "the collections cases could not be read" });
        var kpi = ExecutiveSummaryTestSupport.Kpi(ExecutiveSummaryTestSupport.Build(deltek: deltek), "AR Outstanding");

        Assert.Contains("unknown: the collections cases could not be read", kpi.SubText, StringComparison.Ordinal);
        Assert.Contains("unknown", kpi.InlineSubText, StringComparison.Ordinal);
    }

    [Fact]
    public void D12_NoActiveCases_IsAKnownZero_NoUnknownNote()
    {
        var kpi = ExecutiveSummaryTestSupport.Kpi(ExecutiveSummaryTestSupport.Build(deltek: SyntheticDeltekData.Default()), "AR Outstanding");

        Assert.DoesNotContain("unknown", kpi.SubText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("unknown", kpi.InlineSubText ?? "", StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task D12_TheLookup_FailedOrMissingIsUnknown_EmptyIsKnown()
    {
        var missing = await AppFin.ExecutiveSummaryService.ActiveCaseInvoicesAsync(null, CancellationToken.None);
        var returnsNull = await AppFin.ExecutiveSummaryService.ActiveCaseInvoicesAsync(_ => Task.FromResult<IReadOnlySet<(string, string)>?>(null), CancellationToken.None);
        var throws = await AppFin.ExecutiveSummaryService.ActiveCaseInvoicesAsync(_ => throw new System.Net.Http.HttpRequestException("down"), CancellationToken.None);
        var empty = await AppFin.ExecutiveSummaryService.ActiveCaseInvoicesAsync(
            _ => Task.FromResult<IReadOnlySet<(string, string)>?>(new HashSet<(string, string)>()), CancellationToken.None);

        Assert.Equal((null, "the collections cases are not configured on this machine"), (missing.Set, missing.UnknownReason));
        Assert.Equal((null, "the collections cases are not configured on this machine"), (returnsNull.Set, returnsNull.UnknownReason));
        Assert.Equal((null, "the collections cases could not be read"), (throws.Set, throws.UnknownReason));
        Assert.NotNull(empty.Set);
        Assert.Null(empty.UnknownReason);
    }
}
