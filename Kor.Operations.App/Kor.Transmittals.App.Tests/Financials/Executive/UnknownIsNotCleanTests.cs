#nullable enable
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Kor.Operations.App.Tests.Financials.ClassChecks;
using AppFin = Kor.Operations.Financials;
using Xunit;

namespace Kor.Operations.Tests.Financials.Executive;

/// <summary>
/// Codex 20 Dec D12 (Executive half) and D91 (wording): a lookup or check that could not run is shown as UNKNOWN on the
/// Executive Summary - never as a clean result (nothing in collections, no schema drift) and never as drift. Compares:
/// the three outcomes of the collections-case lookup (missing / null / throwing provider = unknown with why; an empty
/// set = known) and the AR Outstanding tile's texts; the schema banner's text for the validator's "(schema check could
/// not run" entry and for missing columns. Does NOT compare: the XAML binding of these texts; GetExecutiveSummaryAsync
/// passing the reason on (read in code: one `with` after the loader); the loader's own catch around ValidateAsync (it
/// opens its own connection; read in code). Same-class fault it would miss: another tile that uses the collections split
/// (only the AR Outstanding tile does, read in ExecutiveSummaryService on 21 Dec); another screen that shows
/// SchemaDriftMessages (MorningBrief's own text is not checked here).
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

    [Fact]
    public void D91_ASchemaCheckThatCouldNotRun_IsUnknown_NotDrift()
    {
        var vm = VmWithSchemaMessages(new[] { AppFin.DeltekSchemaValidator.CheckFailedPrefix + ": OdbcException: timeout)" });

        Assert.DoesNotContain("drift", vm.SchemaDriftBanner, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("could not run", vm.SchemaDriftBanner, StringComparison.Ordinal);
        Assert.Contains("unknown", vm.SchemaDriftBanner, StringComparison.Ordinal);
        Assert.Contains("OdbcException: timeout", vm.SchemaDriftBanner, StringComparison.Ordinal);
    }

    [Fact]
    public void D91_MissingColumns_AreStillDrift()
    {
        var vm = VmWithSchemaMessages(new[] { "AR.InvBalanceSourceCurrency" });

        Assert.Contains("drift", vm.SchemaDriftBanner, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("AR.InvBalanceSourceCurrency", vm.SchemaDriftBanner, StringComparison.Ordinal);
        Assert.DoesNotContain("unknown", vm.SchemaDriftBanner, StringComparison.Ordinal);
    }

    private static AppFin.ExecutiveSummaryViewModel VmWithSchemaMessages(IReadOnlyList<string> messages)
    {
        var service = (AppFin.ExecutiveSummaryService)RuntimeHelpers.GetUninitializedObject(typeof(AppFin.ExecutiveSummaryService));
        var vm = new AppFin.ExecutiveSummaryViewModel(service);
        var result = new AppFin.ExecutiveSummaryResult(
            GeneratedAt: new DateTimeOffset(2026, 12, 21, 9, 0, 0, TimeSpan.Zero),
            Kpis: new List<AppFin.ExecutiveKpi>(),
            Trends: new List<AppFin.ExecutiveTrend>(),
            Alerts: new List<AppFin.ExecutiveAlert>(),
            SchemaDriftMessages: messages);
        typeof(AppFin.ExecutiveSummaryViewModel)
            .GetMethod("Apply", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(vm, new object[] { result });
        return vm;
    }
}
