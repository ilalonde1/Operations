#nullable enable
using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Kor.Operations.App.Crm;
using Kor.Operations.App.Options;
using Kor.Operations.App.Views;
using Kor.Operations.Financials;
using Kor.Operations.Services;
using Xunit;

namespace Kor.Operations.App.Tests.Financials;

/// <summary>
/// Board row 10464, closing pass of 22 Dec: the Codex findings of 20 Dec whose ledger row named no test ("read in code").
/// One test per finding, each run and seen failing on the parent of the commit that fixed it (red outputs:
/// docs/fin-review-evidence/row10464-red-*.txt), so every test here uses only members that existed before the fix.
///
/// COMPARES, by running the code: D52 (typing after a pick drops the pick), D54 (Cancel is off while a save runs),
/// D102 (a count of zero is shown, an unknown count is blank).
/// COMPARES, by the TEXT of the source file only: D01, D03, D04, D09, D10 (the window half), D17, D34, D35, D42, D51, D53,
/// D54 (the window half), D67, D79, D80, D89. These are window code-behind, click handlers with message boxes, or SQL
/// sent to Deltek: nothing in the test project can drive them without a change to production code, which this pass was
/// not allowed to make.
/// DOES NOT COMPARE: what any of these windows draws, the order two real loads finish in, or any SQL run against Deltek.
/// A same-class fault a text test would NOT catch: the guard line is still there but a later edit moves the write it
/// guards above it, or adds a second write that the guard does not cover.
/// </summary>
public sealed class LedgerClosingTests
{
    private static string Src(params string[] parts)
        => File.ReadAllText(Path.Combine(XamlStaticResourceOrderTests.GetRepoRoot(), Path.Combine(parts)));

    private static string Flat(string text) => Regex.Replace(text, @"\s+", " ");

    /// <summary>The text of one method: from its signature to the next member of the class.</summary>
    private static string Body(string source, string signature)
    {
        var start = source.IndexOf(signature, StringComparison.Ordinal);
        if (start < 0) throw new Xunit.Sdk.XunitException("method not found in the source: " + signature);
        var next = Regex.Match(source[(start + signature.Length)..], @"\r?\n\s{4,8}(public|private|internal|protected) [^\n]*\(");
        return next.Success ? source.Substring(start, signature.Length + next.Index) : source[start..];
    }

    private static int Count(string text, string part) => Regex.Matches(text, Regex.Escape(part)).Count;

    // ── Overview: scope, loading, counts (fix 4325fcb5) ─────────────────────────────────────────────────────────────

    [Fact]
    public void D01_AScopeAskedForDuringALoad_IsNotDropped_AndOnlyTheNewestLoadWrites()
    {
        var load = Body(Src("Kor.Operations.App", "Financials", "FinancialsViewModel.cs"), "private async Task RefreshAsync(bool forceRefresh, CancellationToken ct, (double Eng, double Draft, double Target, bool TargetMode)? typedRates)");
        Assert.DoesNotMatch(@"if \(_isLoading\)\s*return;", load);                 // the request that was dropped
        Assert.Contains("var version = ++_requestVersion;", load, StringComparison.Ordinal);
        Assert.True(Count(load, "if (version != _requestVersion) return;") >= 2, "an overtaken load can still write the rows or the trend");
        Assert.Contains("RevertScopeToShownRows(", load, StringComparison.Ordinal);   // a failed switch puts the button back
    }

    [Fact]
    public void D03_TheSummaryIsBuiltFromTheRowsOnScreen_AndItsCacheIsKeyedByScopeAndSnapshot()
    {
        var caller = Src("Kor.Operations.App", "Financials", "FinancialsViewModel.cs") + Src("Kor.Operations.App", "Financials", "FinancialsWindow.xaml.cs");
        Assert.Matches(@"existingSnapshot: (_vm\.)?LastSnapshot,", caller);
        Assert.Matches(@"trendScope: (_vm\.)?ShownScopeKey\)", caller);
        Assert.DoesNotContain("existingSnapshot: null", caller, StringComparison.Ordinal);

        var service = Flat(Src("Kor.Operations.App", "Financials", "ExecutiveSummaryService.cs"));
        Assert.Contains("string.Equals(_cacheScope, trendScope, StringComparison.Ordinal) && (existingSnapshot is null || ReferenceEquals(existingSnapshot, _cacheSnapshot))", service, StringComparison.Ordinal);

        var vm = Src("Kor.Operations.App", "Financials", "ExecutiveSummaryViewModel.cs");
        Assert.DoesNotMatch(@"if \(_isLoading\)\s*return;", vm);
        Assert.Contains("var version = ++_requestVersion;", vm, StringComparison.Ordinal);
    }

    [Fact]
    public void D04_RefreshedAtIsReadWhenTheLoadEnds_PeersAreNotReadInTargetMode_AndTheCacheHasAnAge()
    {
        var service = Src("Kor.Operations.App", "Financials", "FinancialsService.cs");
        Assert.DoesNotContain("var refreshedAt = DateTimeOffset.Now;", service, StringComparison.Ordinal);   // read at the start
        Assert.Contains("RefreshedAt = DateTimeOffset.Now,", service, StringComparison.Ordinal);
        var flat = Flat(service);
        Assert.Contains("var tPeers = rates.TargetMode ? Task.FromResult(new List<PeerBudgetEstimator.PeerProject>())", flat, StringComparison.Ordinal);
        Assert.Contains("CacheLifetime = TimeSpan.FromMinutes(15);", flat, StringComparison.Ordinal);
        Assert.Contains("&& CanReuse(_cache.RefreshedAt, DateTimeOffset.Now)", flat, StringComparison.Ordinal);   // third review: its age, and the day
        Assert.Contains("_cacheTargetMode == use.TargetMode", flat, StringComparison.Ordinal);
    }

    /// <summary>Fix 382daf14 (round 3, worker fin-r3j). The four PM Tools workbooks have PmToolsExportTests; these two
    /// worksheets of the Overview were "read in code".</summary>
    [Fact]
    public void D09_TheOverviewsTwoWorksheets_WriteThePercentBilledTheGridShows()
    {
        var window = Src("Kor.Operations.App", "Financials", "FinancialsWindow.xaml.cs");
        Assert.Equal(2, Count(window, "ws.Cell(rowIndex, 10).Value = r.PercentBilledWithUnposted;"));   // engineering and drafting
        Assert.DoesNotContain(".Value = r.PercentBilled;", window, StringComparison.Ordinal);            // posted only: 40% beside a grid at 60%
    }

    [Fact]
    public void D10_AConfirmedHotListChange_ReloadsTheList()
    {
        var window = Flat(Src("Kor.Operations.App", "Financials", "FinancialsWindow.xaml.cs"));
        Assert.Contains("if (result.Outcome == HotlistToggle.Outcome.Applied) { _cts?.Cancel(); _cts = new CancellationTokenSource(); await _vm.RefreshAsync(forceRefresh: true, _cts.Token); }",
            window, StringComparison.Ordinal);
    }

    [Fact]
    public void D102_ACountOfZeroIsShown_AndACountNobodyReadIsBlank()
    {
        var vm = (FinancialsViewModel)RuntimeHelpers.GetUninitializedObject(typeof(FinancialsViewModel));
        var count = typeof(FinancialsViewModel).GetField("_watchlistCount", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new Xunit.Sdk.XunitException("no _watchlistCount field");
        if (Nullable.GetUnderlyingType(count.FieldType) is not null)
            Assert.Equal("", vm.WatchlistCountDisplay);          // never read: blank
        count.SetValue(vm, 0);
        Assert.Equal("(0)", vm.WatchlistCountDisplay);           // read, and there are none: it used to be blank too
        count.SetValue(vm, 12);
        Assert.Equal("(12)", vm.WatchlistCountDisplay);

        // A hot-list load does not leave the earlier all-active count beside the button (text of the source).
        Assert.Contains("_allActiveCount = null;", Src("Kor.Operations.App", "Financials", "FinancialsViewModel.cs"), StringComparison.Ordinal);
    }

    // ── Grade screens (fix 2c364081) and the billing basis (fix faf7567c) ───────────────────────────────────────────

    [Fact]
    public void D34_ASlowReadForAnEarlierClick_DoesNotFillInThePersonNowSelected()
    {
        var detail = Body(Src("Kor.Operations.App", "PMTools", "HistoricalAnalyticsViewModel.cs"), "public async Task SetEmployeeSummaryDetail(EmployeeSummaryRow? row)");
        var firstAwait = detail.IndexOf("await ", StringComparison.Ordinal);
        var guard = detail.IndexOf("if (!ReferenceEquals(SelectedEmployee, row)) return;", StringComparison.Ordinal);
        Assert.True(firstAwait > 0, "the detail no longer awaits a read: this test needs rewriting");
        Assert.True(guard > firstAwait, "after the read comes back, nothing checks that the same person is still selected");
    }

    [Fact]
    public void D35_TheQuartersGradesAreSavedOncePerDataLoad_NotOnEveryFilterChange()
    {
        var vm = Src("Kor.Operations.App", "PMTools", "HistoricalAnalyticsViewModel.cs");
        var save = vm.IndexOf("SaveSnapshotsAsync(", StringComparison.Ordinal);
        Assert.True(save > 0, "the grades are no longer saved here: this test needs rewriting");
        var before = vm[..save];
        var condition = before.LastIndexOf("if (", before.LastIndexOf("groups.Count > 0", StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.StartsWith("if (builtNow && groups.Count > 0", before[condition..], StringComparison.Ordinal);
        Assert.Contains("var builtNow = false;", before, StringComparison.Ordinal);
    }

    [Fact]
    public void D17_AnalyticsReadsIssuedInvoices_NotTheOpenBalanceAReceiptEmpties()
    {
        var analytics = Src("Kor.Operations.Business", "Analytics", "ProjectAnalyticsService.cs");
        Assert.DoesNotContain("COALESCE(InvBalanceSourceCurrency, 0) > 0", analytics, StringComparison.Ordinal);
        Assert.True(analytics.Contains("BillingSql.BilledPerWbs1(_catalog)", StringComparison.Ordinal)
            || Flat(analytics).Contains("FROM [{_catalog}].dbo.LedgerAR WHERE TransType = 'IN'", StringComparison.Ordinal),
            "the job's billing is read from neither the shared invoice query nor the invoice ledger");
    }

    // ── Collections (fix eff4e4b7) ──────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void D51_AFilterTickedDuringALoad_IsNotDropped_AndTheHeaderIsTheFilterThatWasRead()
    {
        var load = Body(Src("Kor.Operations.App", "Views", "CollectionsViewModel.cs"), "private async Task RefreshAsync(CancellationToken ct = default)");
        Assert.DoesNotMatch(@"if \(IsBusy\)\s*\{?\s*return;", load);                // the request that was dropped
        Assert.Contains("var version = ++_loadVersion;", load, StringComparison.Ordinal);
        Assert.Contains("var activeOnly = ActiveOnly;", load, StringComparison.Ordinal);
        Assert.Contains("if (version != _loadVersion) return;", load, StringComparison.Ordinal);
        Assert.Contains("Header = activeOnly ?", load, StringComparison.Ordinal);   // not the tick as it stands when the read ends
    }

    [Fact]
    public void D52_TypingAnotherNameAfterAPick_DropsThePick()
    {
        var vm = new CollectionsViewModel(new CollectionsClient(new McpServerOptions()), null!);
        vm.SelectedClientCandidate = new DeltekClientCandidate("CL001", "Acme Developments", null, 1.0);
        Assert.Equal("Acme Developments", vm.ClientSearchText);
        vm.ClientSearchText = "Bravo";
        Assert.Null(vm.SelectedClientCandidate);          // New Case could open Acme under the word "Bravo"
        Assert.False(vm.CanCreateCase);
    }

    [Fact]
    public void D53_TheStatusOnScreenChangesOnlyAfterTheServerHasIt()
    {
        var save = Body(Src("Kor.Operations.App", "Views", "CollectionsCaseViewModel.cs"), "private async Task SaveAsync(string? targetStatus = null)");
        Assert.DoesNotContain("Status = targetStatus;", save, StringComparison.Ordinal);      // set before anything was asked
        var written = save.IndexOf("await _client.UpdateCaseAsync(", StringComparison.Ordinal);
        var shown = save.IndexOf("Status = newStatus;", StringComparison.Ordinal);
        Assert.True(written > 0 && shown > written, "the new status is shown before the server has accepted it");
        var lienDateAsked = save.IndexOf("_pendingStatus = \"Lien\";", StringComparison.Ordinal);
        var confirmed = save.IndexOf("ConfirmStatusTransition(targetStatus)", StringComparison.Ordinal);
        Assert.True(lienDateAsked > 0 && lienDateAsked < confirmed, "the lien date is asked for after the change is confirmed");
        Assert.Contains("The case still reads {_status}.", save, StringComparison.Ordinal);
    }

    [Fact]
    public void D54_CancelIsOff_WhileASaveIsRunning()
    {
        var vm = new CollectionsCaseViewModel(new CollectionsClient(new McpServerOptions()), null!);
        Assert.True(vm.CancelCommand.CanExecute(null));
        typeof(CollectionsCaseViewModel).GetProperty("IsBusy")!.GetSetMethod(nonPublic: true)!.Invoke(vm, new object[] { true });
        Assert.False(vm.CancelCommand.CanExecute(null));   // the window could close on a write still in flight
    }

    [Fact]
    public void D54_TheWindowRefusesToCloseDuringASave_AndABadAmountBlocksIt()
    {
        var window = Src("Kor.Operations.App", "Views", "CollectionsCaseWindow.xaml.cs");
        Assert.Contains("Closing += (_, e) => { if (_vm.IsBusy) e.Cancel = true; };", window, StringComparison.Ordinal);
        Assert.Contains("_vm.HasInputErrors = () => System.Windows.Controls.Validation.GetHasError(LegalAmountBox);", window, StringComparison.Ordinal);
        var save = Body(Src("Kor.Operations.App", "Views", "CollectionsCaseViewModel.cs"), "private async Task SaveAsync(string? targetStatus = null)");
        Assert.True(save.IndexOf("if (HasInputErrors?.Invoke() == true)", StringComparison.Ordinal) is var check && check > 0
            && check < save.IndexOf("await _client.UpdateCaseAsync(", StringComparison.Ordinal), "an amount that is not a number does not stop the save");
    }

    // ── Project detail (fix deae65dd), Staff Utilization (fix c0e64915) ─────────────────────────────────────────────

    [Fact]
    public void D89_TheHourlyDrill_ReadsBlankCategories_SignedHours_UndatedLines_AndOneClickAtATime()
    {
        var window = Src("Kor.Operations.App", "Financials", "ProjectFinancialDetailWindow.xaml.cs");
        Assert.Contains("LTRIM(RTRIM(COALESCE(tk.Category,''))) AS Category,", window, StringComparison.Ordinal);   // third review: trimmed the same in both
        Assert.Contains("LTRIM(RTRIM(COALESCE(Category,''))) = ?", window, StringComparison.Ordinal);
        Assert.Contains("HAVING SUM(COALESCE(tk.RegHrs,0) + COALESCE(tk.OvtHrs,0) + COALESCE(tk.SpecialOvtHrs,0)) <> 0", window, StringComparison.Ordinal);
        Assert.DoesNotContain("COALESCE(tk.SpecialOvtHrs,0)) > 0", window, StringComparison.Ordinal);   // dropped a negative correction
        Assert.Contains("r.IsDBNull(0) ? (DateTime?)null : r.GetDateTime(0)", window, StringComparison.Ordinal);
        Assert.Contains("if (row.IsDetailLoading)", window, StringComparison.Ordinal);
        Assert.Contains("if (empRow.IsDetailLoading)", window, StringComparison.Ordinal);
    }

    [Fact]
    public void D42_AFailedOrOvertakenStaffLoad_LeavesThePeriodOnScreen_AndTheDrillsSayTheirFailure()
    {
        var window = Src("Kor.Operations.App", "PMTools", "StaffUtilizationWindow.xaml.cs");
        Assert.Contains("private StaffUtilizationPeriod? _shownPeriod;", window, StringComparison.Ordinal);
        Assert.Contains("_shownPeriod = period;", window, StringComparison.Ordinal);
        Assert.True(Count(window, "if (version != _loadVersion)") >= 2, "a failure of an overtaken load can still change the screen");
        foreach (var drill in new[] { "StaffHoursDetailWindow.xaml.cs", "ProjectWeekDrillDownWindow.xaml.cs", "CalendarHeatmapPanel.xaml.cs" })
            Assert.True(Count(Src("Kor.Operations.App", "PMTools", drill), "catch (Exception") >= 1, drill + " has no catch: a failed read says nothing");
    }

    // ── Executive Summary detail (fix 709f4f12), P&L view (fix 57785afc) ────────────────────────────────────────────

    [Fact]
    public void D67_ADoubleClickedProject_IsLookedUpOnBothLists_AndAMissOrAFailureSaysSo()
    {
        var window = Src("Kor.Operations.App", "Financials", "MetricDetailWindow.xaml.cs");
        // Third review D67a: each list is read on its own, in FindProjectAsync (KeptRowsOf23DecTests runs it).
        Assert.Contains("onHotList = Find(await read(true));", window, StringComparison.Ordinal);
        Assert.Contains("return onHotList ?? Find(await read(false));", window, StringComparison.Ordinal);
        Assert.Contains("is not an active project", window, StringComparison.Ordinal);
        Assert.Contains("could not be opened: {ex.Message}", window, StringComparison.Ordinal);
        Assert.DoesNotContain("Ignore navigation failures", window, StringComparison.Ordinal);
    }

    [Fact]
    public void D79_InBoth_BothGridsAreOpen_BothAreExported_ThePostedGridDrills_AndTheSignFollows()
    {
        var view = Src("Kor.Operations.App", "Financials", "GlProfitLossView.xaml.cs");
        Assert.DoesNotContain("BilledExpander.IsExpanded = !IsSideBySideMode;", view, StringComparison.Ordinal);
        Assert.Contains("PostedExpander.IsExpanded = IsSideBySideMode;", view, StringComparison.Ordinal);
        Assert.Contains("PostedPnLGrid.MouseDoubleClick += PnLGrid_MouseDoubleClick;", view, StringComparison.Ordinal);
        Assert.Contains("_sideBySidePostedPresenter.ViewModel.FlipSign = _presenter.ViewModel.FlipSign;", view, StringComparison.Ordinal);
        var export = Body(view, "private async void ExportBtn_Click(object sender, RoutedEventArgs e)");
        Assert.Contains("_billedPresenter.ExportAsync(", export, StringComparison.Ordinal);
        // Third review D79a: in Both the two workbooks are made ready together, then saved one after the other
        // (ThirdReviewPackage2Tests presses the button).
        Assert.Contains("_sideBySidePostedPresenter.PrepareExport()", export, StringComparison.Ordinal);
        Assert.Contains("_sideBySidePostedPresenter.SaveAsync(", export, StringComparison.Ordinal);
    }

    [Fact]
    public void D80_AnOvertakenModeSwitchStops_AndOnlyAPresentersNewestRequestWrites()
    {
        var view = Src("Kor.Operations.App", "Financials", "GlProfitLossView.xaml.cs");
        Assert.Contains("var switchId = ++_modeSwitchId;", view, StringComparison.Ordinal);
        Assert.Contains("if (switchId != _modeSwitchId)", view, StringComparison.Ordinal);
        foreach (var presenter in new[] { "BilledFinancialsPresenter.cs", "GlProfitLossPresenter.cs" })
        {
            var text = Src("Kor.Operations.App", "Financials", presenter);
            Assert.Contains("var requestId = ++_requestId;", text, StringComparison.Ordinal);
            Assert.Contains("if (requestId != _requestId)", text, StringComparison.Ordinal);
        }
    }
}
