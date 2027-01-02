using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Kor.Operations.Framework.Board;
using Kor.Operations.Framework.Cli;
using Kor.Operations.Framework.PlanReview;
using Xunit;
using Xunit.Abstractions;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// <c>kor plan-review</c>: the one refusal (<see cref="PlanReviewGate"/>), the reviewer and accept (<see cref="Reviewer"/>). What is left
/// of Framework tools/plan_review_guard_test.py's cases (ported 14 Dec, #153082) after 31 Dec, when Ian cut plan review to one check
/// (#168665); the cases keep the Python's names. Fixtures/plan-review: two real reviewer answers.
/// Runs in the LiveDb collection (one class at a time) because it sets PLAN_REVIEW_DIR and CLAUDE_CODE_SESSION_ID.
/// DOES NOT COVER: a live claude -p reviewer (the review section uses a stand-in process; the live call is the DONE report's).
/// </summary>
[Collection(LiveDb.Name)]
public sealed class PlanReviewPortTests : IDisposable
{
    private readonly ITestOutputHelper _out;
    private readonly string _store;
    private readonly string? _oldStore = Environment.GetEnvironmentVariable("PLAN_REVIEW_DIR");
    private readonly string? _oldSession = Environment.GetEnvironmentVariable("CLAUDE_CODE_SESSION_ID");
    private readonly List<string> _fails = new();
    private int _ran;
    private static readonly string Fx = Path.Combine(AppContext.BaseDirectory, "Fixtures", "plan-review");

    private const string Cost = "Cost: about 20 min, 1 Codex run\nScope: 3 items, counted.\nProgress: one line per item.";
    private const string BriefText = "You are JM-R40. Wire each of the 18 verbs into send-set.ps1 and add a string-grep test.\n" + Cost;

    public PlanReviewPortTests(ITestOutputHelper output)
    {
        _out = output;
        _store = Path.Combine(Path.GetTempPath(), "plan-review-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_store);
        Environment.SetEnvironmentVariable("PLAN_REVIEW_DIR", _store);
        Environment.SetEnvironmentVariable("CLAUDE_CODE_SESSION_ID", null);
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("PLAN_REVIEW_DIR", _oldStore);
        Environment.SetEnvironmentVariable("CLAUDE_CODE_SESSION_ID", _oldSession);
        try { Directory.Delete(_store, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    // ---- helpers ------------------------------------------------------------------------------------------------
    private static JsonElement J(object o) => JsonSerializer.SerializeToElement(o);
    private static JsonElement Agent(string prompt, string kind = "general-purpose") => J(new { tool_name = "Agent", tool_input = new { prompt, subagent_type = kind } });
    private static JsonElement Msg(string to, string m) => J(new { tool_name = "SendMessage", tool_input = new { to, message = m } });

    private void Store(string text, string verdictLine) =>
        File.WriteAllText(Path.Combine(_store, BoardReview.TextSha(text) + ".txt"), "(1) ...\n(2) ...\n" + verdictLine + "\n", new UTF8Encoding(false));

    private void Case(string name, JsonElement payload, string want)
    {
        _ran++;
        string? why;
        try { why = PlanReviewGate.Decide(payload, facts: WriteLockTests.NobodyThere); }
        catch (Exception e) { _fails.Add($"{name}: threw {e.GetType().Name}: {e.Message}"); return; }
        var got = why is null ? "allow" : "deny";
        if (got != want) _fails.Add($"{name}: want {want}, got {got} ({(why ?? "")[..Math.Min(200, (why ?? "").Length)]})");
    }

    private void Check(string name, bool ok)
    {
        _ran++;
        if (!ok) _fails.Add(name);
    }

    private void Done(string section)
    {
        _out.WriteLine($"{section}: {_ran - _fails.Count} of {_ran} cases as wanted");
        Assert.True(_fails.Count == 0, $"{section}: {_ran - _fails.Count} of {_ran}\n" + string.Join("\n", _fails));
    }

    /// <summary>The CLI hook end to end: the deny reason, or null on allow.</summary>
    private static string? CliHook(string json, IDictionary<string, string?>? env = null)
    {
        var old = new Dictionary<string, string?>();
        foreach (var kv in env ?? new Dictionary<string, string?>()) { old[kv.Key] = Environment.GetEnvironmentVariable(kv.Key); Environment.SetEnvironmentVariable(kv.Key, kv.Value); }
        try
        {
            var o = new StringWriter();
            var log = Path.Combine(Path.GetTempPath(), "kor-test-planreview-" + Guid.NewGuid().ToString("N") + ".log");
            Assert.Equal(0, Program.Run(new[] { "plan-review", "--hook", "--no-log" }, () => json, o, new StringWriter(), log));
            var text = o.ToString().Trim();
            if (text.Length == 0) return null;
            using var d = JsonDocument.Parse(text);
            var h = d.RootElement.GetProperty("hookSpecificOutput");
            return h.TryGetProperty("permissionDecision", out var p) && p.GetString() == "deny" ? h.GetProperty("permissionDecisionReason").GetString() : null;
        }
        finally { foreach (var kv in old) Environment.SetEnvironmentVariable(kv.Key, kv.Value); }
    }

    // ---- the one refusal ----------------------------------------------------------------------------------------------
    [Fact]
    public void Section01_ABriefPassesOnItsExactTextsGo()
    {
        Case("1 unreviewed brief refused", Agent(BriefText), "deny");
        Store(BriefText, "VERDICT: CHANGE - put the checks inside the precheck gate");
        Case("2 CHANGE refused", Agent(BriefText), "deny");
        var good = "You are JM-R40. Put the checks inside model-audit, called by the send gate.\n" + Cost;
        Store(good, "VERDICT: GO");
        Case("3 GO passes", Agent(good), "allow");
        Case("4 edited after GO refused", Agent(good + " Also add a new verb."), "deny");
        Case("4a one word changed after GO refused", Agent(good.Replace("send gate", "publish gate")), "deny");
        Case("5 whitespace change keeps GO", Agent("You are JM-R40.   Put the checks inside model-audit,\ncalled by the send gate.\n" + Cost), "allow");
        foreach (var kind in new[] { "Explore", "claude-code-guide", "statusline-setup", "web-fetch" }) Case($"6 {kind} passes", Agent("find X", kind), "allow");
        Case("7 general-purpose twin refused", Agent("find X"), "deny");
        var nov = "A brief whose review never finished.\n" + Cost;
        File.WriteAllText(Path.Combine(_store, BoardReview.TextSha(nov) + ".txt"), "(reviewer failed: timeout)");
        Case("11 no verdict refused", Agent(nov), "deny");
        Case("12 Read passes", J(new { tool_name = "Read", tool_input = new { file_path = "x" } }), "allow");
        Done("1-12");
    }

    /// <summary>What the rules cut on 31 Dec refused: none of it is refused now (Ian, #168665).</summary>
    [Fact]
    public void NothingElseIsRefused()
    {
        const string bare = "Job 31097-01: fix the slab edges at L39 in the e2k, re-run the writers, then run the model in ETABS.";
        Store(bare, "VERDICT: GO");
        Case("a GO'd prompt with no Cost, Scope, Progress, Serves, Fix table, Whole check or Proves line", Agent(bare), "allow");
        Case("the same launched twice in a session (no fresh-helper ledger)", Agent(bare), "allow");
        var order = bare + " Then build it and commit." + string.Concat(Enumerable.Repeat(" The earlier step's files were read against the run log and the board.", 20));
        Check("the order is over 1,400 characters", order.Length > 1400);
        Case("a long SendMessage that orders a fix on a job", Msg("a7591801249f9d314", order), "allow");
        foreach (var sql in new[] { "INSERT INTO oversight.Commitment (Owner, What) VALUES (N'Framework', N'x');", "UPDATE oversight.Commitment SET State = N'done', Evidence = N'x' WHERE Id = 5;" })
        {
            var file = WriteTarget("row.sql", sql);
            Case("a board row written or closed through oq.py: " + sql[..6], J(new { tool_name = "Bash", tool_input = new { command = $"python -I tools/SqlQuery/oq.py -i '{file}'" } }), "allow");
        }
        Done("nothing else");
    }

    // ---- 16-25: settle, names, prior art, the prompt, the reviewer's flags -----------------------------------------
    [Fact]
    public void Section16_SettleNamesPriorArtPrompt()
    {
        void Settled(string name, string output, string want) => Check($"{name}: wanted {want}", Reviewer.LastVerdict(Reviewer.Settle(output)) == want);
        Settled("16 GO with SEARCH: NOT DONE becomes CHANGE", "(1) No checker exists yet.\nNOTES: tight.\n\nSEARCH: NOT DONE - KOR.Drafter docs\nVERDICT: GO", "CHANGE");
        Settled("17 a clean GO stays GO", "(1) takeoff model-audit already covers it; extend it.\n\nVERDICT: GO", "GO");
        Settled("18 a CHANGE stays CHANGE", "(1) search timed out.\n\nVERDICT: CHANGE - search first", "CHANGE");
        Settled("18a 'timed out' in section 3 only stays GO", "1. **What already exists.** Nothing duplicates it; searched Kor.Operations.Framework/*.cs.\n2. **Cheapest path.** for-each-ref --merged.\n3. **Wrong.** Git.Run returns null when a call timed out.\n\nVERDICT: GO", "GO");
        Settled("18b 'not checked' in section 1 stays GO under SEARCH: DONE", "1. **What already exists.** The row count is not checked.\n2. **Cheapest.** x\n\nSEARCH: DONE\nVERDICT: GO", "GO");
        Settled("18c '(1)...(2)' markers: section 3 words stay GO", "(1) extend EnrollCheck.\n(2) cheapest: reuse it.\n(3) a deadline overrun reads not checked.\n\nVERDICT: GO", "GO");
        Settled("18d no SEARCH line: the GO stands (failed closed until 30 Dec)", "Extend EnrollCheck. A read that timed out is shown.\n\nVERDICT: GO", "GO");
        Settled("18e the last SEARCH line wins", "SEARCH: DONE\n1. **What already exists.** the Operations grep timed out\n\nSEARCH: NOT DONE - Operations\nVERDICT: GO", "CHANGE");
        foreach (var n in new[] { "real-2206-review1.txt", "real-2206-review2.txt" })
            Settled($"18f/g real answer {n} (GO, brief's words in section 3) stays GO", Py.ReadText(Path.Combine(Fx, n)).Split("\n\nSETTLED BY THE GUARD")[0], "GO");
        var ns = Reviewer.Names("Build a new `takeoff accept-analysis-model` verb next to takeoff model-audit in TakeoffVerbs.cs, reusing plan_review_guard and the C# port; e.g. kor.exe.");
        foreach (var want in new[] { "accept-analysis-model", "model-audit", "TakeoffVerbs.cs", "plan_review_guard" })
            Check($"19 names() finds {want}: got {string.Join(",", ns)}", ns.Contains(want));
        Check("20 names() leaves out common words", !ns.Any(x => x.ToLowerInvariant() is "e.g" or "kor.exe" or "c#"));
        Check("21 a text with no code names gives no names", Reviewer.Names("plain words only, nothing like code here").Count == 0);
        var t0 = DateTime.UtcNow;
        var pa = Reviewer.PriorArt("extend `BoardReview` rather than a new guard", perRepo: 1000);
        var took = DateTime.UtcNow - t0;
        var opsLine = pa.Split('\n').FirstOrDefault(l => l.StartsWith("Operations: ", StringComparison.Ordinal)) ?? "";
        Check($"22 prior_art finds BoardReview.cs in Operations: {pa[..Math.Min(300, pa.Length)]}", opsLine.Contains("Board/BoardReview.cs"));
        Check($"23 prior_art over the 7 repos finishes well inside the reviewer's time: took {took.TotalSeconds:0.0} s", took.TotalSeconds <= 60);
        Check("24 the prompt carries the guard's search and forbids the whole-tree search", Reviewer.Prompt.Contains("{prior}") && Reviewer.Prompt.Contains("NEVER the whole of"));
        var args = string.Join(" ", Reviewer.ReviewerArgs);
        foreach (var flag in new[] { "--allowedTools Read Grep Glob", "--add-dir " + Reviewer.SearchRoot, "--permission-mode dontAsk", "--max-turns 16" })
            Check($"25 the reviewer is started with {flag}", args.Contains(flag));
        foreach (var want in new[] { "#1262", "#133115", "#131911", "EngineeringTools.Core", ".py or .ps1", "VERDICT: CHANGE - put it in C#", "Never yourself suggest a script" })
            Check($"28 the reviewer PROMPT carries the no-scripts rule: {want}", Reviewer.Prompt.Contains(want));
        foreach (var want in new[] { "MEND (Ian, every project, #151652", "VERDICT: CHANGE - mend it: keep", "Never ask this of new work", "UNDOES (Ian, #133228)", "FAILS (Ian, #131887)", "DELIVERABLE (Ian, #131887)", "only an unnamed undo of Ian's decision is CHANGE" })
            Check($"28 the reviewer PROMPT asks: {want}", Reviewer.Prompt.Contains(want));
        foreach (var want in new[] { "LOOP (Ian, 29 Dec 2026, every KOR project", "Framework docs/THE-LOOP.md", "its SCORE", "its PASS MARK", "the JOB SET ASIDE", "OUTSIDE CHECK (Codex", "VERDICT: CHANGE - loop: name", "the way on is `kor loop open` (kor loop --help)", "why the loop does not fit", "nor of a new feature that cures no mistake" })
            Check($"28 the reviewer PROMPT asks for the loop: {want}", Regex.Replace(Reviewer.Prompt, @"\s+", " ").Contains(want));
        foreach (var want in new[] { "READ ONCE, SAVE IT, USE IT; CHECK ONLY WHAT THE CHANGE TOUCHES", "STOP: are its cost, scope and done-when clear enough to stop on?", "RUN: does each product run it orders" })
            Check($"28 the reviewer PROMPT asks what the cut rules asked: {want}", Reviewer.Prompt.Contains(want));
        foreach (var want in new[] { "APP (Ian, #171794", "where in the program the general rule sits", "names a SECOND job it will be held against", "VERDICT: CHANGE - app:", "ALL (find everything, then fix once; Ian, #132382, #132913, #133820)", "the ONE list of every fault the cheap checks show now", "VERDICT: CHANGE - all:", "names every offline check and replay that exists for that step", "came back clean on this very input", "VERDICT: CHANGE - run:", "LOOP (with its line), APP and ALL pass a typo, a crash with one cause", "only reads, counts, looks, runs, installs" })
            Check($"28 the reviewer PROMPT asks for the app, the whole list and clean checks before a run: {want}", Regex.Replace(Reviewer.Prompt, @"\s+", " ").Contains(want));
        foreach (var want in new[] { "'SEARCH: DONE' when you looked", "'SEARCH: NOT DONE - <the place you did not look>'", "a database table or its rows (you have no access; the nearest records are below)", "is a NOTE and does not touch this line", "builds or adds no code or database object of any kind, also no new logic in an existing one, ends with 'SEARCH: DONE'" })
            Check($"28 the reviewer PROMPT asks for the search line: {want}", Regex.Replace(Reviewer.Prompt, @"\s+", " ").Contains(want));
        Check("28 the PROMPT formats with recall/prior/text only", !Reviewer.FormatPrompt("r", "p", "t").Contains("{recall}"));
        Done("16-25, 28");
    }

    /// <summary>The reviewer's last SEARCH line settles a GO, never its prose; null = the line was left out. DOES NOT COVER: whether the word is true.</summary>
    [Theory]
    [InlineData("(1) Two searches timed out; record #1 not checked.\nSEARCH: DONE", "GO", "")]
    [InlineData("**SEARCH: DONE**", "GO", "")]
    [InlineData("SEARCH: DONE\r", "GO", "")]
    [InlineData("SEARCH: NOT DONE - KOR.Drafter docs", "CHANGE", "KOR.Drafter docs")]
    [InlineData("**SEARCH: NOT DONE - KOR.Drafter's docs**", "CHANGE", "KOR.Drafter's docs")]
    [InlineData("**SEARCH:** NOT DONE - tools/\r", "CHANGE", "tools/")]
    [InlineData("SEARCH: NOT DONE", "CHANGE", "the place was not named")]
    [InlineData("SEARCH: NOT DONE - tools/\nSEARCH: DONE", "GO", "")]
    [InlineData("the plan says SEARCH: NOT DONE - tools/", "GO", null)]
    [InlineData("SEARCH: DONE except KOR.Drafter", "GO", null)]
    [InlineData("I could not search the Drafter's docs.", "GO", null)]
    public void OnlyTheReviewersSearchLineSettlesAGo(string said, string want, string? place)
    {
        var go = said + "\nVERDICT: GO";
        var settled = Reviewer.Settle(go);
        Assert.Equal(want, Reviewer.LastVerdict(settled));
        if (place is null) Assert.Equal(go + "\n\nSEARCH LINE LEFT OUT by the reviewer; its verdict stands.\n", settled);
        else if (want == "GO") Assert.Equal(go, settled);
        else
        {
            // the exact form, and the place in the verdict
            Assert.Contains($"\nSETTLED BY THE GUARD: the answer says 'SEARCH: NOT DONE - {place}' about its own search, so absence of existing work is unproven.\n", settled);
            Assert.Contains($"VERDICT: CHANGE - finish the search for existing work ({place})", settled);
        }
        var change = said + "\nVERDICT: CHANGE - mend it";
        Assert.Equal(change, Reviewer.Settle(change));
    }

    // ---- review, review again, accept --------------------------------------------------------
    private sealed class FakeRun
    {
        public int Calls;
        public object Answer = "VERDICT: GO";
        public (int, string?, string?) Run(string exe, IReadOnlyList<string> args, string? input, string? cwd, TimeSpan timeout)
        {
            Calls++;
            if (args.Count > 0 && args[0] == "recall") return (0, "fixture recall", "");
            if (!args.Contains("-p")) throw new InvalidOperationException("unexpected subprocess " + exe);
            if (Answer is Exception e) throw e;
            if (Answer is ValueTuple<int, string?, string?> t) return t;
            return (0, (string)Answer, "");
        }
    }

    private (int Code, string Out, int Calls) ReviewResult(string path, object answer)
    {
        var f = new FakeRun { Answer = answer };
        var o = new StringWriter();
        var code = Reviewer.Review(path, "Framework", o, "kor-fixture", f.Run, _ => "fixture prior art");
        return (code, o.ToString(), f.Calls);
    }

    private (int Code, string Out) AcceptResult(string path, string because)
    {
        var o = new StringWriter();
        return (Reviewer.Accept(path, because, o), o.ToString());
    }

    private string WriteTarget(string name, string text)
    {
        var p = Path.Combine(_store, name);
        File.WriteAllText(p, text);
        return p;
    }

    private string ReviewText(string text) => File.Exists(ReviewStore.ReviewFile(text)) ? File.ReadAllText(ReviewStore.ReviewFile(text)) : "";

    [Fact]
    public void Section2138_ReviewAgainAndAccept()
    {
        const string because = "Applied the requested changes and checked the remaining points locally.";
        Environment.SetEnvironmentVariable("CLAUDE_CODE_SESSION_ID", "review-once-session");
        var ledgerFile = Path.Combine(_store, "review-ledger.json");
        foreach (var (verdict, exit) in new[] { ("CHANGE", 3), ("GO", 0) })
        {
            var original = $"One-review {verdict} original.\n" + Cost;
            var target = WriteTarget($"once-{verdict}.txt", original);
            var earlier = ReviewStore.ReviewFile(original);
            var r = ReviewResult(target, "VERDICT: " + verdict);
            Check($"once {verdict}: first review completes", r.Code == exit && r.Calls == 2);
            var ledger = File.Exists(ledgerFile) ? JsonNode.Parse(File.ReadAllText(ledgerFile))!.AsObject() : new JsonObject();
            var entry = ledger["review-once-session"]?[ReviewStore.Target(target)];
            Check($"once {verdict}: completed review persisted by session and normalized path",
                entry?["review_file"]?.ToString() == earlier && entry?["verdict"]?.ToString() == verdict);
            if (verdict == "CHANGE")
            {
                Check("once CHANGE: review remedy names accept", r.Out.Contains("accept") && r.Out.Contains("--because"));
                var reason = PlanReviewGate.Decide(Agent(original), facts: WriteLockTests.NobodyThere) ?? "";
                Check("once CHANGE: hook remedy names the verdict, accept and the review", reason.Contains("said CHANGE") && reason.Contains("accept") && reason.Contains("--because") && reason.Contains(earlier));
            }
            var alias = Path.GetRelativePath(Environment.CurrentDirectory, Path.Combine(Path.GetDirectoryName(target)!, ".", Path.GetFileName(target))).ToUpperInvariant();
            r = ReviewResult(alias, "VERDICT: " + verdict);
            Check($"once {verdict}: the same target may be reviewed again", r.Code == exit && r.Calls == 2);
            var edited = $"One-review {verdict} corrected.\n" + Cost;
            WriteTarget(Path.GetFileName(target), edited);
            var a = AcceptResult(target, "Too few words");
            Check($"once {verdict}: short reason refused without recording GO", a.Code == 2 && a.Out.Contains("at least 8 words") && ReviewStore.StoredVerdict(edited) is null);
            a = AcceptResult(target, because);
            Check($"once {verdict}: edited brief accepted", a.Code == 0 && ReviewStore.StoredVerdict(edited) == "GO");
            Check($"once {verdict}: current review points to earlier review and records reason", ReviewText(edited).Contains(earlier) && ReviewText(edited).Contains(because));
            Case($"once {verdict}: accepted current brief passes hook", Agent(edited), "allow");
            r = ReviewResult(target, "VERDICT: CHANGE - again");
            Check($"once {verdict}: a review after the accept runs, and its verdict is the text's own", r.Code == 3 && r.Calls == 2 && ReviewStore.StoredVerdict(edited) == "CHANGE");
            var last = JsonNode.Parse(File.ReadAllText(ledgerFile))!["review-once-session"]?[ReviewStore.Target(target)];
            Check($"once {verdict}: the last completed review is the one kept", last?["review_file"]?.ToString() == ReviewStore.ReviewFile(edited) && last?["verdict"]?.ToString() == "CHANGE");
            Environment.SetEnvironmentVariable("CLAUDE_CODE_SESSION_ID", "another-session-" + verdict);
            WriteTarget(Path.GetFileName(target), $"Another session {verdict} edit.\n" + Cost);
            Check($"once {verdict}: other session cannot accept using earlier session path", AcceptResult(target, because).Code == 2);
            r = ReviewResult(target, "VERDICT: GO");
            Check($"once {verdict}: other session may review same target", r.Code == 0 && r.Calls == 2);
            Environment.SetEnvironmentVariable("CLAUDE_CODE_SESSION_ID", "review-once-session");
        }
        foreach (var (label, answer) in new (string, object)[] { ("no verdict", "The reviewer stopped before a verdict."), ("timeout", new TimeoutException("fixture reviewer timed out after 600 seconds")) })
        {
            var path = WriteTarget(label + ".txt", $"Retry after {label}.\n" + Cost);
            var r = ReviewResult(path, answer);
            Check($"once {label}: failed review returns 2", r.Code == 2 && r.Calls == 2);
            var ledger = File.Exists(ledgerFile) ? JsonNode.Parse(File.ReadAllText(ledgerFile))!.AsObject() : new JsonObject();
            Check($"once {label}: no completed entry recorded", ledger["review-once-session"]?[ReviewStore.Target(path)] is null);
            Check($"once {label}: cannot accept an unfinished review", AcceptResult(path, because).Code == 2);
            r = ReviewResult(path, "VERDICT: CHANGE");
            Check($"once {label}: retry after failure is allowed", r.Code == 3 && r.Calls == 2);
            Check($"once {label}: the retry's CHANGE is accepted", AcceptResult(path, because).Code == 0);
            r = ReviewResult(path, answer);
            Check($"once {label}: a later review with no verdict leaves the stored GO and its reason", r.Code == 2 && ReviewStore.StoredVerdict(File.ReadAllText(path)) == "GO" && ReviewText(File.ReadAllText(path)).Contains(because));
        }
        {   // 9641: replacement characters from recall and the reviewer give a verdict, not a crash; no output is a reported failure
            var path = WriteTarget("byte-8f.txt", "Plain ASCII brief through a real child emitting 0x8f.\n" + Cost);
            var r = ReviewResult(path, (0, (string?)"byte \ufffd here\n(1) fine\nVERDICT: GO\n", (string?)"err \ufffd"));
            Check($"9641 a 0x8f byte from recall and reviewer gives a verdict, not a crash (exit {r.Code})", r.Code == 0 && !r.Out.Contains("reviewer failed"));
            path = WriteTarget("none-streams.txt", "Reviewer returns None for both streams.\n" + Cost);
            r = ReviewResult(path, (1, (string?)null, (string?)null));
            Check($"9641 a reviewer with no output is a reported failure (exit {r.Code})", r.Code == 2 && r.Out.Contains("reviewer gave no output"));
        }
        {
            var path = WriteTarget("settled.txt", "Settled search fixture.\n" + Cost);
            Check("once settled GO becomes a completed CHANGE", ReviewResult(path, "SEARCH: NOT DONE - KOR.Drafter\nVERDICT: GO").Code == 3);
            Check("once a settled CHANGE may be reviewed again", ReviewResult(path, "SEARCH: DONE\nVERDICT: GO") is { Code: 0, Calls: 2 });
            path = WriteTarget("new-target.txt", "A different target with no completed review.\n" + Cost);
            Check("once unrelated target cannot accept on another path review", AcceptResult(path, because).Code == 2);
            Check("once different path in same session may review", ReviewResult(path, "VERDICT: GO") is { Code: 0, Calls: 2 });
            WriteTarget("new-target.txt", "A DIFFERENT brief reused at the same path.\n" + Cost);
            Check("once documented path reuse gap: reason alone permits acceptance", AcceptResult(path, because).Code == 0);
        }
        Environment.SetEnvironmentVariable("CLAUDE_CODE_SESSION_ID", null);
        var legacy = Path.Combine(_store, "no-session");
        Environment.SetEnvironmentVariable("PLAN_REVIEW_DIR", legacy);
        {
            var path = WriteTarget("legacy.txt", "Legacy exact-text review.");
            Check("once no session: first review allowed", ReviewResult(path, "VERDICT: CHANGE") is { Code: 3, Calls: 2 });
            Check("once no session: another review allowed without ledger", ReviewResult(path, "VERDICT: CHANGE") is { Code: 3, Calls: 2 } && !File.Exists(Path.Combine(legacy, "review-ledger.json")));
            Check("once no session: exact reviewed text may still be accepted", AcceptResult(path, because).Code == 0);
            WriteTarget("legacy.txt", "Legacy exact-text review. An edit.");
            Check("once no session: edited unreviewed text cannot be accepted", AcceptResult(path, because).Code == 2);
        }
        Environment.SetEnvironmentVariable("PLAN_REVIEW_DIR", _store);
        // 9641: the hook's stdin as raw UTF-8 with an emoji
        var emoji = CliHook(JsonSerializer.Serialize(new { tool_name = "Agent", tool_input = new { prompt = "Unreviewed brief \U0001F3D7 with raw UTF-8.\n" + Cost, subagent_type = "general-purpose" } },
            new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        Check("9641 an unreviewed brief with a raw UTF-8 emoji is refused, not waved through", emoji is not null);
        Done("review, review again, accept");
    }
}
