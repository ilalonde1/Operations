#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Kor.Operations.Financials;
using Kor.Operations.PMTools;
using Xunit;

namespace Kor.Operations.App.Tests.Financials.DeltekProof;

/// <summary>
/// Row 10574 (22 Dec 2026): the comparisons added for the figures the walk found with no comparison, on made-up rows, so that a
/// reader that breaks, an unregistered group or a reason with no figure behind it is found before a live run is spent.
/// COVERS: the group list holds every new group with the count the live run will see; the pure parts of both sides (the risk
/// word, the burn line, the dates of a drill list, the split with no US dollars; the colours' limits and the entries not yet
/// posted, the last one against the app's own rule on the same rows); the stated reasons.
/// DOES NOT COVER: any amount against Deltek, nor the readers that need a loaded screen (the scope buttons, the grid's colours,
/// the Workload rows, the clients): those run first in the live comparison of the release gate.
/// A same-class fault it would NOT catch: a figure on these screens that neither side reads.
/// </summary>
public sealed class Prove3OfflineTests
{
    /// <summary>The groups added, as patterns, with how many groups each stands for in a live run (scopes, companies).</summary>
    internal static readonly IReadOnlyDictionary<string, int> Added = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        ["1 Overview / {scope} / scope buttons, jobs counted [n]"] = 2,
        ["1 Overview / {scope} / labour code warning, shown or not [n]"] = 2,
        ["1 Overview / {scope} / grid Multiplier colour [n]"] = 2,
        ["1 Overview / {scope} / grid Margin colour [n]"] = 2,
        ["1 Overview / {scope} / grid row colour, delivery risk [n]"] = 2,
        ["1 Overview / project page / US dollars by year [$]"] = 1,
        ["1 Overview / project page / US dollars by year in CAD [$]"] = 1,
        ["2 Executive / {scope} / detail budget burn line share [%1]"] = 2,
        ["2 Executive / {scope} / detail budget burn line [n]"] = 2,
        ["2 Executive / {scope} / detail billings, US dollars by year [$]"] = 2,
        ["2 Executive / {scope} / detail billings, US dollars by year in CAD [$]"] = 2,
        ["3 Billed P&L / {org} / drill latest date [n]"] = 3,
        ["3 GL P&L / {org} / drill latest date [n]"] = 3,
        ["3 GL P&L / {org} / drill not yet posted, entries [n]"] = 3,
        ["4 Clients / grid Client name [n]"] = 1,
        ["4 Clients / clients not listed [n]"] = 1,
        ["4 Clients / client's US dollars by year [$]"] = 1,
        ["4 Clients / client's US dollars by year in CAD [$]"] = 1,
        ["8 Staff hours detail / 12 weeks / week Total [h]"] = 1,
        ["8 Workload Meeting / {scope} / job Delivery Risk [n]"] = 2,
        ["8 Workload Meeting / {scope} / job budget tooltip, how the budget was made [n]"] = 2,
        ["9 Analytics / Performance Summary / Draft share [r]"] = 1,
    };

    [Fact]
    public void EveryGroupAdded_IsInTheGroupList_WithItsCount()
    {
        var listed = ProofRegistry.GroupList();
        var missing = Added.Where(g => !listed.TryGetValue(g.Key, out var n) || n != g.Value).Select(g => $"{g.Value} | {g.Key}").ToList();
        Assert.True(missing.Count == 0, $"{missing.Count} of {Added.Count} groups of row 10574 are not in proof-groups.txt with their count:\n  " + string.Join("\n  ", missing));
    }

    [Fact]
    public void TheAppSidesReaders_WriteTheFiguresTheScreensShow()
    {
        var f = new Figures();
        // The delivery risk word, as the level both sides hold.
        Assert.Equal(new double[] { 0, 1, 2, 3, 4, -1 }, new[] { "Critical", "At Risk", "Watch", "High Confidence", "No budget", "anything else" }.Select(w => AppFigures.RiskLevel(w)).ToArray());

        // The line above the budget burn table, from the screen's own view model: 150 of 200 hours, one job past its budget.
        var rows = new[] { new KpiBudgetBurnRow("1", "One", "Ann", 90, 100, 0.9, 10), new KpiBudgetBurnRow("2", "Two", "Ann", 60, 100, 0.6, 40), new KpiBudgetBurnRow("3", "Three", "Ann", 0, 0, 0, -5) };
        var line = new MetricDetailVm(MetricKind.Alert, "Billing Lagging Burn", "", "", "", budgetBurnRows: rows).BudgetBurnSummaryText;
        const string e = "2 Executive / Hot list / detail ";
        AppFigures.BurnLine(f, e, line);
        Assert.Equal(0.75, f.Groups[e + "budget burn line share [%1]"]["Burn of listed projects"], 3);
        Assert.Equal(1, f.Groups[e + "budget burn line [n]"]["Over budget projects"]);
        var none = new Figures();
        AppFigures.BurnLine(none, e, "");   // the alert does not fire: no line
        Assert.True(double.IsNaN(none.Groups[e + "budget burn line share [%1]"]["Burn of listed projects"]));
        Assert.True(double.IsNaN(none.Groups[e + "budget burn line [n]"]["Over budget projects"]));

        // Jobs with no US dollars still give the row for all years, at 0.
        AppFigures.Split(f, e + "billings, ", "", null);
        AppFigures.Split(f, "1 Overview / project page / ", "30001/", null);
        AppFigures.Split(f, "4 Clients / client's ", "C1/", null);
        Assert.Equal(0, f.Groups["4 Clients / client's " + AppFigures.UsdByYear]["C1/" + AppFigures.AllYears]);
        Assert.Equal(0, f.Groups["1 Overview / project page / " + AppFigures.UsdByYearCad]["30001/" + AppFigures.AllYears]);

        // A drill list: the latest date of the listed rows of one document.
        const string d = "3 GL P&L / CAD / drill ";
        AppFigures.DrillDates(f, d, "10/202612", new (string, string, string, string, DateTime?)[]
        {
            ("AR", "INV1", "4000.00", "IN", new DateTime(2026, 12, 3)), ("AR", "INV1", "4000.00", "IN", new DateTime(2026, 12, 9)), ("AP", "V7", "6100.00", "AP", null),
        });
        Assert.Equal(20261209, f.Groups[d + "latest date [n]"]["10/202612/AR/INV1/4000.00/IN"]);
        Assert.True(double.IsNaN(f.Groups[d + "latest date [n]"]["10/202612/AP/V7/6100.00/AP"]));

        Prove1OfflineTests.AllListed(f);
    }

    /// <summary>The Workload reader on the window's own rows: the tooltip's sentence is read, not the count behind it (review 6665).</summary>
    [Fact]
    public void TheWorkloadReader_ReadsTheTooltipsOwnSentence_AndTheRiskWord()
    {
        var f = new Figures();
        const string w = "8 Workload Meeting / Hot list / ";
        AppFigures.Prove3Workload(f, w, new[]
        {
            PmProjectRow.FromProject(new FinancialsProjectRow { Wbs1 = "1", Fee = 100, EngBudget = 100, BudgetSource = BudgetSources.TargetRate }, 1.36),
            PmProjectRow.FromProject(new FinancialsProjectRow { Wbs1 = "2", Fee = 100, EngBudget = 100, BudgetSource = BudgetSources.Peers(5), BudgetPeerCount = 5 }, 1.36),
            PmProjectRow.FromProject(new FinancialsProjectRow { Wbs1 = "3", Fee = 100, EngBudget = 100, BudgetSource = "Formula" }, 1.36),
        });
        var how = f.Groups[w + "job budget tooltip, how the budget was made [n]"].Keys;
        Assert.Contains("1 = " + AppFigures.BudgetByTargetRate, how);
        Assert.Contains("2 = from similar jobs", how);
        Assert.Contains("3 = by the formula", how);
        Assert.Equal(3, f.Groups[w + "job Delivery Risk [n]"].Count);
        Assert.All(f.Groups[w + "job Delivery Risk [n]"].Values, v => Assert.InRange(v, 0, 4));   // each a word the reader knows, never -1
        Prove1OfflineTests.AllListed(f);
    }

    [Fact]
    public void TheIndependentSidesRules_HoldAtTheirLimits()
    {
        Assert.Equal(new[] { "NoData", "Critical", "AtRisk", "AtRisk", "Healthy" }, new[] { (100.0, 0.0), (199.0, 100.0), (200.0, 100.0), (299.0, 100.0), (300.0, 100.0) }.Select(x => Independent.MultiplierColour(x.Item1, x.Item2)).ToArray());
        Assert.Equal(new[] { "NoData", "Critical", "AtRisk", "AtRisk", "Healthy" }, new[] { (0.0, 0.5), (100.0, -0.01), (100.0, 0.0), (100.0, 0.0999), (100.0, 0.10) }.Select(x => Independent.MarginColour(x.Item1, x.Item2)).ToArray());
    }

    /// <summary>The entries not yet posted, both ways on the same rows: this side's rule against the app's own (GlProfitLossService.TieToPostedLine).</summary>
    [Theory]
    [InlineData(600, 0)]    // the entries add up to the posted line
    [InlineData(300, 2)]    // the posted line holds the runs before 101: two listed entries are later
    [InlineData(100, 3)]    // it holds run 96 only
    [InlineData(250, 0)]    // no run splits them so: unexplained, nothing is marked
    public void TheEntriesNotYetPosted_AreTheOnesTheScreenMarks(int postedLine, int later)
    {
        GlProfitLossService.LedgerTransactionDrilldownRow Row(string doc, int run, decimal amount) => new("AR", 202612, null, doc, "Client", "4000.00", "IN", "", amount, 1) { PostSeq = run };
        var rows = new[] { Row("A", 96, 100), Row("B", 100, 200), Row("C", 101, 250), Row("D", 103, 50) };
        var own = Independent.LaterEntries(rows.Select(r => (string.Join("|", r.Source, r.DocumentNo, r.Counterparty, r.Account, r.TransType, "CAD", r.PostSeq), r.PostSeq, r.Amount)).ToList(), postedLine);
        Assert.Equal(later, own);
        Assert.Equal(GlProfitLossService.TieToPostedLine(rows, postedLine).NotYetPostedRows, own);
    }

    [Fact]
    public void EveryStatedReason_NamesABindingStillOnItsScreen_AndSaysWhyInWords()
    {
        var root = XamlStaticResourceOrderTests.GetRepoRoot();
        foreach (var (key, why) in ScreenFigureReasons.Reasons)
        {
            var at = key.LastIndexOf(':');
            var xaml = File.ReadAllText(Path.Combine(root, "Kor.Operations.App", key[..at]));
            Assert.True(xaml.Contains("{Binding " + key[(at + 1)..], StringComparison.Ordinal), key + ": the screen no longer shows it; take the reason away");
            Assert.True(why.Trim().Length > 40 && why.TrimEnd().EndsWith('.'), key + ": a reason in a sentence");
            Assert.DoesNotContain(key[(at + 1)..], FinancialMetricDefinitions.Definitions.Keys);   // a dictionary key is filed in ProofRegistry, not here
        }
        Assert.Equal(3, ScreenFigureReasons.Reasons.Count);
    }
}
