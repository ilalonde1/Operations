#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Kor.Operations.Financials;
using Xunit;

namespace Kor.Operations.App.Tests.Financials.DeltekProof;

/// <summary>
/// The GL lines Deltek itself does not tie (gate 5, 23 Dec: "Project Costing - Internal", whose timesheet amounts in the GL summary are
/// not the ledgers'). Until then the independent side wrote a constant 0 for how many there are; it now works each one out from the raw
/// rows. COVERS, on made-up rows: a line that ties whole, one that ties at an earlier posting run, one that ties at none; an app that hides
/// one, invents one, or has the right count on the wrong line; this side's rule against the app's own at many posted amounts.
/// DOES NOT COVER: which accounts a line holds, or the live rows. A same-class fault it would NOT catch: a posted line that equals its
/// ledger rows up to a run by chance, which both sides read as explained.
/// </summary>
public sealed class GlTiesTests
{
    private static GlProfitLossService.LedgerTransactionDrilldownRow Row(string doc, int run, decimal amount) => new("Misc", 202611, null, doc, "", "6000.00", "TS", "", amount, 1) { PostSeq = run };

    [Fact]
    public void ALineNoPostingRunExplains_IsWorkedOutOnBothSides_AndAnAppThatHidesOrInventsOneDiffers()
    {
        const string p = "3 GL P&L / CAD / drill ", amount = p + Independent.UnexplainedAmount, count = p + Independent.UnexplainedCount;
        var rows = new[] { Row("A", 96, 100m), Row("B", 100, 200m), Row("C", 101, 250m) };
        var posted = new (string Line, decimal Posted)[] { ("10/202611", 550m), ("20/202611", 300m), ("30/202611", 0m), ("68/202611", 518.87m) };   // whole; up to run 100; before the first run; not at all
        var own = new Figures();
        Independent.Ties(own, p, posted.Select(l => (l.Line, (IReadOnlyList<(int, decimal)>)rows.Select(r => (r.PostSeq, r.Amount)).ToList(), l.Posted)));
        Assert.Equal(new[] { 0, 0, 0, 31.13 }, posted.Select(l => Math.Round(own.Groups[amount][l.Line], 2)));
        Assert.Equal(1, own.Groups[count][""]);

        string Judged(string group, Func<string, decimal, decimal> shown)
        {
            var app = new Figures();
            AppFigures.Ties(app, p, posted.Select(l => (l.Line, GlProfitLossService.TieToPostedLine(rows, shown(l.Line, l.Posted)))).ToList());
            return DeltekProofResult.Judge(group, app, own).Result;
        }
        decimal Hides(string line, decimal v) => line.StartsWith("68", StringComparison.Ordinal) ? 550m : v;
        decimal Invents(string line, decimal v) => line.StartsWith("10", StringComparison.Ordinal) ? 518.87m : v;
        foreach (var group in new[] { amount, count })
        {
            Assert.Equal(DeltekProofResult.Matched, Judged(group, (_, v) => v));
            Assert.Equal(DeltekProofResult.Differs, Judged(group, Hides));
            Assert.Equal(DeltekProofResult.Differs, Judged(group, Invents));
        }
        // the right count on the wrong line: the count alone would pass
        Assert.Equal(DeltekProofResult.Matched, Judged(count, (line, v) => Invents(line, Hides(line, v))));
        Assert.Equal(DeltekProofResult.Differs, Judged(amount, (line, v) => Invents(line, Hides(line, v))));
        Prove1OfflineTests.AllListed(own);
    }

    [Fact]
    public void BothSidesRules_AgreeOnWhatIsExplained()
    {
        var rows = new[] { Row("A", 103, 50m), Row("B", 96, 100m), Row("C", 100, -100m), Row("D", 101, 250m), Row("E", 101, 0.004m) };
        for (var posted = -150m; posted <= 450m; posted += 12.5m)
            foreach (var by in new[] { 0m, 0.009m, 0.011m })
            {
                var tie = GlProfitLossService.TieToPostedLine(rows, posted + by);
                Assert.Equal(tie.Explained ? 0m : tie.LedgerTotal - tie.PostedLine, Independent.Unexplained(rows.Select(r => (r.PostSeq, r.Amount)).ToList(), posted + by));
            }
    }
}
