using System.Reflection;
using System.Text.Json;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Start;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// Board-waits contract: literal parsing, all-target evaluation, git's three outcomes, privacy and whole-row budgets.
/// Does not judge prose meaning, delivery quality, or waits in What/Budget. Same-class miss: the wrong dependency id
/// can be syntactically valid and already done. Reflection keeps commit A runnable (assertion-red) before the API exists.
/// </summary>
public class BoardWaitTests
{
    private static readonly DateTime Now = new(2026, 11, 30, 21, 0, 0);
    private static BoardRow Row(int id, string? wait, string owner = "Framework") =>
        new(id, owner, "blocked", null, "[test] work", "evidence", null, wait, "10 min");
    private static BoardState State(params BoardRow[] rows) =>
        new(new[] { "Framework" }, rows, false, Array.Empty<OwedRow>(), "live", Array.Empty<GuardRow>(), "live");

    private static object Call(string method, params object?[] args)
    {
        var type = typeof(BoardState).Assembly.GetType("Kor.Operations.Framework.Start.BoardWaits");
        Assert.True(type is not null, "BoardWaits is missing: the baseline never checks BlockedOn");
        return type!.GetMethod(method, BindingFlags.Public | BindingFlags.Static)!.Invoke(null, args)!;
    }

    private static JsonElement Parse(string? text, int self = 9000) =>
        JsonSerializer.SerializeToElement(Call("Parse", text, self));

    private static BoardState Check(BoardState board, IReadOnlyDictionary<int, (string State, string? Date)>? rows = null,
                                    IReadOnlyDictionary<string, string>? dirs = null, TimeSpan? budget = null) =>
        (BoardState)Call("Check", board, rows ?? new Dictionary<int, (string, string?)>(),
                        dirs ?? new Dictionary<string, string>(), budget ?? TimeSpan.FromSeconds(2));

    private static string Render(BoardState board, int? budget = null) => BoardRender.Render(board, Now, budget, "cmd");
    private static string Top(string text) => text.Split("open row(s).", StringSplitOptions.None)[0];

    [Theory]
    [InlineData("row 1390 (v6 after ...)", new[] { 1390 })]
    [InlineData("rows 1600 and 1599", new[] { 1600, 1599 })]
    [InlineData("row 2087 (port g4 ...) ... rows 2099/2110", new[] { 2087, 2099, 2110 })]
    [InlineData("The next FileSync deploy (with row 8519, ...)", new[] { 8519 })]
    [InlineData("Ian says the password manager is ready", new int[0])]
    [InlineData("ROW #1390, row 1390 and 1600", new[] { 1390, 1600 })]
    [InlineData("row 99, row 123abc, row 99999999999, 1569, next after 1234", new int[0])]
    public void ParserKeepsOnlyExplicitRowReferences(string text, int[] expected) =>
        Assert.Equal(expected, Parse(text).EnumerateArray().Select(t => t.GetProperty("RowId").GetInt32()).ToArray());

    [Fact]
    public void ParserRequiresAnExplicitRepoAndSafeCommitAndRef()
    {
        var targets = Parse("git:KOR.Drafter:abcdef123@origin/develop git:abcdef1@main commit abcdef1 on main");
        var target = Assert.Single(targets.EnumerateArray());
        Assert.Equal("KOR.Drafter", target.GetProperty("Repo").GetString());
        Assert.Equal("abcdef123", target.GetProperty("Sha").GetString());
        Assert.Equal("origin/develop", target.GetProperty("Ref").GetString());
        Assert.Empty(Parse("git:repo:abcdef@main git:repo:abcdef1@--all git:../repo:abcdef1@main").EnumerateArray());
    }

    [Fact]
    public void AllTargetsMustBeDoneOrDroppedAndOnlyIdsStatesAndDatesAreShown()
    {
        var s = Check(State(Row(1000, "rows 1600 and 1599")), new Dictionary<int, (string, string?)>
        { [1600] = ("done", "2026-11-28"), [1599] = ("dropped", null) });
        var top = Top(Render(s));
        Assert.Contains("UNBLOCKED (1):", top);
        Assert.Contains("row 1000 waits on row 1600 (1600 done 2026-11-28)", top);
        Assert.Contains("1599 dropped date unknown", top);
        Assert.Contains("WAIT AS PROSE (0):", top);
    }

    [Theory]
    [InlineData("open")]
    [InlineData("doing")]
    [InlineData("blocked")]
    public void OneMetAndOneUnmetAppearsInNeitherBlock(string state)
    {
        var top = Top(Render(Check(State(Row(1000, "rows 1600 and 1599")), new Dictionary<int, (string, string?)>
        { [1600] = ("done", "2026-11-28"), [1599] = (state, null) })));
        Assert.Contains("UNBLOCKED (0):", top);
        Assert.Contains("WAIT AS PROSE (0):", top);
        Assert.DoesNotContain("row 1000", top);
    }

    [Fact]
    public void ProseIsClippedToEightyAndEmptyBlockedOnIsNotAWait()
    {
        var top = Top(Render(Check(State(Row(1000, new string('p', 120)), Row(1001, null), Row(1002, "  ")))));
        Assert.Contains("WAIT AS PROSE (1):", top);
        Assert.Contains("row 1000 " + new string('p', 80) + "...", top);
        Assert.DoesNotContain(new string('p', 81), top);
    }

    [Fact]
    public void SelfReferenceIsNotATargetAndOtherReferencesSurvive()
    {
        Assert.Empty(Parse("row #1000", 1000).EnumerateArray());
        var target = Assert.Single(Parse("rows 1000 and 1390", 1000).EnumerateArray());
        Assert.Equal(1390, target.GetProperty("RowId").GetInt32());
        Assert.Contains("WAIT AS PROSE (1):", Top(Render(Check(State(Row(1000, "row 1000"))))));
    }

    [Fact]
    public void NoGitTargetNeverRunsGit()
    {
        Git.TestRunner.Value = (_, _, _) => throw new InvalidOperationException("no git was requested");
        try { Assert.Contains("WAIT AS PROSE (1):", Top(Render(Check(State(Row(1000, "human decision")))))); }
        finally { Git.TestRunner.Value = null; }
    }

    [Fact]
    public void MixedTargetsRequireBothAndRepeatedGitTargetIsReadOnce()
    {
        var calls = 0;
        Git.TestRunner.Value = (_, _, _) => { calls++; return new Git.Result(0, "", false); };
        try
        {
            var s = Check(State(Row(1000, "row 1390 and git:repo:abcdef1@main"), Row(1001, "git:repo:abcdef1@main")),
                new Dictionary<int, (string, string?)> { [1390] = ("open", null) }, new Dictionary<string, string> { ["repo"] = "repo" });
            Assert.Equal(1, calls);
            var top = Top(Render(s));
            Assert.Contains("UNBLOCKED (1):", top);
            Assert.DoesNotContain("row 1000", top);
            Assert.Contains("row 1001 waits on git:repo:abcdef1@main", top);
        }
        finally { Git.TestRunner.Value = null; }
    }

    [Fact]
    public void OwnerTagFilterAlsoFiltersTheWaitResults()
    {
        var s = Check(State(Row(1000, "human decision"), Row(1001, "human decision") with { What = "[other]" }));
        var top = Top(Render(s.FilterByTag("test")));
        Assert.Contains("WAIT AS PROSE (1):", top);
        Assert.Contains("row 1000", top);
        Assert.DoesNotContain("row 1001", top);
    }

    [Theory]
    [InlineData(true, null, "timeout")]
    [InlineData(false, 128, "exit 128")]
    [InlineData(false, null, "git did not run")]
    public void GitFailureIsVisibleButNeverCountedAsUnblocked(bool expired, int? exit, string why)
    {
        Git.TestRunner.Value = (_, timeout, args) =>
        {
            Assert.InRange(timeout.TotalMilliseconds, 1, 2000);
            Assert.Equal(new[] { "merge-base", "--is-ancestor", "abcdef1", "main" }, args);
            return new Git.Result(exit, "", expired);
        };
        try
        {
            var s = Check(State(Row(1000, "git:repo:abcdef1@main")), dirs: new Dictionary<string, string> { ["repo"] = "repo" });
            foreach (var budget in new int?[] { null, 900 })
            {
                var top = Top(Render(s, budget));
                Assert.Contains("UNBLOCKED (0):", top);
                Assert.Contains($"row 1000 (git: could not check - {why})", top);
            }
        }
        finally { Git.TestRunner.Value = null; }
    }

    [Fact]
    public void MissingRepoAndExpiredBudgetAreNotSuccessfulOrSilent()
    {
        var board = State(Row(1000, "git:repo:abcdef1@main"));
        Assert.Contains("git: could not check - repo not found", Top(Render(Check(board))));
        Git.TestRunner.Value = (_, _, _) => throw new InvalidOperationException("budget already expired");
        try
        {
            Assert.Contains("git: could not check - deadline reached", Top(Render(Check(board,
                dirs: new Dictionary<string, string> { ["repo"] = "repo" }, budget: TimeSpan.Zero))));
        }
        finally { Git.TestRunner.Value = null; }
    }

    [Fact]
    public void RealGitAncestorAndNonAncestorAreDistinguished()
    {
        var root = Path.Combine(Path.GetTempPath(), $"kor-board-waits-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        string G(params string[] args) => Git.Run(root, TimeSpan.FromSeconds(10),
            new[] { "-c", "core.hooksPath=" + Path.Combine(root, "no-hooks"), "-c", "commit.gpgsign=false",
                    "-c", "user.name=board-waits", "-c", "user.email=board-waits@test" }.Concat(args).ToArray())
            ?? throw new InvalidOperationException("throwaway git failed");
        try
        {
            G("init", "-q", "-b", "main");
            G("commit", "--allow-empty", "-qm", "one");
            var first = G("rev-parse", "HEAD").Trim();
            G("branch", "old");
            G("commit", "--allow-empty", "-qm", "two");
            var second = G("rev-parse", "HEAD").Trim();
            var dirs = new Dictionary<string, string> { ["repo"] = root };
            Assert.Contains("UNBLOCKED (1):", Top(Render(Check(State(Row(1000, $"git:repo:{first}@main")), dirs: dirs))));
            Assert.Contains("UNBLOCKED (0):", Top(Render(Check(State(Row(1000, $"git:repo:{second}@old")), dirs: dirs))));
        }
        finally
        {
            foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)) File.SetAttributes(file, FileAttributes.Normal);
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void MissingRowIsUnknownAndCannotUnblock()
    {
        var top = Top(Render(Check(State(Row(1000, "row 9999")))));
        Assert.Contains("UNBLOCKED (0):", top);
        Assert.Contains("row 9999: could not check - not found", top);
        Assert.Contains("WAIT AS PROSE (0):", top);
    }

    [Fact]
    public void TagOnlyWaitBlocksNeverAddOwnerNamesAndFilterOutOtherTags()
    {
        var rows = new[] { Row(1000, "row 1390", "Hidden Owner"), Row(1001, "human decision", "Other Owner"),
                          Row(1002, "human decision", "Hidden Owner") with { What = "[other]" } };
        var s = Check(BoardState.TagOnly(rows, "test"), new Dictionary<int, (string, string?)> { [1390] = ("done", "2026-11-28") });
        foreach (var budget in new int?[] { null, 1200 })
        {
            var text = Render(s, budget);
            Assert.DoesNotContain("Hidden Owner", text);
            Assert.DoesNotContain("Other Owner", text);
            Assert.DoesNotContain("1002", text);
            Assert.Contains("UNBLOCKED (1):", text);
            Assert.Contains("WAIT AS PROSE (1):", text);
        }
    }

    [Fact]
    public void TopBlocksShareTheCapAndCompactKeepsEveryBoardRowPlusBothCounts()
    {
        var rows = Enumerable.Range(1000, 70).Select(i => Row(i, i % 2 == 0 ? "row 1390" : new string('p', 120))
            with { What = new string('w', 160), DoneWhen = new string('d', 100) }).ToArray();
        var s = Check(State(rows), new Dictionary<int, (string, string?)> { [1390] = ("done", "2026-11-28") });
        var full = Render(s);
        var blocks = full[full.IndexOf("UNBLOCKED", StringComparison.Ordinal)..full.IndexOf("70 open row(s).", StringComparison.Ordinal)];
        Assert.True(PyText.Len(blocks.TrimEnd()) <= BoardRender.OwedMax);
        var compact = Render(s, 4000);
        Assert.True(PyText.Len(compact) <= 4000, compact);
        Assert.Contains("COMPACT", compact);
        Assert.Contains("UNBLOCKED (35):", compact);
        Assert.Contains("WAIT AS PROSE (35):", compact);
        Assert.DoesNotContain("pppp", Top(compact));
        Assert.DoesNotContain("waits on", Top(compact));
        foreach (var row in rows) Assert.Contains($"- row {row.Id} ", compact);
    }

    [Fact]
    public void TopAndTailAreBothDeductedWhenRowsJustExceedTheBudget()
    {
        var s = Check(State(Row(1000, "human decision") with { What = new string('w', 300) }, Row(1001, "row 1390")),
            new Dictionary<int, (string, string?)> { [1390] = ("done", "2026-11-28") }) with { PlanLines = new[] { "PLAN " + new string('p', 300) } };
        var budget = PyText.Len(Render(s)) - 1;
        var text = Render(s, budget);
        Assert.True(PyText.Len(text) <= budget);
        Assert.Contains("COMPACT", text);
        Assert.Contains("- row 1000 ", text);
        Assert.Contains("- row 1001 ", text);
        Assert.EndsWith(s.PlanLines[0], text);
    }
}

public class BoardWaitLiveTests
{
    [Fact]
    public void NamedRowsAreReadOnTheExistingTransactionWithoutTheirOwnerOrWhat()
    {
        using var db = BrainDb.OpenRolledBack(KorStandardsConnection.Login.Board);
        var tag = "wait-test-" + Guid.NewGuid().ToString("N");
        int Insert(string what, string state, string? wait)
        {
            using var c = db.Command("INSERT INTO oversight.Commitment (Owner, What, DoneWhen, State, BlockedOn, Budget, Evidence, ClosedAtUtc, RecordedBy) " +
                "VALUES (N'Other private owner', @what, N'proof', @state, @wait, N'1 min', N'test proof', '2026-11-28', N'BoardWaitLiveTests'); SELECT CAST(SCOPE_IDENTITY() AS int)");
            c.Parameters.AddWithValue("@what", what);
            c.Parameters.AddWithValue("@state", state);
            c.Parameters.AddWithValue("@wait", (object?)wait ?? DBNull.Value);
            return (int)c.ExecuteScalar()!;
        }
        var first = Insert("Private target title", "done", null);
        var second = Insert("Another private title", "dropped", null);
        var waiter = Insert($"[{tag}] work", "blocked", $"rows {first} and {second}");
        // These uncommitted rows are visible only on this transaction. Reading target states on a new connection fails.
        var s = BoardState.LoadTagged(db, tag);
        var text = BoardRender.Render(s, DateTime.Now, null, "cmd");
        Assert.Contains("UNBLOCKED (1):", text);
        Assert.Contains($"row {waiter} waits on row {first} ({first} done 2026-11-28) and row {second} ({second} dropped 2026-11-28)", text);
        Assert.DoesNotContain("Other private owner", text);
        Assert.DoesNotContain("Private target title", text);
        Assert.DoesNotContain("Another private title", text);
    }

    [Fact]
    public void RepoDiscoveryAlsoUsesTheRemainingBoardBudget()
    {
        using var db = BrainDb.OpenRead(KorStandardsConnection.Login.Board, snapshot: true);
        var row = new BoardRow(1000, "irrelevant owner", "blocked", null, "work", "proof", null, "git:repo:abcdef1@main", null);
        var state = new BoardState(new[] { "irrelevant owner" }, new[] { row }, false,
            Array.Empty<OwedRow>(), "live", Array.Empty<GuardRow>(), "live");
        var calls = 0;
        Git.TestRunner.Value = (_, timeout, args) =>
        {
            calls++;
            Assert.InRange(timeout.TotalMilliseconds, 1, 100);
            Assert.Equal(new[] { "rev-parse", "--show-toplevel" }, args);
            return new Git.Result(null, null, true);
        };
        try
        {
            var s = BoardWaits.Read(db, state, () => TimeSpan.FromMilliseconds(100), Path.GetTempPath());
            Assert.Equal(1, calls);
            Assert.Contains("git: could not check - repo discovery timeout", BoardRender.Render(s, DateTime.Now, null, "cmd"));
            Assert.Contains("UNBLOCKED (0):", BoardRender.Render(s, DateTime.Now, null, "cmd"));
        }
        finally { Git.TestRunner.Value = null; }
    }

    [Fact]
    public void AProseBlockedRowIsListedAsWaitAsProseOnTheLiveRead()
    {
        using var db = BrainDb.OpenRolledBack(KorStandardsConnection.Login.Board);
        var tag = "wait-test-" + Guid.NewGuid().ToString("N");
        var owner = "wait-owner-" + tag;
        const string wait = "waits for Ian's answer on CODEX-PROOF-TO-CLOSE";
        int waiter;
        using (var c = db.Command("INSERT INTO oversight.Commitment (Owner, What, DoneWhen, State, BlockedOn, Budget, Evidence, ClosedAtUtc, RecordedBy) " +
            "VALUES (@owner, @what, N'proof', N'blocked', @wait, N'1 min', N'test proof', NULL, N'BoardWaitLiveTests'); SELECT CAST(SCOPE_IDENTITY() AS int)"))
        {
            c.Parameters.AddWithValue("@owner", owner);
            c.Parameters.AddWithValue("@what", $"[{tag}] work");
            c.Parameters.AddWithValue("@wait", wait);
            waiter = (int)c.ExecuteScalar()!;
        }

        // Both live paths must see this fixture on the caller's uncommitted transaction.
        foreach (var s in new[] { BoardState.LoadTagged(db, tag), BoardState.Load(db, new[] { owner }, true) })
        {
            var row = Assert.Single(s.Rows);
            Assert.Equal(waiter, row.Id);
            Assert.Equal("blocked", row.State);
            Assert.Equal(wait, row.BlockedOn);
            var text = BoardRender.Render(s, DateTime.Now, null, "cmd");
            Assert.Contains("UNBLOCKED (0):", text);
            var start = text.IndexOf("WAIT AS PROSE (1):", StringComparison.Ordinal);
            Assert.True(start >= 0, "the fixture must be counted under WAIT AS PROSE");
            var end = text.IndexOf("open row(s).", start, StringComparison.Ordinal);
            Assert.True(end > start, "WAIT AS PROSE must precede the board rows");
            Assert.Contains($"row {waiter} {wait}", text[start..end]);
        }
    }

    [Fact]
    public void FrameworkRow2471IsProseOnTheLiveRead()
    {
        var s = BrainDb.Read(KorStandardsConnection.Login.Board, db => BoardState.Load(db, new[] { "Framework" }, true));
        Assert.Contains(s.Rows, r => r.Id == 2471 && r.BlockedOn!.Contains("CODEX-PROOF-TO-CLOSE", StringComparison.Ordinal));
        var text = BoardRender.Render(s, DateTime.Now, null, "cmd");
        var start = text.IndexOf("WAIT AS PROSE (", StringComparison.Ordinal);
        Assert.True(start >= 0, "baseline lacks WAIT AS PROSE");
        var top = text[start..text.IndexOf("open row(s).", StringComparison.Ordinal)];
        Assert.Contains("row 2471 ", top);
    }
}
