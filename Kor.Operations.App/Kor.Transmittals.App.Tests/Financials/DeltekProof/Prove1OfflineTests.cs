#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Kor.Operations.App.Options;
using Kor.Operations.Financials;
using Kor.Operations.PMTools;
using Xunit;

namespace Kor.Operations.App.Tests.Financials.DeltekProof;

/// <summary>
/// Row 10574: the app-side readers of the secondary figures, on made-up rows, so that a reader that breaks or writes an
/// unregistered group is found before a live run is spent. COVERS: top cards, project details and similar jobs, manager details,
/// the partner year-over-year page. DOES NOT COVER: Clients, Forecast and the people (live only), nor any amount against Deltek.
/// A same-class fault it would NOT catch: a figure added to one of these screens and to neither side.
/// </summary>
public sealed class Prove1OfflineTests
{
    private static HistoricalProjectRow Job(string id, double fee, double eng, double draft, double sub = 0, string status = "C", int early = 0, DateTime? open = null) => new()
    {
        Wbs1 = id, Name = id, Pm = "Ann", DraftingManager = "", Status = status, Fee = fee, FeeBilled = fee / 2, EngHrs = eng, DraftHrs = draft, TotalAllHrs = eng + draft,
        SubCost = sub, ClientId = "C1", OpenDate = open, LaborRowsBeforeTimesheets = early, EstEngBudget = eng, EstDraftBudget = draft,
    };

    [Fact]
    public void TheAnalyticsReaders_ReadTheScreensOwnFigures()
    {
        var rows = new List<HistoricalProjectRow>
        {
            Job("1", 10_000, 60, 40), Job("2", 10_100, 60, 40), Job("3", 9_900, 60, 40), Job("4", 10_050, 60, 40, early: 1),
            Job("5", 10_000, 60, 40, sub: 15_000), Job("6", 10_000, 0, 0),
        };
        var vm = new HistoricalAnalyticsViewModel();
        vm.SetRows(rows);
        var f = new Figures();
        AppFigures.TopCards(f, vm, rows);
        AppFigures.ProjectDetails(f, vm, rows);
        AppFigures.ManagerDetails(f, "9 Analytics / PM Summary / ", vm.PmSummaryRows.ToList());
        AppFigures.ManagerDetails(f, "9 Analytics / DM Summary / ", vm.DmSummaryRows.ToList());
        const string t = "9 Analytics / top cards / ";
        Assert.Equal(99, f.Groups[t + "Fee per hour, low [$]"][""], 6);
        Assert.Equal(1, f.Groups[t + "Jobs left out of the rates [n]"][""]);
        Assert.Equal(1, f.Groups[t + "Projects hidden by filter [n]"][""]);
        Assert.Equal(1, f.Groups[t + "PMs shown [n]"][""]);
        Assert.Equal(0, f.Groups[t + "DMs shown [n]"][""]);
        Assert.Equal(5, f.Groups[t + "Projects shown with no open date [n]"][""]);
        Assert.Equal(3, f.Groups["9 Analytics / similar jobs / Peers [n]"]["1"]);   // jobs 2, 3 and 5; job 4 has labour before 2019 and is no peer (row 10574, item 6)
        Assert.Equal(100, f.Groups["9 Analytics / similar jobs / Peer Median Total [h]"]["1"], 6);
        Assert.Null(vm.SelectedRow);
        Assert.Equal("Projects", vm.ViewMode);
        AllListed(f);
    }

    [Fact]
    public async Task ThePartnerReader_ReadsTheShownDifferences()
    {
        var y = 2025;
        BilledFinancialsService.PartnerBilledRevenueRow Row(int period, decimal amount) => new("P1", "Ann", "1", "One", period, "CAD", amount);
        IReadOnlyList<BilledFinancialsService.PartnerBilledRevenueRow> rows = new[] { Row((y - 1) * 100 + 1, 200), Row(y * 100 + 1, 100), Row(y * 100 + 2, 50) };
        var fin = new FinancialsOptions();
        var vm = new PartnerFinancialsViewModel(new BilledFinancialsService(new DeltekOdbcOptions(), fin), fin, (_, _, _) => Task.FromResult(rows), () => new DateTime(y, 4, 10));
        await vm.RefreshAsync(CancellationToken.None);
        var f = new Figures();
        AppFigures.Prove1Partner(f, "6 Partner / 2025 / ", vm);
        Assert.Equal(-100, f.Groups["6 Partner / 2025 / YoY DIFF by month as shown [$0]"]["Jan"]);
        Assert.Equal(-0.5, f.Groups["6 Partner / 2025 / YoY CHANGE by month as shown [2dp]"]["Jan"]);
        Assert.True(double.IsNaN(f.Groups["6 Partner / 2025 / YoY CHANGE by month as shown [2dp]"]["Feb"]));   // from nothing: a dash
        Assert.Equal(-50, f.Groups["6 Partner / 2025 / growth chart by partner as shown [$0]"]["Ann"]);
        Assert.Contains("last = Feb 25", f.Groups["6 Partner / 2025 / months named above the columns [n]"].Keys);
        AllListed(f);
    }

    internal static void AllListed(Figures f)
    {
        var listed = ProofRegistry.GroupList();
        Assert.All(f.Groups.Keys, g => Assert.True(listed.ContainsKey(ProofRegistry.Pattern(g)), g));
    }
}
