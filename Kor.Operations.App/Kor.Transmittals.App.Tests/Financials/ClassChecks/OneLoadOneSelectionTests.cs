#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Kor.Operations.App.Options;
using Kor.Operations.App.Tests.PMTools;
using Kor.Operations.Data;
using Kor.Operations.Financials;
using Xunit;
using Xunit.Abstractions;

namespace Kor.Operations.App.Tests.Financials.ClassChecks;

/// <summary>
/// CLASS K2 (third review, 23 Dec 2026; rows D66a, D01, D03, D04, D10, 2-2, 2-4 here): two loads that overlap, or two results shown
/// together, are not tied to one selection: an older load that ends last overwrites, saves or keeps its result over a newer one's, or
/// something read between a click and its answer uses the half-applied state.
/// COMPARES: (1) every async method of Kor.Operations.App/Financials whose name holds Refresh, Load, Show, Export, Save, Recalc, Snapshot
/// or Drill is listed in <see cref="Entries"/>, with the statement in its own body that drops an overtaken answer, or with why it needs
/// none; a new method fails until it is filed, and so does a listed statement that has gone. (2) For the Overview: load A, then load B with another
/// selection, A held open until B has ended; what is on screen, kept for reuse and saved is B's.
/// DOES NOT COMPARE: PMTools, the MCP server and the exports of other packages (<see cref="OpenElsewhere"/> names their rows);
/// that a listed statement stands before EVERY use of the answer (it is found as text); two different windows; anything timed.
/// A same-class fault it would NOT catch: a method that checks its number and then awaits once more before it writes.
/// </summary>
public sealed class OneLoadOneSelectionTests(ITestOutputHelper output)
{
    /// <summary>File::method, and the text in its body that ties the answer to the request; "NONE: why" when it needs none.</summary>
    private static readonly Dictionary<string, string> Entries = new(StringComparer.Ordinal)
    {
        ["BilledFinancialsPresenter.cs::RefreshAsync"] = "requestId != _requestId",
        ["ExecutiveSummaryViewModel.cs::RefreshAsync"] = "version != _requestVersion",
        ["FinancialsService.cs::GetSnapshotAsync"] = "if (number > _cacheLoadNumber)",
        ["FinancialsService.cs::LoadSnapshotAsync"] = "var fx = _loadFx = await FxRates.LoadOffThreadAsync(_financialsOptions, ct);",
        ["FinancialsViewModel.cs::LoadSelectedClientFxSplitAsync"] = "if (ReferenceEquals(_selectedClient, client))",
        ["FinancialsViewModel.cs::RefreshAsync"] = "if (version != _requestVersion) return; // a newer request owns the screen",
        ["FinancialsViewModel.cs::PersistSnapshotAndLoadTrendAsync"] = "if (version != _requestVersion) return;\n                await _portfolioStore.TryInsertSnapshotAsync(",
        ["FinancialsWindow.xaml.cs::Window_Loaded"] = "await _vm.RefreshAsync(",
        ["FinancialsWindow.xaml.cs::RefreshBtn_Click"] = "await _vm.RefreshAsync(",
        ["FinancialsWindow.xaml.cs::RecalculateBtn_Click"] = "await _vm.RecalculateAsync(",
        ["FinancialsWindow.xaml.cs::ExportUtilizationBtn_Click"] = "_vm.SetExporting(true);",
        ["GlProfitLossPresenter.cs::LoadTablesAsync"] = "NONE: the list of tables is the same whatever is selected",
        ["GlProfitLossPresenter.cs::RefreshAsync"] = "if (requestId != _requestId)",
        ["GlProfitLossView.xaml.cs::Window_Loaded"] = "NONE: it calls RefreshActiveAsync or the presenter, which hold the check",
        ["GlProfitLossView.xaml.cs::RefreshActiveAsync"] = "if (Overtaken())\n                return;\n            ApplyViewMode();",   // and TheProfitAndLossRefresh_...
        ["GlProfitLossView.xaml.cs::RefreshBtn_Click"] = "NONE: it calls RefreshActiveAsync, which holds the check",
        ["GlProfitLossView.xaml.cs::ExportBtn_Click"] = "var postedExport = _sideBySidePostedPresenter.PrepareExport();\n                if (billedExport is not null) await",   // both made ready before the first wait
        ["GlProfitLossView.xaml.cs::ExecuteBilledDrilldownAsync"] = "NONE: a drill opens its own window, titled with the line and month clicked; org and rates are taken from the grid before the read",
        ["GlProfitLossView.xaml.cs::ExecuteDrilldownAsync"] = "NONE: it calls OpenPeriodDetailDrilldownAsync",
        ["GlProfitLossView.xaml.cs::OpenPeriodDetailDrilldownAsync"] = "NONE: a drill opens its own window, titled with the line and month clicked; org and rates are taken from the grid before the read",
        ["PartnerFinancialsViewModel.cs::RefreshAsync"] = "if (version != _loadVersion)",
        ["ProjectFinancialDetailWindow.xaml.cs::LoadFxSplitAsync"] = "NONE: called once, from the constructor, for the one job of the window",
        ["ProjectFinancialDetailWindow.xaml.cs::LoadFeeElementsAsync"] = "NONE: called once, from the constructor, for the one job of the window",
        ["ProjectFinancialDetailWindow.xaml.cs::HourlyExtra_DrillDown"] = "if (row.IsDetailLoading)",
        ["ProjectFinancialDetailWindow.xaml.cs::EmployeeEntry_DrillDown"] = "if (empRow.IsDetailLoading)",
    };

    /// <summary>The class's rows that other packages of the third review hold. Not judged here; named so that a green run is not read as "none left".</summary>
    private static readonly string[] OpenElsewhere =
    {
        "D56b (package 1)", "D78b, D79a, D79b, D80a, D80b, 1-17a, 1-17b, 1-17c (package 2)", "3-32b, 3-32c (package 5)", "D37, 3-9 (package 6)",
    };

    private static readonly Regex Entry = new(@"\basync (?:Task|void)[^(=]* (?<name>\w*(?:Refresh|Load|Show|Export|Save|Recalc|Snapshot|Drill)\w*)\(", RegexOptions.CultureInvariant);

    private static string Src(params string[] parts) => File.ReadAllText(Path.Combine(new[] { XamlStaticResourceOrderTests.GetRepoRoot(), "Kor.Operations.App", "Financials" }.Concat(parts).ToArray())).ReplaceLineEndings("\n");

    /// <summary>A method's text, from its line to the line that closes it (the indent of its first line).</summary>
    private static string BodyAt(string text, int at)
    {
        var start = text.LastIndexOf('\n', at) + 1;
        var indent = new string(' ', text[start..].TakeWhile(c => c == ' ').Count());
        var end = text.IndexOf("\n" + indent + "}", at, StringComparison.Ordinal);
        return end < 0 ? text[start..] : text[start..end];
    }

    [Fact]
    public void EveryLoad_IsTiedToTheRequestItAnswers()
    {
        var faults = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var root = Path.Combine(XamlStaticResourceOrderTests.GetRepoRoot(), "Kor.Operations.App", "Financials");
        foreach (var file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            var text = File.ReadAllText(file).ReplaceLineEndings("\n");
            foreach (Match m in Entry.Matches(text))
            {
                var key = Path.GetFileName(file) + "::" + m.Groups["name"].Value;
                seen.Add(key);
                if (!Entries.TryGetValue(key, out var how)) { faults.Add(key + ": not filed. Say which statement drops an overtaken answer, or why none is needed."); continue; }
                if (how.StartsWith("NONE: ", StringComparison.Ordinal) || how.StartsWith("OPEN: ", StringComparison.Ordinal)) continue;
                if (!BodyAt(text, m.Index).Contains(how, StringComparison.Ordinal)) faults.Add($"{key}: \"{how}\" is no longer in it.");
            }
        }
        faults.AddRange(Entries.Keys.Where(k => !seen.Contains(k)).Select(k => k + ": filed, and no longer there."));
        output.WriteLine($"{seen.Count} loads read; {Entries.Values.Count(v => v.StartsWith("OPEN", StringComparison.Ordinal))} open here; open in other packages: {string.Join("; ", OpenElsewhere)}");
        Assert.True(faults.Count == 0, string.Join("\n", faults));
    }

    /// <summary>Package 2 rewrote the P&amp;L tab's refresh. Its answer is tied to its request when: a request is a mode and a number, both kept
    /// at the start; and after every wait the method asks whether a newer one has begun before it starts, writes or shows anything.
    /// Read as text, wait by wait. The grids' own writes are inside each presenter's RefreshAsync, which holds its own number (above).</summary>
    [Fact]
    public void TheProfitAndLossRefresh_AsksWhetherItWasOvertaken_AfterEveryWait()
    {
        var text = Src("GlProfitLossView.xaml.cs");
        var body = BodyAt(text, text.IndexOf("private async Task RefreshActiveAsync(", StringComparison.Ordinal));
        Assert.Contains("var switchId = _modeSwitchId;\n            var refreshId = ++_refreshId;", body, StringComparison.Ordinal);
        Assert.Contains("bool Overtaken() => switchId != _modeSwitchId || refreshId != _refreshId;", body, StringComparison.Ordinal);
        var waits = body.Split("await ")[1..];
        Assert.Equal(5, waits.Length);
        // The Posted-only and the Billed-only wait end their branch: the next statement run is the method's last question.
        foreach (var after in waits)
        {
            var next = Regex.Match(after[after.IndexOf(';')..], @"^;(?:\s|\}|finally|\{|else(?: if \(IsSideBySideMode\))?|//[^\n]*)*(?<next>[^\n]+)").Groups["next"].Value;
            Assert.True(next.StartsWith("if (Overtaken())", StringComparison.Ordinal) || next.StartsWith("if (!Overtaken())", StringComparison.Ordinal)
                || next.StartsWith("_sideBySidePostedPresenter.Cancel();", StringComparison.Ordinal), "after a wait: " + next);
        }
        Assert.EndsWith("if (Overtaken())\n                return;\n            ApplyViewMode();", body, StringComparison.Ordinal);
    }

    // ── the Overview, two loads at once ──

    /// <summary>The snapshot store in memory; a call waits while its gate is set.</summary>
    private sealed class HeldStore() : SqlFinancialPortfolioSnapshotStore("not a connection string")
    {
        internal readonly List<(string Scope, int Total)> Saved = new();
        internal readonly Dictionary<string, List<SnapshotRow>> Series = new(StringComparer.Ordinal);
        internal Task? HoldSchema, HoldRead;
        internal int SchemaCalls;

        public override async Task EnsureSchemaAsync(CancellationToken ct = default) { SchemaCalls++; if (HoldSchema is { } gate) { HoldSchema = null; await gate; } }
        public override Task<bool> TryInsertSnapshotAsync(DateTime snapshotDateLocal, string scope, int healthyCount, int watchCount, int criticalCount, int totalProjects, CancellationToken ct = default, DateTime? capturedUtc = null)
        {
            Assert.NotNull(capturedUtc);   // the time the rows were read, not the time of the save
            Saved.Add((scope, totalProjects));
            return Task.FromResult(true);
        }
        public override async Task<List<SnapshotRow>> LoadSnapshotsAsync(DateTime startDateLocal, string scope, CancellationToken ct = default)
        {
            if (HoldRead is { } gate) { HoldRead = null; await gate; }
            return Series.GetValueOrDefault(scope) ?? new();
        }
    }

    private static FinancialsSnapshot Snap(int jobs) => new()
    {
        RefreshedAt = DateTimeOffset.Now, Fx = FxRates.FixedForTests(1.4), UsdToCadRate = 1.4,
        Rows = Enumerable.Range(1, jobs).Select(i => new FinancialsProjectRow { Wbs1 = $"3100{i}-01", Name = "Job", Pm = "Pat", Org = "CAD", Fee = 1000, EngBudget = 100, EngHrs = 10 }).ToList(),
    };

    private static (FinancialsViewModel Vm, FinancialsService Svc, HeldStore Store, DeltekOdbcOptions Odbc) New()
    {
        var odbc = new DeltekOdbcOptions { Dsn = "kor-test-no-such-dsn", Catalog = "NoSuchCatalog" };
        var fin = new FinancialsOptions();
        var svc = new FinancialsService(odbc, fin);
        var store = new HeldStore();
        return (new FinancialsViewModel(svc, store, new ExecutiveSummaryViewModel(new ExecutiveSummaryService(svc, store, new ExecutiveSummaryDeltekLoader(odbc, fin))),
            new PartnerFinancialsViewModel(new BilledFinancialsService(odbc, fin), fin), odbc, fin), svc, store, odbc);
    }

    private static async Task Until(Func<bool> done, string what)
    {
        for (var i = 0; !done(); i++) { Assert.True(i < 1000, "waited 10 s for " + what); await Task.Delay(10); }
    }

    [Fact]
    public void AnOvertakenLoad_DoesNotSaveItsCounts() => UiThread.Run(async _ =>   // D01
    {
        var (vm, svc, store, _) = New();
        var jobs = 1;
        svc.LoadForTests = (_, _, _) => Task.FromResult(Snap(jobs));
        var held = new TaskCompletionSource();
        store.HoldSchema = held.Task;
        var older = vm.RefreshAsync(true, CancellationToken.None);
        await Until(() => store.SchemaCalls == 1, "the first load's save");
        jobs = 3;
        await vm.RefreshAsync(true, CancellationToken.None);
        held.SetResult();
        await older;
        Assert.Equal((PortfolioSnapshotScope.Watchlist, 3), Assert.Single(store.Saved));
    }, timeoutSeconds: 60);

    [Fact]
    public void SummaryPressedBeforeTheTrendOfTheNewScope_UsesNoOldTrend() => UiThread.Run(async _ =>   // D03
    {
        var (vm, svc, store, _) = New();
        svc.LoadForTests = (hot, _, _) => Task.FromResult(Snap(hot ? 1 : 3));
        var day = DateTime.Today;
        store.Series[PortfolioSnapshotScope.Watchlist] = new() { new(day.AddDays(-7), 0, 0, 1, 1), new(day, 0, 0, 1, 1) };
        store.Series[PortfolioSnapshotScope.AllActive] = new() { new(day, 3, 0, 0, 3) };
        await vm.RefreshAsync(true, CancellationToken.None);
        Assert.Equal(2, vm.TrendForSummary()!.Length);

        var held = new TaskCompletionSource();
        store.HoldRead = held.Task;
        vm.ShowWatchlistOnly = false;
        var switched = vm.RefreshAsync(true, CancellationToken.None);
        await Until(() => vm.Rows.Count == 3 && store.HoldRead is null, "the new scope's rows");
        Assert.False(vm.IsSwitchingScope);          // the tab would build now
        Assert.Equal(2, vm.PortfolioTrend.Count);   // and the chart still holds the scope before
        Assert.Null(vm.TrendForSummary());
        held.SetResult();
        await switched;
        Assert.Equal(3, Assert.Single(vm.TrendForSummary()!).TotalProjects);
        Assert.DoesNotContain("PortfolioTrend.ToArray()", Src("FinancialsViewModel.cs").Replace("_trendIsOfShownRows ? PortfolioTrend.ToArray() : null", "", StringComparison.Ordinal), StringComparison.Ordinal);
    }, timeoutSeconds: 60);

    [Fact]
    public void TheLabourCodeNote_IsNotShownUnderAScopeStillBeingRead() => UiThread.Run(async _ =>   // D01
    {
        var (vm, svc, _, _) = New();
        svc.LoadForTests = (_, _, _) => { var s = Snap(1); s.LaborCodeNote = "Labour codes: 1 job"; return Task.FromResult(s); };
        await vm.RefreshAsync(true, CancellationToken.None);
        Assert.Equal(System.Windows.Visibility.Visible, vm.LaborCodeNoteVisibility);
        var answer = new TaskCompletionSource<FinancialsSnapshot>();
        svc.LoadForTests = (_, _, _) => answer.Task;
        vm.ShowWatchlistOnly = false;
        var told = 0;
        vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(vm.LaborCodeNoteVisibility)) told++; };
        var switching = vm.RefreshAsync(true, CancellationToken.None);
        Assert.Equal(System.Windows.Visibility.Collapsed, vm.LaborCodeNoteVisibility);
        Assert.True(told > 0, "the window is not told that the note has gone");
        answer.SetResult(Snap(2));
        await switching;
    }, timeoutSeconds: 60);

    [Fact]
    public async Task ALateOlderLoad_DoesNotReplaceTheNewerSnapshot()   // D04
    {
        var (_, svc, _, _) = New();
        var gates = new Queue<TaskCompletionSource<FinancialsSnapshot>>(new[] { new TaskCompletionSource<FinancialsSnapshot>(), new TaskCompletionSource<FinancialsSnapshot>() });
        var (older, newer) = (gates.First(), gates.Last());
        svc.LoadForTests = (_, _, _) => gates.Dequeue().Task;
        var a = svc.GetSnapshotAsync(true, CancellationToken.None);
        var b = svc.GetSnapshotAsync(true, CancellationToken.None);
        newer.SetResult(Snap(2));
        await b;
        older.SetResult(Snap(1));
        Assert.Single((await a).Rows);                                                       // its caller has its answer
        Assert.Equal(2, (await svc.GetSnapshotAsync(false, CancellationToken.None)).Rows.Count);   // and the newer one is kept
    }

    [Fact]
    public void AKeptSnapshot_IsNotReusedOnAnotherDay()   // D04
    {
        var late = new DateTimeOffset(new DateTime(2026, 12, 23, 23, 55, 0, DateTimeKind.Local));
        Assert.True(FinancialsService.CanReuse(late, late.AddMinutes(4)));
        Assert.False(FinancialsService.CanReuse(late, late.AddMinutes(6)));    // six minutes old, and yesterday's
        Assert.False(FinancialsService.CanReuse(late.AddHours(-3), late));     // the same day, too old
    }

    [Fact]
    public void ARecalculateInFlight_DoesNotChangeTheSharedRates() => UiThread.Run(async _ =>   // 2-4
    {
        var (vm, svc, _, odbc) = New();
        var before = (odbc.EngRate, odbc.DraftRate, odbc.TargetBillingRate, odbc.UseTargetRateBudget);
        var asked = new List<(double Eng, double Draft, double Target, bool Mode)>();
        var answer = new TaskCompletionSource<FinancialsSnapshot>();
        svc.LoadForTests = (_, rates, _) => { asked.Add(rates); return answer.Task; };
        (vm.EngRate, vm.DraftRate, vm.TargetBilling) = (301.25, 402.5, 185.49);
        var load = vm.RecalculateAsync(CancellationToken.None);
        Assert.Equal((301.25, 402.5, 185.49), (asked[0].Eng, asked[0].Draft, asked[0].Target));   // the load has them
        Assert.Equal(before, (odbc.EngRate, odbc.DraftRate, odbc.TargetBillingRate, odbc.UseTargetRateBudget));   // nobody else does
        // A Refresh pressed meanwhile keeps what was asked for.
        var overtaking = vm.RefreshAsync(true, CancellationToken.None);
        Assert.Equal(asked[0], asked[1]);
        answer.SetResult(Snap(1));
        await Task.WhenAll(load, overtaking);
        Assert.Equal((301.25, 402.5, 185.49), (odbc.EngRate, odbc.DraftRate, odbc.TargetBillingRate));
        // One that fails changes nothing, says so, and is not carried into the next Refresh.
        svc.LoadForTests = (_, rates, _) => { asked.Add(rates); return Task.FromException<FinancialsSnapshot>(new InvalidOperationException("no")); };
        vm.EngRate = 999;
        await vm.RecalculateAsync(CancellationToken.None);
        Assert.Equal(301.25, odbc.EngRate);
        Assert.Contains("The budgets keep the earlier rates", vm.ErrorMessage, StringComparison.Ordinal);
        svc.LoadForTests = (_, rates, _) => { asked.Add(rates); return Task.FromResult(Snap(1)); };
        await vm.RefreshAsync(true, CancellationToken.None);
        Assert.Equal(301.25, asked[^1].Eng);
        Assert.DoesNotContain("_odbcOptions.EngRate =", Src("FinancialsWindow.xaml.cs"), StringComparison.Ordinal);
    }, timeoutSeconds: 60);

    [Fact]
    public void TwoLoads_EachKeepItsOwnRates()   // 2-2: the load reads Deltek, so its text is read here
    {
        var service = Src("FinancialsService.cs");
        var body = BodyAt(service, service.IndexOf("Task<FinancialsSnapshot> LoadSnapshotAsync(", StringComparison.Ordinal));
        Assert.Single(Regex.Matches(body, @"_loadFx\b"));
        foreach (var shared in new[] { @"(?<!\w)LoadFx\b", @"(?<![\w.])UsdToCadRate\b(?!\s*=)", @"_odbcOptions\.(?:EngRate|DraftRate|TargetBillingRate|UseTargetRateBudget)" })
            Assert.DoesNotMatch(shared, Regex.Replace(body, @"//[^\n]*", ""));
        Assert.Contains("CancellationToken.None, LastSnapshot?.Fx)", Src("FinancialsViewModel.cs"), StringComparison.Ordinal);   // a client's split: at its figures' own read
    }

    /// <summary>D10, the last half: a change that was queued is still with Deltek when its wait fails or its window closes. One that was
    /// never queued is forgotten. The service is a fake; the client's own call of onQueued is read, not run.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AQueuedHotListChange_IsRemembered_WhenItsWaitEndsBadly(bool closed)
    {
        var pending = new HotlistToggle.PendingChanges();
        using var window = new CancellationTokenSource();
        var (sent, reaches) = (0, false);
        HotlistToggle.Sync sync = new(true, (_, _, _, queued, ct) =>
        {
            if (reaches) { sent++; queued(9); if (closed) window.Cancel(); }
            ct.ThrowIfCancellationRequested();
            throw new System.Net.Http.HttpRequestException("no answer");
        }, (id, _) => Task.FromResult(new WatchlistSyncClient.StatusResponse(id, "Pending", null, null)));
        FinancialsProjectRow Row() => new() { Wbs1 = "31251-01", IsOnHotlist = true };

        Assert.Equal(HotlistToggle.Outcome.Failed, (await HotlistToggle.ToggleAsync(Row(), sync, "x", window.Token, pending)).Outcome);
        Assert.Empty(pending.ByJob);
        reaches = true;
        Assert.Equal(closed ? HotlistToggle.Outcome.Cancelled : HotlistToggle.Outcome.Failed, (await HotlistToggle.ToggleAsync(Row(), sync, "x", window.Token, pending)).Outcome);
        Assert.Equal(9, pending.ByJob["31251-01"].RequestId);
        Assert.Equal(HotlistToggle.Outcome.Unavailable, (await HotlistToggle.ToggleAsync(Row(), sync, "x", CancellationToken.None, pending)).Outcome);
        Assert.Equal(1, sent);
    }

    [Fact]
    public async Task APendingHotListChange_SurvivesARefresh()   // D10
    {
        var sent = 0;
        var status = "Pending";
        HotlistToggle.Sync sync = new(true, (_, _, _, _, _) => { sent++; return Task.FromResult(new WatchlistSyncClient.StatusResponse(7, "Pending", null, null)); },
            (id, _) => { Assert.Equal(7, id); return Task.FromResult(new WatchlistSyncClient.StatusResponse(id, status, null, null)); });
        var pending = new HotlistToggle.PendingChanges();
        FinancialsProjectRow Row(bool on) => new() { Wbs1 = "31251-01", IsOnHotlist = on };   // a new object, as after a Refresh; the click has flipped it

        Assert.Equal(HotlistToggle.Outcome.StillPending, (await HotlistToggle.ToggleAsync(Row(true), sync, "x", CancellationToken.None, pending)).Outcome);
        var again = Row(true);
        var refused = await HotlistToggle.ToggleAsync(again, sync, "x", CancellationToken.None, pending);
        Assert.Equal((HotlistToggle.Outcome.Unavailable, 1, false), (refused.Outcome, sent, again.IsOnHotlist));
        Assert.Contains("was not sent", refused.Message, StringComparison.Ordinal);

        // The service times out when asked: the change counts as pending, and nothing is thrown at the window.
        var deaf = sync with { GetStatusAsync = (_, _) => Task.FromException<WatchlistSyncClient.StatusResponse>(new TaskCanceledException("timeout")) };
        Assert.Equal(HotlistToggle.Outcome.Unavailable, (await HotlistToggle.ToggleAsync(Row(true), deaf, "x", CancellationToken.None, pending)).Outcome);
        // Two clicks while it is being asked: one question, nothing sent.
        var asked = 0;
        var gate = new TaskCompletionSource<WatchlistSyncClient.StatusResponse>();
        var slow = sync with { GetStatusAsync = (_, _) => { asked++; return gate.Task; } };
        var first = HotlistToggle.ToggleAsync(Row(true), slow, "x", CancellationToken.None, pending);
        var second = await HotlistToggle.ToggleAsync(Row(true), slow, "x", CancellationToken.None, pending);
        gate.SetResult(new WatchlistSyncClient.StatusResponse(7, "Pending", null, null));
        Assert.Equal((HotlistToggle.Outcome.Unavailable, HotlistToggle.Outcome.Unavailable, 1, 1), ((await first).Outcome, second.Outcome, asked, sent));

        status = "Error";   // Deltek has answered the first: the job is free again
        await HotlistToggle.ToggleAsync(Row(true), sync, "x", CancellationToken.None, pending);
        Assert.Equal(2, sent);
        // The refreshed row shows what was asked for, so it was applied: taking the job off again is a new change.
        status = "Pending";
        await HotlistToggle.ToggleAsync(Row(false), sync, "x", CancellationToken.None, pending);
        Assert.Equal(3, sent);
    }
}
