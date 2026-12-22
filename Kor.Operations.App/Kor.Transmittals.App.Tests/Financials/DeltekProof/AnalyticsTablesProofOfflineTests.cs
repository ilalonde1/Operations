#nullable enable
using System;
using System.Linq;
using Kor.Operations.PMTools;
using Xunit;

namespace Kor.Operations.App.Tests.Financials.DeltekProof;

/// <summary>
/// Item 2 of the leftovers (row 10464): the app-side readers of the Fee Bands, Construction Type and YoY Trend proof cases, on
/// made-up rows. COVERS: that each reader reaches the screen's own rows and that every group it writes is in proof-groups.txt
/// (so a live run compares nothing unregistered). DOES NOT COVER: the amounts against Deltek, nor the independent side, which
/// only a live run (or a replay of one) exercises. A same-class fault it would NOT catch: a column added to a grid and to neither side.
/// </summary>
public sealed class AnalyticsTablesProofOfflineTests
{
    private static HistoricalProjectRow Job(string id, double fee, double eng, double draft, string type, int year, string status = "C") => new()
    {
        Wbs1 = id, Name = id, Status = status, Fee = fee, FeeBilled = fee / 2, EngHrs = eng, DraftHrs = draft, TotalAllHrs = eng + draft + 10, BillableHrs = eng + draft,
        AdminHrs = 10, SubCost = fee / 10, ArTotal = 500, ConstructionType = type, OpenDate = new DateTime(year, 6, 1), EstEngBudget = eng, EstDraftBudget = draft,
    };

    private static Figures Read(out HistoricalAnalyticsViewModel vm)
    {
        vm = new HistoricalAnalyticsViewModel();
        vm.SetRows(new[] { Job("1", 20_000, 60, 40, "Concrete", 2023), Job("2", 30_000, 100, 100, "concrete", 2023, "A"), Job("3", 300_000, 900, 100, "", 2024) }.ToList());
        var f = new Figures();
        AppFigures.AnalyticsTables(f, vm);
        return f;
    }

    [Fact]
    public void TheThreeTables_AreRead_RowByRow()
    {
        var f = Read(out _);
        Assert.Equal(1, f.Groups[AppFigures.Bands + "Projects [n]"]["$0 – $25K"]);
        Assert.Equal(300_000, f.Groups[AppFigures.Bands + "Total Fee [$]"]["$250K – $500K"]);
        Assert.Equal(0.9, f.Groups[AppFigures.Bands + "Eng share [r]"]["$250K – $500K"], 9);
        Assert.Equal(2, f.Groups[AppFigures.Types + "Projects [n]"]["CONCRETE"]);            // one row whatever the case
        Assert.Equal(1, f.Groups[AppFigures.Types + "Projects [n]"]["(NO TYPE)"]);
        Assert.Equal(1000, f.Groups[AppFigures.Types + "AR outstanding [$]"]["CONCRETE"]);
        Assert.Equal(25_000, f.Groups[AppFigures.Years + "Average fee [$]"]["2023"]);
        Assert.Equal(0.6, f.Groups[AppFigures.Years + "Fee on active jobs [r]"]["2023"], 9);
        Assert.Equal(0.1, f.Groups[AppFigures.Years + "Sub % of fee [r]"]["2024"], 9);
        Assert.Equal(-1, f.Groups[AppFigures.Years + "Firm billable % [r]"]["2024"]);       // a dash: no time records given
        Assert.Equal(1, f.Groups[AppFigures.Bands + "Accuracy sample [n]"]["$250K – $500K"]);
        Assert.Equal(1, f.Groups[AppFigures.Bands + "Budget accuracy, KOR method [r]"]["$250K – $500K"]);
    }

    [Fact]
    public void EveryGroupWritten_IsInTheGroupList()
    {
        var f = Read(out _);
        var listed = ProofRegistry.GroupList();
        Assert.Equal(29, f.Groups.Count);
        Assert.All(f.Groups.Keys, g => Assert.True(listed.ContainsKey(ProofRegistry.Pattern(g)), g));
    }
}
