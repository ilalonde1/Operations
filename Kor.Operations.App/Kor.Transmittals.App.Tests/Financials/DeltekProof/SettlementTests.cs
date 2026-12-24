#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using Kor.Operations.App.Tests.PMTools;
using Xunit;

namespace Kor.Operations.App.Tests.Financials.DeltekProof;

/// <summary>
/// The proof while Deltek is in use (Ian, 23 Dec: "It's a live actively used system"), offline, on made-up reads.
/// COVERS: the rule that settles a case (<see cref="Settlement"/>): a posting that touches no figure, one that touches it, a wrong app
/// figure with and without a posting, a figure that moves in every read, a grade saved in the middle, a part that fails; what the result
/// file says of each; which parts of the app are read again, and in which batches; how a moved table is named; and the list of GL lines
/// Deltek itself does not tie. The gate's half is ReleaseGateTests.
/// DOES NOT COVER: the live wiring beyond its order in the source (ProofRegistryTests); whether each part of the app really can be read
/// twice in one process; the time a read takes.
/// A same-class fault it would NOT catch: an app service that keeps an answer in memory between two reads of one run, so that a read
/// again returns the first figure (it would be refused, wrongly), or two postings that cancel out in a figure both sides show.
/// </summary>
public sealed class SettlementTests
{
    private const string G = "1 Overview / Hot list / Total Fees [$]", H = "4 Clients / Lifetime Fee [$]";
    private static readonly string[] Ledger = { "LedgerAP: 61 rows came, 0 went" };

    private static Figures F(params (string Group, double Value)[] rows)
    {
        var f = new Figures();
        foreach (var (g, v) in rows) f.One(g, v);
        return f;
    }

    private static Settlement.Reading Of(string g, double app, double before, double after, params string[] moved) => new(F((g, app)), F((g, before)), F((g, after)), moved);

    /// <summary>Settles made-up reads: the first, then one for each round. Returns how many rounds were read too.</summary>
    private static (Settlement S, int Rounds) Settle(Settlement.Reading first, params Settlement.Reading[] again)
    {
        var rounds = 0;
        var s = Settlement.RunAsync(first, (round, cases) =>
        {
            rounds++;
            Assert.Equal(rounds, round);
            return Task.FromResult<IReadOnlyList<Settlement.Batch>>(new[] { new Settlement.Batch(cases.ToHashSet(), again[round - 1]) });
        }, _ => null).GetAwaiter().GetResult();
        return (s, rounds);
    }

    private static void Is(Settlement s, string g, string result, string how, int rounds)
    {
        var c = DeltekProofResult.Judge(g, s);
        Assert.Equal((result, how, rounds), (c.Result, c.SettledBy, c.Rounds));
    }

    [Fact]
    public void APostingThatTouchesNoFigure_Passes_AndNothingIsReadAgain()
    {
        var (s, rounds) = Settle(Of(G, 5, 5, 5, Ledger));
        Assert.Equal(0, rounds);
        Is(s, G, DeltekProofResult.Matched, Settlement.FirstRead, 0);
        Assert.Equal(Ledger, s.Reads.Single().Moved);
    }

    [Fact]
    public void APostingThatTouchesTheFigure_IsSettledOnTheSecondRead_AndIsNeverAcceptedForEqualToOneOfTwo()
    {
        foreach (var app in new[] { 10.0, 12.0 })   // the app read before the posting, or after it: equal to one of the two values
        {
            var (s, rounds) = Settle(Of(G, app, 10, 12, Ledger), Of(G, 12, 12, 12));
            Assert.Equal(1, rounds);
            Is(s, G, DeltekProofResult.Matched, Settlement.ReadAgain, 1);
            Assert.Equal(12, s.App.Groups[G][""]);
            var why = DeltekProofResult.Judge(G, s).Why;
            Assert.Contains("Deltek 10 before and 12 after", why);
            Assert.Contains("LedgerAP: 61 rows came", why);
        }
        // a case beside it that did not move keeps its first read and is not read again
        var two = new Settlement.Reading(F((G, 10), (H, 7)), F((G, 10), (H, 7)), F((G, 12), (H, 7)), Ledger);
        var both = Settle(two, Of(G, 12, 12, 12)).S;
        Is(both, H, DeltekProofResult.Matched, Settlement.FirstRead, 0);
        Assert.Equal((2, 1), (both.Reads[0].CasesRead, both.Reads[0].CasesLeft));
    }

    [Fact]
    public void AWrongAppFigure_IsRefused_WithAndWithoutAPosting()
    {
        // nothing moved: read once more, and that is enough
        var (quiet, once) = Settle(Of(G, 11, 10, 10), Of(G, 11, 10, 10));
        Assert.Equal(1, once);
        Is(quiet, G, DeltekProofResult.Differs, Settlement.NotSettled, 1);
        // a posting elsewhere moves a table and not the figure: the same
        Is(Settle(Of(G, 11, 10, 10, Ledger), Of(G, 11, 10, 10, Ledger)).S, G, DeltekProofResult.Differs, Settlement.NotSettled, 1);
        // a posting moves the figure too: it is read three times and still refused
        var (posted, times) = Settle(Of(G, 11, 10, 12, Ledger), Of(G, 13, 12, 12), Of(G, 13, 12, 12), Of(G, 13, 12, 12));
        Assert.Equal(3, times);
        Is(posted, G, DeltekProofResult.Differs, Settlement.NotSettled, 3);
        Assert.Contains("app 13, Deltek 12, which did not move", DeltekProofResult.Judge(G, posted).Why);
    }

    /// <summary>Replaces "AFigureThatDidNotMoveAndDiffered_IsReadOnceMore_AndMayBeRight" (third review, P3.3): that a figure may be right on the
    /// second read is so only when something in Deltek moved meanwhile, which is then said. With nothing moved nothing explains it: refused.</summary>
    [Fact]
    public void ADifferenceThatVanishesWithNothingMoved_IsNotSettled()
    {
        var quiet = Settle(Of(G, 11, 10, 10), Of(G, 10, 10, 10)).S;
        Is(quiet, G, DeltekProofResult.Differs, Settlement.NotSettled, 1);
        Assert.Contains("the first read differed while nothing moved in Deltek, and read 1 again agreed", DeltekProofResult.Judge(G, quiet).Why);
        // a table moved, though not this figure: the app may have read in the middle of that posting
        Is(Settle(Of(G, 11, 10, 10, Ledger), Of(G, 10, 10, 10)).S, G, DeltekProofResult.Matched, Settlement.ReadAgain, 1);
        // it moved in the first read, and then differed in a quiet one
        Is(Settle(Of(G, 11, 10, 12, Ledger), Of(G, 13, 12, 12), Of(G, 12, 12, 12)).S, G, DeltekProofResult.Differs, Settlement.NotSettled, 2);
    }

    [Fact]
    public void AFigureThatMovesInEveryRead_IsRefused_EvenWhenItsLastValuesAreEqual()
    {
        var (s, rounds) = Settle(Of(G, 1, 1, 2, Ledger), Of(G, 2, 2, 3, Ledger), Of(G, 3, 3, 4, Ledger), Of(G, 5, 4, 5, Ledger));
        Assert.Equal(3, rounds);
        Assert.True(Figures.Compare(G, s.App, s.Own).Matches);   // app 5 = Deltek 5 as last read
        Assert.True(s.IsOpen(G));
        Is(s, G, DeltekProofResult.Differs, Settlement.NotSettled, 3);
        Assert.Contains("(the figure moved)", DeltekProofResult.Judge(G, s).Why);
        // settled on the last read allowed
        Is(Settle(Of(G, 1, 1, 2, Ledger), Of(G, 2, 2, 3, Ledger), Of(G, 3, 3, 4, Ledger), Of(G, 4, 4, 4)).S, G, DeltekProofResult.Matched, Settlement.ReadAgain, 3);
    }

    [Fact]
    public void AMoveInsideTheTolerance_IsAMove_AndAnotherOrderOfTheSameRowsIsNot()
    {
        const string shown = "2 Executive / firm-wide / Cash Position as shown [$0]";
        Is(Settle(Of(shown, 100, 100.1, 100.3, Ledger), Of(shown, 100, 100.3, 100.3)).S, shown, DeltekProofResult.Matched, Settlement.ReadAgain, 1);
        Assert.True(Settlement.Same(G, F((G, 0.1 + 0.2 + 0.3)), F((G, 0.3 + 0.2 + 0.1))));
        Assert.False(Settlement.Same(G, F((G, 1.00)), F((G, 1.001))));
        Assert.False(Settlement.Same(G, F((G, double.NaN)), F((G, 0))));
        Assert.True(Settlement.Same(G, F((G, double.NaN)), F((G, double.NaN))));
        Assert.False(Settlement.Same(G, F((G, 1)), new Figures()));
    }

    /// <summary>23 Dec, the second gate: an installed copy of the app saved this quarter's grades between the two sides' reads.</summary>
    [Fact]
    public void AGradeSavedInTheMiddle_IsSettledByReadingAgain_AndTheTableIsNamed()
    {
        const string e = "9 Analytics / Performance Summary / saved grades as shown, KOR rows [n]";
        static Figures Grade(string g) { var f = new Figures(); f.Text(e, "P0013 Status", g); return f; }
        var root = Directory.CreateTempSubdirectory("kor-settlement").FullName;
        try
        {
            string Raw(string name, params string[] rows)
            {
                var dir = Directory.CreateDirectory(Path.Combine(root, name)).FullName;
                File.WriteAllLines(Path.Combine(dir, "KorScores.tsv"), rows);
                File.WriteAllLines(Path.Combine(dir, "PR.tsv"), new[] { "1\tOne", "2\tTwo" }.OrderBy(_ => name.Length % 2 == 0 ? 1 : -1));
                File.WriteAllText(Path.Combine(dir, "app.txt"), name);   // not a raw table
                return dir;
            }
            var before = Raw("before", "P0013\t80\tB+", "P0020\t68\tC+");
            var other = Raw("reordered", "P0020\t68\tC+", "P0013\t80\tB+");
            var after = Raw("after", "P0013\t74\tB", "P0020\t68\tC+");
            Assert.Empty(RawDeltek.Moved(before, other));
            var moved = RawDeltek.Moved(before, after);
            Assert.Equal(new[] { "KorScores (the saved grades): 1 rows came, 1 went" }, moved);
            File.WriteAllText(Path.Combine(after, "fxrates.txt"), "S|read\n");
            Assert.Contains("fxrates (the US dollar rates): 1 rows came, 0 went", RawDeltek.Moved(before, after));
            // a row that is there twice and then once is a change
            Assert.Equal("0 rows came, 1 went", RawDeltek.Changed(new[] { "a", "a" }, new[] { "a" }));

            var s = Settle(new(Grade("B"), Grade("B+"), Grade("B"), moved), new Settlement.Reading(Grade("B"), Grade("B"), Grade("B"), Array.Empty<string>())).S;
            Is(s, e, DeltekProofResult.Matched, Settlement.ReadAgain, 1);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void ACaseWhoseDeltekSideIsZeroByRule_IsReadFurtherOnlyWhileItsTablesMove()
    {
        const string p = "1 Overview / project page / pages whose total differs from the Overview [n]";
        Is(Settle(Of(p, 1, 0, 0, Ledger), Of(p, 1, 0, 0, Ledger), Of(p, 0, 0, 0)).S, p, DeltekProofResult.Matched, Settlement.ReadAgain, 2);
        Is(Settle(Of(p, 1, 0, 0, Ledger), Of(p, 1, 0, 0, "KorScores (the saved grades): 1 rows came, 1 went")).S, p, DeltekProofResult.Differs, Settlement.NotSettled, 1);
        Assert.All(Settlement.ZeroByRule.Keys, k => Assert.Contains(k, ProofRegistry.GroupList().Keys));
    }

    [Fact]
    public async Task WhenAPartFails_NothingIsReadFurther_AndTheCaseIsRefused()
    {
        var failed = false;
        var reads = 0;
        var s = await Settlement.RunAsync(Of(G, 1, 1, 2, Ledger), (_, cases) =>
        {
            reads++;
            failed = true;   // the part that holds the case failed: the app's side has no such group
            return Task.FromResult<IReadOnlyList<Settlement.Batch>>(new[] { new Settlement.Batch(cases, new(new Figures(), F((G, 2)), F((G, 2)), Array.Empty<string>())) });
        }, _ => failed ? "a part of the app was not reached" : null);
        Assert.Equal(1, reads);
        Is(s, G, DeltekProofResult.NotReached, Settlement.NotSettled, 1);
        Assert.Contains("a part of the app was not reached", DeltekProofResult.Judge(G, s).Why);
        // a round that does not hold the case does not settle it
        var none = await Settlement.RunAsync(Of(G, 1, 1, 2, Ledger), (_, _) => Task.FromResult<IReadOnlyList<Settlement.Batch>>(Array.Empty<Settlement.Batch>()), _ => null);
        Is(none, G, DeltekProofResult.Differs, Settlement.NotSettled, 1);
    }

    [Fact]
    public void ACaseThatOnlyComesWithALaterRead_IsSettledOrRefused_NeverDropped()
    {
        var both = new Settlement.Reading(F((G, 2), (H, 7)), F((G, 2), (H, 7)), F((G, 2), (H, 7)), Array.Empty<string>());
        var s = Settle(Of(G, 1, 1, 2, Ledger), both, both).S;
        Is(s, H, DeltekProofResult.Matched, Settlement.ReadAgain, 2);
        Assert.Contains("came with read 1 again", DeltekProofResult.Judge(H, s).Why);
        var late = Settle(Of(G, 1, 1, 2, Ledger), Of(G, 2, 2, 3, Ledger), Of(G, 3, 3, 4, Ledger), both).S;
        Is(late, H, DeltekProofResult.Differs, Settlement.NotSettled, 3);
    }

    [Fact]
    public void ThePausedCollectionsCases_AreReadOnce_AndNothingElseIsExcused()
    {
        foreach (var p in Settlement.Paused)
        {
            var (s, rounds) = Settle(Of(p, 3, 2, 2, Ledger));
            Assert.Equal(0, rounds);
            Is(s, p, DeltekProofResult.Differs, Settlement.NotReadAgain, 0);
            Is(Settle(Of(p, 2, 2, 3, Ledger)).S, p, DeltekProofResult.Differs, Settlement.NotReadAgain, 0);   // equal to one of two values is not a match here either
            Is(Settle(Of(p, 2, 2, 2)).S, p, DeltekProofResult.Matched, Settlement.FirstRead, 0);
        }
        // the two names are the gate's two names
        var gate = File.ReadAllText(Path.Combine(XamlStaticResourceOrderTests.GetRepoRoot(), "Kor.Operations.Framework.Cli", "Program.ReleaseGate.cs"));
        var from = gate.IndexOf("PausedCollectionsCases = new[]", StringComparison.Ordinal);
        var named = gate[from..gate.IndexOf("};", from, StringComparison.Ordinal)].Split('"').Where((_, i) => i % 2 == 1).ToList();
        Assert.Equal(Settlement.Paused, named);
        foreach (var word in new[] { Settlement.FirstRead, Settlement.ReadAgain, Settlement.NotSettled, Settlement.NotReadAgain }) Assert.Contains($"= \"{word}\"", gate);
        Assert.Contains($"MostReadAgain = {Settlement.MaxRounds};", gate);
    }

    [Fact]
    public void AnEmptyGroup_IsNotNoneOnEitherSide_WhenTheRowsItIsDrawnFromWereNeverSettled()
    {
        const string e = "9 Analytics / Performance Summary / ", empty = e + "working, time corrections [h]", from = e + "working, hours on the job [h]";
        static Figures Side(double hours) { var f = F((from, hours)); f.Declare(empty); return f; }
        Settlement.Reading R(double app, double before, double after) => new(Side(app), Side(before), Side(after), Ledger);
        Is(Settle(R(1, 1, 1)).S, empty, DeltekProofResult.NoneOnEitherSide, Settlement.FirstRead, 0);
        var s = Settle(R(1, 1, 2), R(2, 2, 3), R(3, 3, 4), R(5, 4, 5)).S;
        Is(s, empty, DeltekProofResult.NotReached, Settlement.FirstRead, 0);
    }

    [Fact]
    public void TheResultFile_SaysHowTheReadWasSettled()
    {
        var path = Path.Combine(Path.GetTempPath(), "kor-proof-result-" + Guid.NewGuid().ToString("N") + ".json");
        JsonElement Written(DeltekProofResult r) { r.Write(path); return JsonDocument.Parse(File.ReadAllText(path)).RootElement.Clone(); }
        try
        {
            var before = Written(new DeltekProofResult(new Dictionary<string, int>()));
            Assert.Equal(3, before.GetProperty("schema").GetInt32());
            Assert.Equal(JsonValueKind.Null, before.GetProperty("settlement").ValueKind);   // nothing settled yet, and it says so
            var first = new Settlement.Reading(F((G, 10), (H, 7)), F((G, 10), (H, 7)), F((G, 12), (H, 7)), Ledger);
            var s = Settle(first, Of(G, 12, 12, 12)).S;
            var r = new DeltekProofResult(new Dictionary<string, int>()) { Settled = s };
            foreach (var g in new[] { G, H }) r.Add(DeltekProofResult.Judge(g, s));
            var root = Written(r);
            var settled = root.GetProperty("settlement");
            Assert.Equal((1, 0), (settled.GetProperty("readAgain").GetInt32(), settled.GetProperty("notSettled").GetInt32()));
            var reads = settled.GetProperty("reads").EnumerateArray().ToList();
            Assert.Equal(new[] { 0, 1 }, reads.Select(x => x.GetProperty("round").GetInt32()));
            Assert.Equal(Ledger[0], reads[0].GetProperty("tablesMoved")[0].GetString());
            Assert.Equal(0, reads[1].GetProperty("casesLeft").GetInt32());
            var row = root.GetProperty("cases").EnumerateArray().Single(c => c.GetProperty("group").GetString() == G);
            Assert.Equal((Settlement.ReadAgain, 1), (row.GetProperty("settledBy").GetString(), row.GetProperty("rounds").GetInt32()));
        }
        finally { File.Delete(path); }
    }

    // ---- which parts of the app are read again ----
    [Fact]
    public void OnlyThePartsThatHoldACase_AreReadAgain_WithWhatTheyNeed_InShortBatches()
    {
        var read = new Figures();
        void Part(string name, double seconds, params string[] groups)
        {
            read.Part = name;
            foreach (var g in groups) read.Put(g, name, 1.0);
            read.Parts.Add((name, seconds));
        }
        Part("snapshot Hot list", 5); Part("snapshot All active", 4);
        Part("Overview Hot list", 1, "a"); Part("Executive All active", 9, "b");
        Part("Collections picker (this branch's query)", 13, "c"); Part("Collections, the installed server", 31, "server");
        Part("Staff Utilization", 2, "d", "both"); Part("Staff calendar", 54, "e", "both"); Part("Project pages", 93, "f"); Part("BD client card", 214, "g");

        var one = Assert.Single(AppFigures.Batches(new[] { "a" }, read));
        Assert.Equal(new[] { "Overview Hot list", "snapshot Hot list" }, one.Parts.OrderBy(p => p, StringComparer.Ordinal));
        Assert.Contains("Staff Utilization", Assert.Single(AppFigures.Batches(new[] { "e" }, read)).Parts);                     // it takes the staff from that table
        Assert.Equal(new[] { "Staff Utilization", "Staff calendar" }, Assert.Single(AppFigures.Batches(new[] { "both" }, read)).Parts.OrderBy(p => p, StringComparer.Ordinal));   // two parts wrote it

        // 23 Dec, gate 5: two timesheet rows moved about 150 cases at once. Every part can be taken again, each case in one batch.
        var cases = new[] { "g", "f", "e", "d", "c", "b", "a", "both" };
        var all = AppFigures.Batches(cases, read);
        Assert.Equal(cases.OrderBy(c => c), all.SelectMany(b => b.Cases).OrderBy(c => c));
        Assert.Equal(read.Parts.Select(p => p.Name).Where(p => p != "Collections, the installed server").OrderBy(p => p), all.SelectMany(b => b.Parts).Distinct().OrderBy(p => p));
        Assert.Equal(4, all.Count);   // a, b and c together; the staff; the pages; the card
        Assert.Contains("snapshot Hot list", all.Single(b => b.Cases.Contains("f")).Parts);

        // a case the app's side never wrote: every part but the installed server
        var unknown = Assert.Single(AppFigures.Batches(new[] { "nobody's" }, read));
        Assert.Equal(read.Parts.Count - 1, unknown.Parts.Count);
        // a part that writes a case only on a later read is read again with it from then on
        var later = new Figures { Part = "BD client card" };
        later.Put("a", "x", 1.0);
        read.AddWriters(later);
        Assert.Contains("BD client card", AppFigures.Batches(new[] { "a" }, read).SelectMany(b => b.Parts));
    }

    /// <summary>A part renamed in the capture and not in what parts need would lose what it takes from another part.</summary>
    [Fact]
    public void EveryPartNamedInWhatPartsNeed_IsAPartOfTheCapture()
    {
        var source = File.ReadAllText(Path.Combine(XamlStaticResourceOrderTests.GetRepoRoot(), "Kor.Operations.App", "Kor.Transmittals.App.Tests", "Financials", "DeltekProof", "AppFigures.cs"));
        string Between(string from, string to) { var i = source.IndexOf(from, StringComparison.Ordinal); return source[i..source.IndexOf(to, i, StringComparison.Ordinal)]; }
        var needs = Between("private const string HotSnapshot", "        _ when part.Contains").Split('"').Where((_, i) => i % 2 == 1).ToList();
        var parts = Between("internal static async Task<Figures> CaptureAsync(", "\n    }").Split("await Part(").Skip(1).Select(p => p.Split('"')[1]).ToList();
        Assert.True(needs.Count >= 11 && parts.Count >= 20, $"{needs.Count} names, {parts.Count} parts");
        Assert.All(needs, n => Assert.True(parts.Contains(n) || parts.Contains(n.Replace("Hot list", "{scope}").Replace("All active", "{scope}")), n));
    }

    /// <summary>The project pages open windows on a UI thread of their own: a second read opens them on another, after the first is gone,
    /// with the application's resources. (The page itself reads Deltek, so a bare window stands in for it.)</summary>
    [Fact]
    public void AWindow_CanBeOpenedOnASecondUiThread_WithTheApplicationsResources()
    {
        for (var i = 0; i < 2; i++)
            UiThread.Run(_ =>
            {
                if (Application.Current is null) { var app = new Application(); app.ShutdownMode = ShutdownMode.OnExplicitShutdown; }
                if (!Application.Current!.Resources.Contains("UnpostedBillingCellStyle")) Application.Current.Resources.MergedDictionaries.Add(ProjectFinancialDetailWindowRenderTests.AppXamlResources());
                var w = new Window();
                Assert.NotNull(w.FindResource("UnpostedBillingCellStyle"));
                w.Close();
                return Task.CompletedTask;
            });
    }

    /// <summary>The lines the gate prints: every one either side leaves unexplained, by name with both amounts, from the settled pair.</summary>
    [Fact]
    public void TheGlLinesDeltekDoesNotTie_AreListedByName_WithBothSidesAmounts()
    {
        const string amount = "3 GL P&L / CAD / drill " + Independent.UnexplainedAmount;
        static Figures Lines(double ties, double doesNot) { var f = new Figures(); f.Put(amount, "10/202611", ties); f.Put(amount, "68/202611", doesNot); return f; }
        List<string> Listed(Figures app)
        {
            var r = new Settlement.Reading(app, Lines(0, 31.13), Lines(0, 31.13), Array.Empty<string>());
            return DeltekProofResult.Unexplained(Settle(r, r).S, c => c == "68" ? "Project Costing" : "Rent");
        }
        Assert.Equal(new[] { "CAD | line 68 Project Costing, 202611 | ledger rows less the posted line: app 31.13, Deltek 31.13" }, Listed(Lines(0, 31.13)));
        Assert.Contains("app 0.00, Deltek 31.13", Listed(Lines(0, 0)).Single());   // hidden by the app: still printed
        Assert.Equal(2, Listed(Lines(5, 31.13)).Count);                            // invented by the app: printed too
    }
}
