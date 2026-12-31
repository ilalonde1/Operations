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
/// IAN'S PLAN step 6 (Ian 14 Dec, #153082): Framework tools/plan_review_guard_test.py (575 cases at Framework b908094) ported
/// case for case to the C# port (<see cref="PlanReviewGate"/>, <see cref="ReviewRules"/>, <see cref="Oq"/>,
/// <see cref="WholeCheck"/>, <see cref="Reviewer"/>, <see cref="ReviewReplay"/>). Each [Fact] is one section of the Python
/// file in its order; every case keeps the Python's name and wanted decision, and a section reports "X of Y cases as
/// wanted" and fails naming each miss. The Python's wanted values are its own decisions (574 of 575 passed there; 15z
/// needs a live worker session). Stand-ins where the Python read live state: the sender's role (15a-15e) is given, not read
/// through kor role show of two live sessions (15f/15g read RoleShow live); the registry cases use a temporary registry.
/// Fixtures: Fixtures/plan-review is plan_review_guard_fixtures byte for byte (26 files, same sha256 of the set).
/// LIVE FILES READ (as the Python): KOR.Drafter jobs\31097-01-heather-lands\review\_internal\WHOLE-CHECK-afdac729.md and its
/// ANALYSABILITY-CHECKS.md; a moved file fails the Rule C section naming it.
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
    private static JsonElement Bash(string c, string? cwd = null) => cwd is null
        ? J(new { tool_name = "Bash", tool_input = new { command = c } })
        : J(new { tool_name = "Bash", tool_input = new { command = c }, cwd });

    private void Store(string text, string verdictLine) =>
        File.WriteAllText(Path.Combine(_store, BoardReview.TextSha(text) + ".txt"), "(1) ...\n(2) ...\n" + verdictLine + "\n", new UTF8Encoding(false));

    private string? Why(JsonElement payload, string? role = null, Func<string, (string, string)?>? assign = null) =>
        PlanReviewGate.Decide(payload, new PlanReviewGate.Lookups { RoleOf = () => role, Assign = assign ?? (_ => null) }).Reason;

    private void Case(string name, JsonElement payload, string want, string? role = null, Func<string, (string, string)?>? assign = null)
    {
        _ran++;
        string? why;
        try { why = Why(payload, role, assign); }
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
            Assert.Equal(0, Program.Run(new[] { "plan-review", "--hook", "--no-log", "--only", "review" }, () => json, o, new StringWriter(), log));
            var text = o.ToString().Trim();
            if (text.Length == 0) return null;
            using var d = JsonDocument.Parse(text);
            var h = d.RootElement.GetProperty("hookSpecificOutput");
            return h.TryGetProperty("permissionDecision", out var p) && p.GetString() == "deny" ? h.GetProperty("permissionDecisionReason").GetString() : null;
        }
        finally { foreach (var kv in old) Environment.SetEnvironmentVariable(kv.Key, kv.Value); }
    }

    private static string Real9679(int n) => Py.ReadText(Path.Combine(Fx, $"real-9679-{n}.txt")).TrimEnd('\n');
    private static string Real9681(string n) => Py.ReadText(Path.Combine(Fx, $"real-9681-{n}.txt")).TrimEnd('\n');
    private static string Fx9648(string n) => Py.ReadText(Path.Combine(Fx, n));

    private JsonElement Go(string text)
    {
        text = text + "\n" + Cost;
        Store(text, "VERDICT: GO");
        return Agent(text);
    }

    private const string Pad = " Context: the earlier step's files were read against the run log and the board, and they agree.";
    private static readonly string Note = "framework-aa: a change of design. " + string.Concat(Enumerable.Repeat("Make the existing checks steps inside precheck, grouped by stage. ", 8));
    private static readonly string Order = Note + "Then build it and commit, one kor_review.";

    // ---- 1-15e13: briefs, board rows, orders ----------------------------------------------------------------------
    [Fact]
    public void Section01_BriefsBoardRowsAndOrders()
    {
        Case("1 unreviewed brief refused", Agent(BriefText), "deny");
        Store(BriefText, "VERDICT: CHANGE - put the checks inside the precheck gate");
        Case("2 CHANGE refused", Agent(BriefText), "deny");
        var good = "You are JM-R40. Put the checks inside model-audit, called by the send gate.\n" + Cost;
        Store(good, "VERDICT: GO");
        Case("3 GO passes", Agent(good), "allow");
        Case("4 edited after GO refused", Agent(good + " Also add a new verb."), "deny");
        Case("5 whitespace change keeps GO", Agent("You are JM-R40.   Put the checks inside model-audit,\ncalled by the send gate.\n" + Cost), "allow");
        Case("6 Explore passes", Agent("find X", "Explore"), "allow");
        Case("7 general-purpose twin refused", Agent("find X"), "deny");
        var row = Path.Combine(_store, "row.sql");
        File.WriteAllText(row, "USE KorStandards;\nINSERT INTO oversight.Commitment (Owner, What) VALUES (N'Framework', N'x');");
        Case("8 unreviewed board row refused", Bash($"python -I tools/SqlQuery/oq.py -i '{row}'"), "deny");
        var sel = Path.Combine(_store, "sel.sql");
        File.WriteAllText(sel, "SELECT Id FROM oversight.Commitment;");
        Case("9 a SELECT passes", Bash($"python -I tools/SqlQuery/oq.py -i '{sel}'"), "allow");
        Store(File.ReadAllText(row), "VERDICT: GO");
        Case("10 reviewed board row passes", Bash($"python -I tools/SqlQuery/oq.py -i '{row}'"), "allow");
        var nov = "A brief whose review never finished.\n" + Cost;
        File.WriteAllText(Path.Combine(_store, BoardReview.TextSha(nov) + ".txt"), "(reviewer failed: timeout)");
        Case("11 no verdict refused", Agent(nov), "deny");
        Case("12 Read passes", J(new { tool_name = "Read", tool_input = new { file_path = "x" } }), "allow");
        Case("13 long order to helper refused", Msg("a7591801249f9d314", Order), "deny");
        Case("13a the same long correction with no work started passes (3 Dec trim)", Msg("a7591801249f9d314", Note), "allow");
        Case("14 short reply passes", Msg("a7591801249f9d314", "Decision: A. Carry on."), "allow");
        Case("15 peer session passes", Msg("Finish Me!!!!", Order), "allow");
        var pad = string.Concat(Enumerable.Repeat(Pad, 4));
        foreach (var (n, t, want) in new[]
                 {
                     ("13b inline Cost: line", "Accepted. One more round (Cost: 1 h, one kor_review).", "deny"),
                     ("13c 'Cost:' with no number is not a cost line", "Accepted. Cost: see the brief.", "allow"),
                     ("13d upper-case GO", "GO for STEP B as you wrote it.", "deny"),
                     ("13e lower-case 'go on' is not a GO", "You can go on reading the files.", "allow"),
                     ("13f 'then run' after a parenthetical negation", "Stop your own run by its PIDs (never by name), then run only the Core tests.", "deny"),
                     ("13g a run word in a status, not at a clause head", "Your run of 14:07 was the whole solution.", "allow"),
                     ("13h push after 'only on' inside parentheses", "Noted (build, test, push only on no new failures).", "allow"),
                     ("13i push at the head of a clause", "Noted: push only on no new failures.", "deny"),
                     ("13j a numbered board row is a reference", "First reread board row 9640.", "allow"),
                     ("13k a NEW board row", "Please add a board row for the bridge gate.", "deny"),
                     ("13l a machine named after --machine", "Take the lock: kor machine take --machine KOR-302N.", "deny"),
                     ("13m a machine named in a status", "Nothing runs on KOR-302N without the gate PASS.", "allow"),
                     ("13n a negated order", "Thanks. Do not commit yet.", "allow"),
                     ("13o a list-item order", "Two steps: (1) build the solution; (2) report.", "deny"),
                     ("13p a reviewer's VERDICT: GO quoted", "The review said VERDICT: GO on it.", "allow"),
                 })
            Case(n, Msg("a7591801249f9d314", t + pad), want);
        Case("13q a STATUS naming --sample still owes its Proves:/Cheaper proof: lines (unchanged)",
            Msg("a7591801249f9d314", "Status: your --sample of 31218 is queued." + pad), "deny");

        // 15a-15e: a coordinator's orders (the sender's role given; the Python read it live)
        const string coord = "coordinator", worker = "worker";
        Case("15a coordinator's long unreviewed order to a peer session refused", Msg("Finish Me!!!!", Order), "deny", coord);
        Case("15a2 coordinator's long correction to a peer that starts no work passes (3 Dec trim)", Msg("Finish Me!!!!", Note), "allow", coord);
        Case("15b coordinator's short reply to a peer passes", Msg("Finish Me!!!!", "Go on (a)-(e)."), "allow", coord);
        Store(Order, "VERDICT: GO");
        Case("15c coordinator's reviewed long order passes", Msg("Finish Me!!!!", Order), "allow", coord);
        var report = "Job 7: proof the stopped run left nothing changed. " + string.Concat(Enumerable.Repeat("run.json created 11:47:03 by job 7, moved aside whole. ", 9));
        Case("15d a worker's long report to the coordinator passes (a stall report never waits)", Msg("framework-2e", report), "allow", worker);
        Case("15e a coordinator's long message to 'main' (its own parent) passes", Msg("main", report), "allow", coord);
        Case("15e2 a coordinator's long STOP relaying Ian passes unreviewed", Msg("Framework Worker", "STOP - Ian, 2 Dec 11:5x. " + Order), "allow", coord);
        Case("15e3 'stop' in lower case mid-text is still an order", Msg("Framework Worker", "Please stop and " + Order), "deny", coord);
        Case("15e4 a SHORT coordinator order naming a run without the lines refused", Msg("Framework Worker", "Now run a --sample of 31218 on 302N."), "deny", coord);
        Case("15e5 the same short order with Proves:/Cheaper proof: passes (no review owed for a short one)",
            Msg("Framework Worker", "Now run a --sample of 31218.\nProves: the bridge.\nCheaper proof: none draws."), "allow", coord);
        Case("15e6 a worker's short message naming a run passes", Msg("framework-2e", "Shall I run a --sample?"), "allow", worker);
        Case("15e7 a short order to a helper naming a run refused", Msg("a7591801249f9d314", "Run a --sample of 31218."), "deny");
        Case("15e9 a long unreviewed order to a HELPER opening with STOP is still refused", Msg("a7591801249f9d314", "STOP and change design. " + Order), "deny");
        Case("15e10 a SHORT order to a helper opening with STOP that orders a run is refused under (2)", Msg("a7591801249f9d314", "STOP. Then run it in ETABS."), "deny");
        var why = CliHook(JsonSerializer.Serialize(new { tool_name = "SendMessage", tool_input = new { to = "a7591801249f9d314", message = "STOP. Then run it in ETABS." } }));
        Check($"15e11 a short refusal asks to send again, not for a review: {why}", why is not null && why.Contains("send it again (a short order owes no review)") && !why.Contains("reviewed"));
        var far = "With the brief left as it was and no change to the plan agreed this morning, run the model in ETABS.\n" + Cost;
        Store(far, "VERDICT: GO");
        Case("15e8 a negation far (over 30 chars) from the run word does not cancel it", Agent(far), "deny");
        var aside = "Stop the old one by its PID (never by name), then run the model in ETABS.\n" + Cost;
        Store(aside, "VERDICT: GO");
        Case("15e12 a negation inside a closed aside does not cancel the run after it (3 Dec)", Agent(aside), "deny");
        var near = "Stop the old one by its PID, never by name, then run the model in ETABS.\n" + Cost;
        Store(near, "VERDICT: GO");
        Case("15e13 its twin: the same negation outside parentheses within 30 chars still cancels it", Agent(near), "allow");
        Check("15g an unknown session must not read as coordinator", Program.RoleShow("not-a-session-id").Role != "coordinator");
        Done("1-15e13");
    }

    // ---- 15u-15y: ASSIGN FIRST, the registry ----------------------------------------------------------------------
    [Fact]
    public void Section15u_AssignFirstAndTheRegistry()
    {
        const string unset = "84f370fd-e7d0-4500-a375-ae6dc1b8248a", worker = "e4ab294e-2877-4283-8718-83ec8755ddf0", coord = "cf584814-ee88-453b-8b4c-89959d5e18d0";
        Func<string, List<PlanReviewGate.LiveSession>> One(string sid, string name = "Framework Worker") => _ => new() { new(sid, name, 1, "x") };
        var shows = new Dictionary<string, (string?, string?)>
        {
            [unset] = ("coordinator", @"session start C:\VIsual Studio Projects\Framework"),
            [worker] = ("worker", "brain.Event #87920 (role:worker)"),
            [coord] = ("coordinator", "brain.Event #88041 (role:coordinator)"),
        };
        (string?, string?) Show(string sid) => shows.TryGetValue(sid, out var v) ? v : (null, null);
        void Assigning(string name, (string Kind, string Text)? got, string? want)
        {
            _ran++;
            if (got?.Kind != want || (want == "deny" && !got!.Value.Text.Contains(unset))) _fails.Add($"{name}: want {want}, got {got}");
        }
        Assigning("15u a message to a worker with NO role event refused, naming its id", PlanReviewGate.UnassignedTarget("Framework Worker", One(unset), Show, coord), "deny");
        Assigning("15v the same worker after `kor role set worker` passes", PlanReviewGate.UnassignedTarget("Framework Worker", One(worker), Show, coord), null);
        Assigning("15w a coordinator BY EVENT (a handover successor) passes", PlanReviewGate.UnassignedTarget("framework-0c", One(coord), Show, unset), null);
        Assigning("15x a `to` naming no live session is warned, not refused", PlanReviewGate.UnassignedTarget("Finish Me!!!!", _ => new(), Show, coord), "warn");
        Assigning("15x2 a `to` naming two live sessions is warned, not refused",
            PlanReviewGate.UnassignedTarget("Framework Worker", t => One(unset)(t).Concat(One(worker)(t)).ToList(), Show, coord), "warn");
        Assigning("15x3 kor cannot read the target's role: warned, not refused", PlanReviewGate.UnassignedTarget("Framework Worker", One("no-such-session"), Show, coord), "warn");
        Assigning("15x4 a session messaging itself is not a target", PlanReviewGate.UnassignedTarget("me", One(unset), Show, unset), "warn");

        var reg = Path.Combine(Path.GetTempPath(), "plan-review-registry-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(reg);
        try
        {
            foreach (var (pid, sid, name, pipe) in new (object, string, object, string)[]
                     {
                         (101, unset, "Framework Worker", @"\\.\pipe\LOCAL\cc-msg-aaa"), (102, worker, "framework-e4", @"\\.\pipe\LOCAL\cc-msg-bbb"),
                         (103, coord, "Framework Worker", @"\\.\pipe\LOCAL\cc-msg-ccc"), (104, "dead-session", "framework-dd", @"\\.\pipe\LOCAL\cc-msg-ddd"),
                         ("not-a-pid", "bad-pid-session", "framework-bp", @"\\.\pipe\LOCAL\cc-msg-eee"),
                         (1L << 40, "big-pid-session", "framework-bg", @"\\.\pipe\LOCAL\cc-msg-fff"), (105, "numeric-name-session", 12345, @"\\.\pipe\LOCAL\cc-msg-ggg"),
                     })
                File.WriteAllText(Path.Combine(reg, $"{pid}.json"), JsonSerializer.Serialize(new { pid, sessionId = sid, name, messagingSocketPath = pipe, cwd = "x" }));
            bool Alive(JsonElement p) => p.ValueKind == JsonValueKind.Number && p.TryGetInt64(out var v) && (v is 101 or 102 or 103 or 105 || (v != 104 && PlanReviewGate.PidAlive(p)));
            foreach (var (n, pid, want) in new (string, object, bool)[]
                     {
                         ("15y9a pid_alive: text", "not-a-pid", false), ("15y9b pid_alive: past 32 bits", 1L << 40, false),
                         ("15y9c pid_alive: True is not a pid", true, false), ("15y9d pid_alive: negative", -5, false),
                         ("15y9e pid_alive: this process", Environment.ProcessId, true), ("15y9f pid_alive: digits as text are not a pid", Environment.ProcessId.ToString(), false),
                         ("15y9g pid_alive: a float is not a pid", (double)Environment.ProcessId + 0.5, false), ("15y9h pid_alive: 0", 0, false),
                         ("15y9i pid_alive: 0xFFFFFFFF (no such process)", 0xFFFFFFFFL, false),
                     })
                Check($"{n}: want {want}", PlanReviewGate.PidAlive(J(pid)) == want);
            foreach (var (n, to, want) in new (string, string, string[])[]
                     {
                         ("15y1 by name, case-insensitive", "FRAMEWORK-E4", new[] { worker }), ("15y2 by 'name [ref]'", "framework-e4 [3fa9c1]", new[] { worker }),
                         ("15y3 by uds: pipe (a reply copies from=)", @"uds:\\.\pipe\LOCAL\cc-msg-aaa", new[] { unset }), ("15y4 by session id", worker, new[] { worker }),
                         ("15y5 a shared name gives both", "Framework Worker", new[] { unset, coord }.OrderBy(x => x, StringComparer.Ordinal).ToArray()),
                         ("15y6 a dead pid is not found", "framework-dd", Array.Empty<string>()), ("15y7 an empty `to` finds nothing", "", Array.Empty<string>()),
                         ("15y8 a malformed pid is a dead entry, not a crash", "framework-bp", Array.Empty<string>()),
                         ("15y8b a pid past 32 bits is a dead entry, not a crash", "framework-bg", Array.Empty<string>()),
                         ("15y8c a non-string name is matched as text, not a crash", "12345", new[] { "numeric-name-session" }),
                     })
            {
                var got = PlanReviewGate.FindSessionsTo(to, reg, Alive).Select(h => h.SessionId).OrderBy(x => x, StringComparer.Ordinal).ToArray();
                Check($"{n}: want [{string.Join(",", want)}], got [{string.Join(",", got)}]", got.SequenceEqual(want));
            }
        }
        finally { Directory.Delete(reg, true); }
        Done("15u-15y");
    }

    /// <summary>kor-drafter run / check-plot names a product run as virtual_drafter's does (28 Dec), in the order grammar and the
    /// review rule that reads it. SAME-CLASS MISS: 'run the C# drafter on 31218'.</summary>
    [Theory]
    [InlineData("Then kor-drafter run jobs/x/job.json --from revit", "kor-drafter run")]
    [InlineData("Then bin/kor-drafter.exe check-plot jobs/x/job.json", "kor-drafter.exe check-plot")]
    [InlineData("Then virtual_drafter.py run jobs/x/job.json", "virtual_drafter.py run")]
    [InlineData("Read what kor-drafter prints", null)]
    [InlineData("Then kor-drafter covers jobs/x/job.json", null)]
    [InlineData("Do not start kor-drafter run on 31218", null)]
    public void KorDrafterNamesAProductRun(string text, string? phrase)
    {
        Assert.Equal(phrase, Kor.Operations.Framework.Plan.OrderText.StartsWork(text));
        Assert.Equal(phrase, ReviewRules.ProductRunMissing(text));
        Assert.Null(ReviewRules.ProductRunMissing(text + "\nProves: x\nCheaper proof: y"));
    }

    // ---- 15h-15t: PRODUCT RUN ---------------------------------------------------------------------------------------
    [Fact]
    public void Section15h_ProductRuns()
    {
        var run = "Step 3: one --sample run of 31218 that takes the machine lock.\n" + Cost;
        Store(run, "VERDICT: GO");
        Case("15h reviewed brief naming --sample with no Proves:/Cheaper proof: refused", Agent(run), "deny");
        var ok = run + "\nProves: 302N draws a sample at the new sha.\nCheaper proof: the offline replay does not exercise the bridge.";
        Store(ok, "VERDICT: GO");
        Case("15i the same with both lines and a GO passes", Agent(ok), "allow");
        var half = run + "\nProves: 302N draws a sample at the new sha.";
        Store(half, "VERDICT: GO");
        Case("15j Proves: without Cheaper proof: refused", Agent(half), "deny");
        foreach (var (n, t) in new[]
                 {
                     ("15k virtual_drafter.py run", "python tools/virtual_drafter.py run jobs/x/job.json --from revit"),
                     ("15l send-set", "Then send-set the four models to KOR-210."),
                     ("15m 'a Revit sample run'", "Cost: 90 min, 1 Revit sample run on KOR-302N."),
                     ("15n 'run ... in ETABS'", "Then run the model in ETABS and read the drifts."),
                 })
        {
            Store(t + "\n" + Cost, "VERDICT: GO");
            Case($"{n} names a product run: refused without the lines", Agent(t + "\n" + Cost), "deny");
        }
        foreach (var (n, t) in new[]
                 {
                     ("15o a RevitTools row that only mentions Revit", "Deploy the RevitTools ribbon to Revit 2026 on the fleet."),
                     ("15p ETABS named as a program, not a run", "Read the ETABS e2k units and compare with the takeoff."),
                     ("15q a STOP naming the run it cancels", "STOP - Cancel (a). Do NOT start Revit, do NOT run a --sample or a full run of 31218, and do NOT take the machine lock for a run."),
                     ("15r a rule describing runs in parentheses", "(2) add one needs() rule: an order naming a PRODUCT RUN (virtual_drafter run/--sample, send-set, 'run ... in Revit/ETABS/SAFE') must carry Proves:."),
                     ("15s 'no Revit/ETABS/SAFE runs' in a cost line", "Cost: about 90 min, 0-1 Codex, no Revit/ETABS/SAFE runs."),
                     ("15t send-set named as a script being edited", "Move send-set.ps1 and fetch-set.ps1 off the Temp file: send-set calls kor machine take --purpose \"ETABS/SAFE run-on-210 set <Tag>\"."),
                 })
        {
            Store(t + "\n" + Cost, "VERDICT: GO");
            Case($"{n} passes", Agent(t + "\n" + Cost), "allow");
        }
        Done("15h-15t");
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
        foreach (var flag in new[] { "--allowedTools Read Grep Glob", "--add-dir " + Reviewer.SearchRoot, "--permission-mode dontAsk" })
            Check($"25 the reviewer is started with {flag}", args.Contains(flag));
        foreach (var want in new[] { "#1262", "#133115", "#131911", "EngineeringTools.Core", ".py or .ps1", "VERDICT: CHANGE - put it in C#", "Never yourself suggest a script" })
            Check($"28 the reviewer PROMPT carries the no-scripts rule: {want}", Reviewer.Prompt.Contains(want));
        foreach (var want in new[] { "MEND (Ian, every project, #151652", "VERDICT: CHANGE - mend it: keep", "Never ask this of new work", "UNDOES (Ian, #133228)", "FAILS (Ian, #131887)", "DELIVERABLE (Ian, #131887)", "only an unnamed undo of Ian's decision is CHANGE" })
            Check($"28 the reviewer PROMPT asks: {want}", Reviewer.Prompt.Contains(want));
        foreach (var want in new[] { "LOOP (Ian, 29 Dec 2026, every KOR project", "Framework docs/THE-LOOP.md", "its SCORE", "its PASS MARK", "the JOB SET ASIDE", "OUTSIDE CHECK (Codex", "VERDICT: CHANGE - loop: name", "the way on is `kor loop open` (kor loop --help)", "why the loop does not fit", "nor of a new feature that cures no mistake" })
            Check($"28 the reviewer PROMPT asks for the loop: {want}", Regex.Replace(Reviewer.Prompt, @"\s+", " ").Contains(want));
        foreach (var want in new[] { "'SEARCH: DONE' when you looked", "'SEARCH: NOT DONE - <the place you did not look>'", "is a NOTE and does not touch this line" })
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
            // the exact form WholeGate.WithoutReviewQuotes takes out, and the place in the verdict
            Assert.Contains($"\nSETTLED BY THE GUARD: the answer says 'SEARCH: NOT DONE - {place}' about its own search, so absence of existing work is unproven.\n", settled);
            Assert.Contains($"VERDICT: CHANGE - finish the search for existing work ({place})", settled);
        }
        var change = said + "\nVERDICT: CHANGE - mend it";
        Assert.Equal(change, Reviewer.Settle(change));
    }

    // ---- the oq.py -i preflight ---------------------------------------------------------------------------------
    [Fact]
    public void SectionOq_ExecutedInputsAndLexing()
    {
        var row = Path.Combine(_store, "row.sql");
        File.WriteAllText(row, "INSERT INTO oversight.Commitment (What) VALUES ('reviewed');");
        Store(File.ReadAllText(row), "VERDICT: GO");
        var unreviewed = Path.Combine(_store, "unreviewed.sql");
        File.WriteAllText(unreviewed, "INSERT INTO oversight.Commitment (What) VALUES ('new task');");
        Case("mention in echo is not execution", Bash($"echo 'python oq.py -i \"{unreviewed}\"'"), "allow");
        Case("mention in python code is not oq execution", Bash($"python -c \"print('oq.py -i {unreviewed}')\""), "allow");
        Case("every board file needs review", Bash($"python oq.py -i \"{unreviewed}\"; python oq.py -i \"{row}\""), "deny");
        Case("relative input follows payload cwd", Bash("python oq.py -i unreviewed.sql", _store), "deny");
        Case("relative input follows cd", Bash($"cd \"{_store}\" && python oq.py -i unreviewed.sql"), "deny");
        Case("single quoted oq executable", Bash($"python 'tools/SqlQuery/oq.py' -i '{unreviewed}'"), "deny");
        var quoted = "A brief with a quoted verdict in an incomplete review.\n" + Cost;
        Store(quoted, "The submitted plan says VERDICT: GO but my review is unfinished.");
        Case("embedded verdict does not certify a review", Agent(quoted), "deny");
        foreach (var (n, sql, want) in new[]
                 {
                     ("SQL comment is not an insertion", "-- INSERT INTO oversight.Commitment\nSELECT 1;", "allow"),
                     ("SQL string is not an insertion", "SELECT 'INSERT INTO oversight.Commitment';", "allow"),
                     ("TSQL optional INTO still inserts", "INSERT oversight.Commitment (What) VALUES ('task');", "deny"),
                 })
        {
            File.WriteAllText(unreviewed, sql);
            Case(n, Bash($"python oq.py -i \"{unreviewed}\""), want);
        }
        File.WriteAllText(unreviewed, "INSERT oversight.Commitment (What) VALUES ('task');");
        foreach (var (n, cmd, want) in new[]
                 {
                     ("environment prefix", $"PYTHONIOENCODING=utf-8 python -I oq.py -i \"{unreviewed}\"", "deny"),
                     ("two environment prefixes", $"A=one B=two python -I oq.py -i \"{unreviewed}\"", "deny"),
                     ("pushd input directory", $"pushd \"{_store}\"; python -I oq.py -i unreviewed.sql", "deny"),
                     ("Set-Location Path", $"Set-Location -Path \"{_store}\"; python -I oq.py -i unreviewed.sql", "deny"),
                     ("Set-Location LiteralPath", $"Set-Location -LiteralPath \"{_store}\"; python -I oq.py -i unreviewed.sql", "deny"),
                     ("attached X option", $"python -Xutf8 -I oq.py -i \"{unreviewed}\"", "deny"),
                     ("separate X option", $"python -X utf8 -I oq.py -i \"{unreviewed}\"", "deny"),
                     ("attached W option", $"python -Wignore -I oq.py -i \"{unreviewed}\"", "deny"),
                     ("directory stack restored", $"cd \"{_store}\"; pushd ..; popd; python oq.py -i unreviewed.sql", "deny"),
                     ("prefixed echo remains a mention", $"A=one echo 'python oq.py -i \"{unreviewed}\"'", "allow"),
                     ("prefixed Python code remains a mention", $"A=one python -Xutf8 -c \"print('oq.py -i {unreviewed}')\"", "allow"),
                 })
            Case(n, Bash(cmd), want);
        const string insert = "INSERT INTO oversight.Commitment (What) VALUES ('lexical task');";
        foreach (var (n, sql, want) in new[]
                 {
                     ("block marker in SQL string", "SELECT '/*'; " + insert + " /* closed */", "deny"),
                     ("line marker in SQL string", "SELECT '--'; " + insert, "deny"),
                     ("escaped quote before marker", "SELECT 'it''s /*'; " + insert + " /* closed */", "deny"),
                     ("block marker in quoted identifier", "SELECT \"/*\"; " + insert + " /* closed */", "deny"),
                     ("block marker in bracket identifier", "SELECT [/*]; " + insert + " /* closed */", "deny"),
                     ("unclosed comment with quote", "/* unfinished '\n" + insert, "deny"),
                     ("unclosed comment without quote", "/* unfinished\n" + insert, "deny"),
                     ("unclosed string", "SELECT 'unfinished\nINSERT INTO oversight.Commitment;", "deny"),
                     ("nested comment hides insert", "/* outer /* inner */ " + insert + " */ SELECT 1;", "allow"),
                     ("nested comment then real insert", "/* outer /* inner */ end */ " + insert, "deny"),
                     ("quoted insert identifier is data", "SELECT [INSERT INTO oversight.Commitment];", "allow"),
                     ("bracketed table still inserts", "INSERT INTO [oversight].[Commitment] (What) VALUES ('bracketed task');", "deny"),
                 })
        {
            File.WriteAllText(unreviewed, sql);
            Case(n, Bash($"python oq.py -i \"{unreviewed}\""), want);
        }
        foreach (var (label, line, expected) in new (string, string, string?)[]
                 {
                     ("bold GO", "**VERDICT: GO**", "GO"), ("period GO", "VERDICT: GO.", "GO"), ("em dash CHANGE", "VERDICT: CHANGE — fix the plan", "CHANGE"),
                     ("bold period GO", "**VERDICT: GO.**", "GO"), ("en dash CHANGE", "VERDICT: CHANGE – fix the plan", "CHANGE"),
                     ("prose before bold verdict", "The plan says **VERDICT: GO**", null), ("prose after verdict", "VERDICT: GO is what the draft says", null),
                     ("quoted verdict line", "\"VERDICT: GO\"", null),
                     ("r3 bold closed CHANGE", "**VERDICT: CHANGE** - reason", "CHANGE"), ("r3 bold closed GO", "**VERDICT: GO** — reason", "GO"),
                     ("r3 bold closed CHANGE after GO", "VERDICT: GO\n**VERDICT: CHANGE** - reason", "CHANGE"),
                     ("r3 bold closed prose", "The plan says **VERDICT: GO** - reason", null), ("r3 bold closed quoted", "'**VERDICT: GO** - reason'", null),
                 })
        {
            var text = "Formatting case: " + label + "\n" + Cost;
            Store(text, line);
            Check($"{label}: want {expected}, got {ReviewStore.StoredVerdict(text)}", ReviewStore.StoredVerdict(text) == expected);
            Case(label + " hook decision", Agent(text), expected == "GO" ? "allow" : "deny");
        }
        var last = "The final formatted change supersedes an earlier go.\n" + Cost;
        Store(last, "VERDICT: GO\nVERDICT: CHANGE — missing proof");
        Case("last formatted CHANGE supersedes GO", Agent(last), "deny");
        Done("oq + verdict lines");
    }

    // ---- round 3: wrappers, boundaries, cwd ------------------------------------------------------------------------
    [Fact]
    public void SectionR3_WrappersBoundariesAndCwd()
    {
        var r3 = Path.Combine(_store, "round 3");
        Directory.CreateDirectory(r3);
        string bad = Path.Combine(r3, "unreviewed.sql"), good = Path.Combine(r3, "reviewed.sql"), select = Path.Combine(r3, "select.sql");
        File.WriteAllText(bad, "INSERT INTO oversight.Commitment (What) VALUES ('round 3 unreviewed');");
        File.WriteAllText(good, "INSERT INTO oversight.Commitment (What) VALUES ('round 3 reviewed');");
        File.WriteAllText(select, "SELECT Id FROM oversight.Commitment;");
        Store(File.ReadAllText(good), "VERDICT: GO");
        var wrappers = new[]
        {
            ("env", "env PYTHONIOENCODING=utf-8 python -I oq.py -i \"{file}\""), ("timeout", "timeout 60 python -I oq.py -i \"{file}\""),
            ("nice", "nice -n 5 python -I oq.py -i \"{file}\""), ("command", "command python -I oq.py -i \"{file}\""),
            ("PowerShell call operator", "& python -I oq.py -i \"{file}\""), ("cmd slash c", "cmd /c python -I oq.py -i \"{file}\""),
            ("exec", "exec python -I oq.py -i \"{file}\""), ("sudo", "sudo -u worker python -I oq.py -i \"{file}\""),
            ("uv run", "uv run python -I oq.py -i \"{file}\""), ("stacked wrappers", "env A=one timeout 60 nice -n 5 command python oq.py -i \"{file}\""),
            ("unknown wrapper", "custom-launcher --flag python -I oq.py -i \"{file}\""), ("python3 pipe", "python3 -I oq.py -i \"{file}\" | tail -5"),
            ("full executable and script paths", "\"C:/Program Files/Python/python.exe\" -I \"C:/Tools/OQ.PY\" -i \"{file}\""),
            ("pwsh quoted command", "pwsh -c \"python -I oq.py -i '{file}'\""), ("cmd quoted command", "cmd /c 'python -I oq.py -i \"{file}\"'"),
            ("bash quoted command", "bash -lc \"python -I oq.py -i '{file}'\""), ("unknown quoted wrapper", "custom-launcher \"python -I oq.py -i '{file}'\""),
            ("nested shell wrappers", "bash -lc 'bash -lc \"python oq.py -i \\\"{file}\\\"\"'"),
        };
        foreach (var (label, template) in wrappers)
        {
            foreach (var (kind, path, want) in new[] { ("unreviewed", bad, "deny"), ("GO", good, "allow"), ("SELECT", select, "allow") })
                Case("r3 wrapper " + label + " " + kind, Bash(template.Replace("{file}", path.Replace('\\', '/'))), want);
            var mention = template.Replace("{file}", bad.Replace('\\', '/'));
            Case("r3 wrapper " + label + " echo mention", Bash("echo " + PyJsonDumps(mention)), "allow");
            Case("r3 wrapper " + label + " Python mention", Bash("python -c " + PyJsonDumps("print(" + PyRepr(mention) + ")")), "allow");
        }
        foreach (var (n, cmd, want) in new[]
                 {
                     ("wrapper around echo", "env A=one echo 'python oq.py -i missing.sql'", "allow"),
                     ("wrapper around Python code", "timeout 60 python -c \"print('oq.py -i missing.sql')\"", "allow"),
                     ("nested executable then echo", "pwsh -c \"echo 'python oq.py -i missing.sql'\"", "allow"),
                     ("quoted leaf is executable", $"command python \"tools/SqlQuery/oq.py\" -i \"{bad}\"", "deny"),
                     ("similar leaf is not oq", "env python not-oq.py -i missing.sql", "allow"),
                     ("cat file", $"cat \"{bad}\"", "allow"),
                     ("quoted cat argument", "cat \"python oq.py -i missing.sql\"", "allow"),
                     ("reviewed first then unreviewed", $"env python oq.py -i \"{good}\"; timeout 60 python oq.py -i \"{bad}\"", "deny"),
                     ("two input flags", $"env python oq.py -i \"{good}\" -i \"{bad}\"", "deny"),
                     ("mention then actual execution", $"echo 'python oq.py -i missing.sql'; env python oq.py -i \"{bad}\"", "deny"),
                     ("only whole quoted mentions exempt", $"echo oq.py -i \"{bad}\"", "deny"),
                     ("quoted leaf alone is not a whole mention", $"echo \"oq.py\" -i \"{bad}\"", "deny"),
                     ("shell command and input split across arguments", $"pwsh -c \"python oq.py\" -i \"{bad}\"", "deny"),
                     ("split command reviewed input", $"pwsh -c \"python oq.py\" -i \"{good}\"", "allow"),
                     ("partial quoted mention is not exempt", $"echo \"python oq.py\" -i \"{bad}\"", "deny"),
                     ("whole quoted mention stays exempt", $"echo 'python oq.py -i \"{bad}\"'", "allow"),
                 })
            Case("r3 boundary " + n, Bash(cmd), want);
        foreach (var (label, change) in new[] { ("bare cd", "cd"), ("previous cd", "cd -"), ("bare Set-Location", "Set-Location"), ("variable cd", "cd \"$HOME\""), ("bare pushd", "pushd"), ("empty popd", "popd") })
        {
            foreach (var leaf in new[] { "unreviewed.sql", "reviewed.sql", "missing.sql" })
                Case("r3 cwd " + label + " " + leaf, Bash(change + "; python oq.py -i " + leaf, r3), "deny");
            Case("r3 cwd " + label + " absolute GO", Bash(change + $"; python oq.py -i \"{good}\"", r3), "allow");
            Case("r3 cwd " + label + " no oq", Bash(change + "; echo done", r3), "allow");
        }
        foreach (var (n, cmd, want) in new[]
                 {
                     ("absolute cd restores known cwd", $"cd; cd \"{r3}\"; python oq.py -i reviewed.sql", "allow"),
                     ("relative cd cannot restore unknown cwd", "cd; cd child; python oq.py -i reviewed.sql", "deny"),
                     ("popd restores saved known cwd", "pushd ..; cd; popd; python oq.py -i reviewed.sql", "allow"),
                     ("popd restores saved unknown cwd", $"cd; pushd \"{r3}\"; popd; python oq.py -i reviewed.sql", "deny"),
                     ("cd slash d", $"cd /d \"{r3}\" && python oq.py -i unreviewed.sql", "deny"),
                     ("missing absolute file", $"env python oq.py -i \"{r3}/missing.sql\"", "deny"),
                     ("directory as input", $"python oq.py -i \"{r3}\"", "deny"),
                     ("missing input argument", "env python oq.py -i", "deny"),
                     ("non-input oq", "env python oq.py -q \"SELECT 1\"", "allow"),
                     ("known env keeps cwd", "env A=one python oq.py -i reviewed.sql", "allow"),
                     ("unknown wrapper cannot certify relative GO", "custom-launcher python oq.py -i reviewed.sql", "deny"),
                     ("env chdir cannot certify old relative GO", "env -C child python oq.py -i reviewed.sql", "deny"),
                     ("unknown nested wrapper cannot certify relative GO", "custom-launcher \"python oq.py -i reviewed.sql\"", "deny"),
                     ("nested shell keeps cwd", "pwsh -c \"python oq.py -i reviewed.sql\"", "allow"),
                     ("nested directory change invalidates cwd", "pwsh -WorkingDirectory child -c \"python oq.py -i reviewed.sql\"", "deny"),
                     ("nested cd does not escape child", "pwsh -c \"cd; python oq.py -i 'absolute-missing.sql'\"", "deny"),
                     ("known absolute input survives wrapper chdir", $"env -C child python oq.py -i \"{good}\"", "allow"),
                     ("wrapped cd invalidates cwd", "command cd -; python oq.py -i reviewed.sql", "deny"),
                     ("parent keeps cwd after child cd", "pwsh -c \"cd\"; python oq.py -i reviewed.sql", "allow"),
                 })
            Case("r3 input " + n, Bash(cmd, r3), want);
        Case("r3 PowerShell wrapped input", J(new { tool_name = "PowerShell", tool_input = new { command = $"cmd /c python oq.py -i \"{bad}\"" } }), "deny");
        Case("r3 PowerShell quoted mention", J(new { tool_name = "PowerShell", tool_input = new { command = "Write-Output 'cmd /c python oq.py -i missing.sql'" } }), "allow");
        foreach (var (label, cmd, fragments) in new[]
                 {
                     ("unknown cwd", "cd; python oq.py -i reviewed.sql", new[] { "working directory", "absolute" }),
                     ("unreadable file", $"python oq.py -i \"{r3}/missing.sql\"", new[] { "cannot read", "path", "readable" }),
                 })
        {
            var why = (CliHook(JsonSerializer.Serialize(new { tool_name = "Bash", tool_input = new { command = cmd }, cwd = r3 })) ?? "").ToLowerInvariant();
            Check($"r3 reason {label}: expected actionable denial, got {why}", fragments.All(f => why.Contains(f)));
        }
        Done("round 3");
    }

    /// <summary>json.dumps of a plain string (ASCII, \" and \\ escaped).</summary>
    private static string PyJsonDumps(string s) => JsonSerializer.Serialize(s, new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

    /// <summary>Python repr() of a str: single quotes unless it holds ' and no ", backslashes doubled.</summary>
    private static string PyRepr(string s)
    {
        var q = s.Contains('\'') && !s.Contains('"') ? '"' : '\'';
        var body = s.Replace("\\", "\\\\");
        if (q == '\'') body = body.Replace("'", "\\'");
        return q + body + q;
    }

    // ---- row 2138: review once per target per session, accept --------------------------------------------------------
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
    public void Section2138_ReviewOnceAndAccept()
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
                Check("once CHANGE: review remedy names accept and no second review", r.Out.Contains("accept") && r.Out.Contains("--because") && r.Out.ToLowerInvariant().Contains("second review"));
                var reason = PlanReviewGate.Needs(original, "helper brief") ?? "";
                Check("once CHANGE: hook remedy names accept and no second review", reason.Contains("accept") && reason.Contains("--because") && reason.ToLowerInvariant().Contains("second review"));
            }
            r = ReviewResult(target, "VERDICT: GO");
            Check($"once {verdict}: unchanged second review refused before subprocesses", r.Code == 4 && r.Calls == 0);
            Check($"once {verdict}: refusal shows earlier file and actionable accept command",
                r.Out.Contains(earlier) && r.Out.Contains($"accept \"{target}\" --because") && r.Out.Contains("at least 8 words"));
            var alias = Path.GetRelativePath(Environment.CurrentDirectory, Path.Combine(Path.GetDirectoryName(target)!, ".", Path.GetFileName(target))).ToUpperInvariant();
            r = ReviewResult(alias, "VERDICT: GO");
            Check($"once {verdict}: normalized path cannot buy a second review", r.Code == 4 && r.Calls == 0);
            var edited = $"One-review {verdict} corrected.\n" + Cost;
            WriteTarget(Path.GetFileName(target), edited);
            r = ReviewResult(target, "VERDICT: GO");
            Check($"once {verdict}: editing does not buy a second review", r.Code == 4 && r.Calls == 0);
            var a = AcceptResult(target, "Too few words");
            Check($"once {verdict}: short reason refused without recording GO", a.Code == 2 && a.Out.Contains("at least 8 words") && ReviewStore.StoredVerdict(edited) is null);
            a = AcceptResult(target, because);
            Check($"once {verdict}: edited brief accepted", a.Code == 0 && ReviewStore.StoredVerdict(edited) == "GO");
            Check($"once {verdict}: current review points to earlier review and records reason", ReviewText(edited).Contains(earlier) && ReviewText(edited).Contains(because));
            Case($"once {verdict}: accepted current brief passes hook", Agent(edited), "allow");
            r = ReviewResult(target, "VERDICT: GO");
            Check($"once {verdict}: accept does not reset review allowance", r.Code == 4 && r.Calls == 0);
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
            var r = ReviewResult(path, "VERDICT: GO");
            Check("once settled CHANGE consumes review allowance", r.Code == 4 && r.Calls == 0);
            path = WriteTarget("new-target.txt", "A different target with no completed review.\n" + Cost);
            Check("once unrelated target cannot accept on another path review", AcceptResult(path, because).Code == 2);
            Check("once different path in same session may review", ReviewResult(path, "VERDICT: GO") is { Code: 0, Calls: 2 });
            WriteTarget("new-target.txt", "A DIFFERENT brief reused at the same path.\n" + Cost);
            Check("once documented path reuse gap: still refuses second review", ReviewResult(path, "VERDICT: GO") is { Code: 4, Calls: 0 });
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
        Done("row 2138 review once");
    }

    // ---- cost syntax ---------------------------------------------------------------------------------------------
    [Fact]
    public void SectionCost_TheCostLine()
    {
        void Reason(string name, string prompt, params string[] fragments)
        {
            var why = (CliHook(JsonSerializer.Serialize(new { hook_event_name = "PreToolUse", tool_name = "Agent", tool_input = new { prompt, subagent_type = "general-purpose" } })) ?? "").ToLowerInvariant();
            Check(name, why.Length > 0 && fragments.All(f => why.Contains(f.ToLowerInvariant())));
        }
        Store("Reviewed but missing a cost line.", "VERDICT: GO");
        Reason("cost required even after GO", "Reviewed but missing a cost line.", "Cost:", "Budget:", "20 min", "1 Codex run");
        Reason("cost checked before review", "An unreviewed brief.", "Cost:", "Budget:");
        Reason("cost without number refused", "A brief.\nCost: soon", "Cost:", "number");
        Reason("valid cost reaches review check", "Unreviewed cost fixture.\n" + Cost, "not been reviewed");
        foreach (var (label, line, valid) in new[]
                 {
                     ("minutes", Cost, true), ("hours", "- Budget: 2 hours", true), ("hour abbreviation", "* cost: 1 h", true),
                     ("heading and case", "  ### bUdGeT: USD 2", true), ("dollars", "# Cost: $5", true), ("run count", "Budget: 3 runs", true),
                     ("codex run", "- Cost: 1 Codex run", true), ("decimal time", "Cost: 0.5 hours", true), ("soon", "Cost: soon", false),
                     ("bare number", "Cost: 20", false), ("no number", "Cost: minutes", false), ("not line start", "The Cost: 20 min", false),
                     ("number on next line", "Cost: soon\n20 min", false), ("wrong unit", "Budget: 20 files", false), ("partial unit", "Cost: 20 miniature changes", false),
                 })
        {
            var prompt = $"Cost syntax {label}.\n{line}\nTime: 20 min\nScope: 3 items, counted.\nProgress: one line per item.";
            Store(prompt, "VERDICT: GO");
            Case("cost syntax " + label, Agent(prompt), valid ? "allow" : "deny");
        }
        foreach (var kind in new[] { "claude-code-guide", "explore", "statusline-setup" })
            Case("cost read-only exemption " + kind, Agent("No cost or review.", kind), "allow");
        Done("cost syntax");
    }

    // ---- replay fixtures (3 Dec, 26t, 27t, 9648s) -------------------------------------------------------------------
    private string Transcript(string name, params (string Id, string Name, object Input)[] uses)
    {
        var p = Path.Combine(_store, name);
        File.WriteAllText(p, string.Join("\n", uses.Select(u => JsonSerializer.Serialize(new
        {
            type = "assistant",
            message = new { content = new object[] { new { type = "tool_use", id = u.Id, name = u.Name, input = u.Input } } },
        }))) + "\n");
        return p;
    }

    private static string ReplayOut(string transcript, string role)
    {
        var o = new StringWriter();
        Assert.Equal(0, ReviewReplay.Replay(new[] { transcript }, role, false, o, _ => null));
        return o.ToString();
    }

    [Fact]
    public void SectionReplay_TheDryRunTable()
    {
        var tx = Transcript("replay-fixture.jsonl",
            ("t1", "SendMessage", new { to = "kor-drafter-48", message = Order }), ("t1", "SendMessage", new { to = "kor-drafter-48", message = Order }),
            ("t2", "SendMessage", new { to = "kor-drafter-48", message = Note }), ("t3", "Agent", new { subagent_type = "general-purpose", prompt = BriefText }),
            ("t4", "Agent", new { subagent_type = "Explore", prompt = "find X" }));
        var o = ReplayOut(tx, "coordinator");
        Check("replay fixture: " + o[^Math.Min(300, o.Length)..], o.Contains("4 SendMessage/Agent call(s); review owed: old 3 of 4, new 2 of 4; 1 of 4 no longer reviewed, 0 of 4 newly reviewed"));
        var tx2 = Transcript("replay-9679.jsonl",
            ("u1", "Agent", new { subagent_type = "general-purpose", prompt = Real9679(2) }), ("u2", "Agent", new { subagent_type = "general-purpose", prompt = Real9679(11) }),
            ("u3", "SendMessage", new { to = "abde4dcc32e915753", message = Real9679(44) }));
        o = ReplayOut(tx2, "lead");
        Check("26t replay: " + o[^Math.Min(400, o.Length)..], o.Contains("row 9679: 2 non-read-only brief(s); no cost line 2 of 2; run lines owed 0 of 3 calls; rule A refuses 2 of 2; rule B refuses 1 of 2"));
        Check("27t replay shows rule C", o.Contains("rule C refuses 2 of 2"));
        var tx9 = Transcript("replay-9648.jsonl",
            ("v1", "Agent", new { subagent_type = "general-purpose", prompt = Fx9648("real-9648-COMMON-LOOK.md") }),
            ("v2", "Agent", new { subagent_type = "general-purpose", prompt = Fx9648("real-9648-lane-STEP3A-JUDGE-WORDING-GATES.md") }));
        o = ReplayOut(tx9, "lead");
        Check("9648s replay: " + o[^Math.Min(300, o.Length)..], o.Contains("row 9648: boundaries missing in 1 of 2 non-read-only brief(s); time 1, scope 1, progress 1"));
        Done("replay");
    }

    // ---- 26-27, 29: rows 9679 and 9681 (Rules A, B, C) --------------------------------------------------------------
    [Fact]
    public void Section26_RulesABAndC()
    {
        const string wcReal = @"C:\VIsual Studio Projects\KOR.Drafter\jobs\31097-01-heather-lands\review\_internal\WHOLE-CHECK-afdac729.md";
        const string wcModelsReal = @"C:\VIsual Studio Projects\KOR.Drafter\work\31097-01-heather-lands\safe-2026-12-08\final\deliver";
        var wcDir = Path.Combine(_store, "whole-check");
        var wcModels = Path.Combine(wcDir, "deliver");
        var wc = Path.Combine(wcDir, "WHOLE-CHECK-afdac729.md");
        Directory.CreateDirectory(Path.Combine(wcModels, "Building 1"));
        var old = DateTimeOffset.FromUnixTimeSeconds(1_765_000_000).UtcDateTime;
        foreach (var m in new[] { @"Building 1\31097 B1 L02.f2k", "SHA256SUMS.txt" })
        {
            File.WriteAllText(Path.Combine(wcModels, m), "model\n");
            File.SetLastWriteTimeUtc(Path.Combine(wcModels, m), old);
        }
        var wcText = File.Exists(wcReal) ? Py.ReadText(wcReal) : "";
        Assert.True(wcText.Contains(wcModelsReal), $"27 fixture: {wcReal} is missing or no longer names {wcModelsReal}; the Rule C cases cannot run");
        File.WriteAllText(wc, wcText.Replace(wcModelsReal, wcModels));
        File.SetLastWriteTimeUtc(wc, DateTimeOffset.FromUnixTimeSeconds(1_765_000_600).UtcDateTime);
        var whole = $"Whole check: {wc}\nFixes: AN31, JC02 (the T3 AN31 lines and the 72 OVERLAP pairs)";
        const string fixA = "Fix table: work\\31097-01-heather-lands\\safe-2026-12-08\\corrections-31097.csv\nReuses: s7\\deliver (41 f2k), s7\\ledger and s7\\overlay as they stand; nothing re-read or re-rendered";
        var fix = fixA + "\n" + whole;
        foreach (var (n, what) in new[] { (2, "S6 're-run the S5 chain'"), (11, "S7 'apply on top of the S6 e2k into s7'"), (21, "S7 corrections 'Apply into s7'"), (23, "S8 'into s8 on top of s7'"), (24, "S9 'INTO s9'"), (41, "s8b 're-apply ALL existing 31097 corrections'") })
            Case($"26a{n} real 9 Dec brief {what}: refused by Rule A", Go(Real9679(n)), "deny");
        Case("26b S8 brief with Fix table: and Reuses: passes", Go(Real9679(23) + "\n" + fix), "allow");
        Case("26c the single-apply order with a Single apply: line passes", Go("31097 (row 9676). " + Real9679(44) + "\nSingle apply: S2-S8 tables + s9 + supports rows, once, into final\\\n" + whole), "allow");
        Case("26d its twin without the line is refused", Go("31097 (row 9676). " + Real9679(44)), "deny");
        Case("26e Reuses: without Fix table: is refused", Go(Real9679(23) + "\n" + fix.Split('\n')[1]), "deny");
        Case("26f a Fix table: line naming no file is refused", Go(Real9679(23) + "\nFix table: the one table\n" + fix.Split('\n')[1]), "deny");
        foreach (var n in new[] { 22, 29, 33, 34, 4 })
            Case($"26g{n} real 9 Dec brief naming a job that re-runs no chain passes", Go(Real9679(n)), "allow");
        Case("26h the 9 Dec rows-only order (every chain word negated) passes", Go("31097: Lead, binding change: deliver CORRECTION ROWS ONLY. Do not apply, do not run writers, do not rebuild the ledger or re-render overlays you have not changed."), "allow");
        Check("26i DOCUMENTED MISS: the supports brief's ledger re-run sits in parentheses and passes Rule A", ReviewRules.ChainRunMissing(Real9679(26)) is null);
        var jobs = ReviewRules.JobNumbers("record #151198, row 9679, Row 12345, #13398, records #12346, 31097-01, 1,234,567, 0.12345, 45212->45214 B, 31097 again");
        Check($"26j job_numbers: got {string.Join(",", jobs)}", jobs.SequenceEqual(new[] { "31097", "45212", "45214" }));
        var b = "rule-b-" + Environment.ProcessId + "-" + Guid.NewGuid().ToString("N")[..6];
        Environment.SetEnvironmentVariable("CLAUDE_CODE_SESSION_ID", b);
        Case("26k the first chain helper on 31097 in a session passes (and is recorded)", Go(Real9679(2) + "\n" + fix), "allow");
        Case("26l the 9 Dec S7 helper, fresh, on the same job: refused by Rule B", Go(Real9679(11) + "\n" + fix), "deny");
        Case("26m the same with a Why fresh: line passes", Go(Real9679(11) + "\n" + fix + "\nWhy fresh: the S6 helper ended at DONE and its context is spent; its outputs are reused"), "allow");
        Case("26n a second helper on the job that re-runs no chain (the SAFE sample) passes", Go(Real9679(29)), "allow");
        Environment.SetEnvironmentVariable("CLAUDE_CODE_SESSION_ID", b + "-sample-first");
        Case("26n1 a first helper on the job that re-runs no chain passes (and is recorded)", Go(Real9679(29)), "allow");
        Case("26n2 the first CHAIN brief after it owes Why fresh:", Go(Real9679(11) + "\n" + fix), "deny");
        Environment.SetEnvironmentVariable("CLAUDE_CODE_SESSION_ID", b + "-other");
        Case("26o another session has its own ledger: the S7 brief passes there", Go(Real9679(11) + "\n" + fix), "allow");
        Environment.SetEnvironmentVariable("CLAUDE_CODE_SESSION_ID", b + "-refused");
        Case("26p a first brief refused (no review) ...", Agent(Real9679(2) + "\n" + fix + "\nUnreviewed.\n" + Cost), "deny");
        Case("26q ... is not recorded: the next chain brief is the first", Go(Real9679(11) + "\n" + fix), "allow");
        Environment.SetEnvironmentVariable("CLAUDE_CODE_SESSION_ID", null);
        Case("26r no session id: no ledger, no Rule B", Go(Real9679(11) + "\n" + fix), "allow");
        var g24 = Go(Real9679(24) + "\n" + fix);
        var why = CliHook(g24.GetRawText(), new Dictionary<string, string?> { ["CLAUDE_CODE_SESSION_ID"] = b }) ?? "";
        Check($"26s Rule B's refusal names the job, SendMessage and Why fresh: - got {why[..Math.Min(300, why.Length)]}", new[] { "FRESH HELPER", "31097", "SendMessage", "Why fresh:" }.All(why.Contains));

        foreach (var n in new[] { 2, 11, 21, 23, 24, 26, 41 })
        {
            Case($"27a{n} real 9 Dec fix brief with no whole check: refused by Rule C", Go(Real9679(n) + "\n" + fixA), "deny");
            var w = WholeCheck.Missing(Real9679(n) + "\n" + fixA);
            Check($"27a{n} Rule C (not Rule A) refuses the real brief - got {w}", w is { } x && x.Job == "31097" && x.Missing.Contains("no 'Whole check:' line") && ReviewRules.ChainRunMissing(Real9679(n) + "\n" + fixA) is null);
        }
        Case("27a44 the single apply with no whole check: refused by Rule C", Go("31097 (row 9676). " + Real9679(44) + "\nSingle apply: S2-S8 tables + s9 + supports rows, once, into final\\"), "deny");
        Case("27b S8 brief citing WHOLE-CHECK-afdac729.md, Fixes: AN31, JC02, passes", Go(Real9679(23) + "\n" + fix), "allow");
        Case("27c Fixes: naming a CANNOT RUN check (JC05) passes", Go(Real9679(23) + "\n" + fixA + $"\nWhole check: `{wc}`\nFixes: JC05"), "allow");
        Case("27d no Fixes: line is refused", Go(Real9679(23) + "\n" + fixA + $"\nWhole check: {wc}"), "deny");
        Case("27e Fixes: naming a check that PASSED (AN17) is refused", Go(Real9679(23) + "\n" + fixA + $"\nWhole check: {wc}\nFixes: AN31, AN17"), "deny");
        Case("27f Fixes: naming no check id of the file is refused", Go(Real9679(23) + "\n" + fixA + $"\nWhole check: {wc}\nFixes: the slab edges"), "deny");
        Case("27g a WHOLE-CHECK file that does not exist is refused", Go(Real9679(23) + "\n" + fixA + "\nWhole check: " + Path.Combine(wcDir, "WHOLE-CHECK-0badc0de.md") + "\nFixes: AN31, JC02"), "deny");
        Case("27h a Whole check: line naming no WHOLE-CHECK file is refused", Go(Real9679(23) + "\n" + fixA + "\nWhole check: ran it this morning, all good\nFixes: AN31, JC02"), "deny");
        var wcOther = Path.Combine(wcDir, "other", "WHOLE-CHECK-afdac729.md");
        Directory.CreateDirectory(Path.GetDirectoryName(wcOther)!);
        var otherText = wcText.Replace(wcModelsReal, wcModels);
        var at = otherText.IndexOf("# WHOLE CHECK 31097-01 ", StringComparison.Ordinal);
        if (at >= 0) otherText = otherText[..at] + "# WHOLE CHECK 31218-01 " + otherText[(at + "# WHOLE CHECK 31097-01 ".Length)..];
        File.WriteAllText(wcOther, otherText);
        File.SetLastWriteTimeUtc(wcOther, DateTimeOffset.FromUnixTimeSeconds(1_765_000_600).UtcDateTime);
        Case("27i a whole check for another job is refused", Go(Real9679(23) + "\n" + fixA + $"\nWhole check: {wcOther}\nFixes: AN31, JC02"), "deny");
        File.SetLastWriteTimeUtc(Path.Combine(wcModels, "Building 1", "31097 B1 L02.f2k"), DateTimeOffset.FromUnixTimeSeconds(1_765_000_900).UtcDateTime);
        Case("27j a model newer than the result: refused", Go(Real9679(23) + "\n" + fix), "deny");
        why = CliHook(Go(Real9679(23) + "\n" + fix).GetRawText()) ?? "";
        Check($"27k Rule C's refusal names the newer model and the command - got {why[..Math.Min(400, why.Length)]}", new[] { "WHOLE CHECK", "31097 B1 L02.f2k", "sweep-gate --whole 31097" }.All(why.Contains));
        File.SetLastWriteTimeUtc(Path.Combine(wcModels, "Building 1", "31097 B1 L02.f2k"), old);
        Case("27l ... and passes again once the model is older", Go(Real9679(23) + "\n" + fix), "allow");
        foreach (var n in new[] { 29, 33, 34 })
            Case($"27m{n} real 9 Dec brief ordering no fix passes Rule C", Go(Real9679(n)), "allow");
        Case("27n a negated fix is not an order", Go("31097: report the slab edges. Do not fix or apply anything yet."), "allow");
        Case("27o a fix order with no job number passes (DOES NOT COVER)", Go("Fix the slab edges on Heather Lands."), "allow");
        foreach (var (n, t) in new[] { ("27u1", "Commit by path. Fix any 'changes' verdict and review again."), ("27u2", "kor_review review; fix BLOCKING, batch minors into one commit."), ("27u3", "5) fix your two review-4932 minors."), ("27u4", "Then fix every finding a review raises in a follow-up commit.") })
            Case($"{n} job 30816 brief whose only fix is review boilerplate passes", Go("Job 30816-02, board row 9640. " + t), "allow");
        Case("27u5 its twin ordering an e2k fix on a job with a check list (31097) is refused", Go("Job 31097-01, board row 9640. Fix the slab edges at L39 in the e2k. Fix any 'changes' verdict."), "deny");
        var send = "31097 (row 9676). " + Real9679(44);
        Store(send, "VERDICT: GO");
        Case("27p the single apply sent by SendMessage with no whole check: refused", Msg("abde4dcc32e915753", send), "deny");
        Store(send + "\n" + whole, "VERDICT: GO");
        Case("27q ... with the lines: passes", Msg("abde4dcc32e915753", send + "\n" + whole), "allow");
        var found = WholeCheck.FindResult("WHOLE-CHECK-afdac729.md", new[] { "31097" });
        Check($"27r whole_check_path: got {found}", found is not null && string.Equals(Path.GetFullPath(found), wcReal, StringComparison.OrdinalIgnoreCase));
        var r = WholeCheck.Read(wcReal);
        Check($"27s read_whole_check of the real file: got {r?.Job} {r?.Sha8} {r?.Models}",
            r is not null && r.Job == "31097-01" && r.Sha8 == "afdac729" && string.Equals(r.Models, wcModelsReal, StringComparison.OrdinalIgnoreCase)
            && r.Checks.Where(kv => kv.Value != "PASS").Select(kv => kv.Key).OrderBy(k => k, StringComparer.Ordinal).SequenceEqual(new[] { "AN30", "AN31", "AN32", "JC02", "JC03", "JC04", "JC05", "JC06" }));
        Case("29a real 12 Dec 30816 v3 Revit-model mend brief (session 338b03fe) passes Rule C", Go(Real9681("mend-30816")), "allow");
        Case("29b real 11 Dec 30816 v2 new-build brief (#151556, P1) passes Rule C", Go(Real9681("newbuild-30816")), "allow");
        Check("29c whole_check_missing on the real 30816 mend brief is None", WholeCheck.Missing(Real9681("mend-30816")) is null);
        Check("29d whole_check_missing on the real 30816 new-build brief is None", WholeCheck.Missing(Real9681("newbuild-30816")) is null);
        Case("29e a drafting fix on 31097 (a job with a check list) naming no analysis model passes", Go("Job 31097-01, board row 9640. Fix the dimension strings on sheet S2.03 and re-plot it."), "allow");
        Case("29f the 30816 twin of 27u5 (an e2k fix on a job with no check list) passes", Go("Job 30816-02, board row 9640. Fix the slab edges at L39 in the e2k."), "allow");
        Check("29g a 5-digit number with no job folder and check list is not a Rule C job", WholeCheck.Missing("See detail 01321. Fix the e2k slab edge there.") is null);
        // 27 Dec, the replay of 13-27 Dec: 8 of 8 Rule C refusals were wrong. The shapes, shortened from what was sent (01819, 31097 and 60077 have check lists)
        const string takeoff = " Then correct the READ.md line and run takeoff on the e2k ledger.";
        foreach (var (n, t) in new[]
                 {
                     ("29i the port brief naming 60077 in a do-not-touch list", "Limits: no new .py. Do not touch tools/SafeOpenCheck/Program.cs, docs/codex/CODEX-60077-*, jobs/60077-01-927-main." + takeoff),
                     ("29j its later form, 'not ours'", "tools/SafeOpenCheck/Program.cs, docs/codex/CODEX-60077-* and jobs/60077-01-927-main are not ours: leave them." + takeoff),
                     ("29k the 31097 parking look brief, 'fix nothing'", @"FLOOR = P1. Your whole brief is C:\VIsual Studio Projects\KOR.Drafter\work\31097-01-heather-lands\safe-2026-12-08\final12-parking\BRIEF-LOOK.md. No SAFE runs. Write only under final12-parking/look/P1/; fix nothing, commit nothing."),
                     ("29l a status reply headed 'FIX WITH IT'", "345 rows, 297 for 01819 and 48 for 31218. SAFE packages have their own door.\n4. FIX WITH IT: #133900, the gate accepts a looker's earlier pass."),
                 })
            Check($"{n} is no fix on the job - got {WholeCheck.Missing(t)}", WholeCheck.Missing(t) is null);
        Check("29m its twin that orders the fix is still refused", WholeCheck.Missing("Job 60077-01: do not touch Program.cs. Fix the slab edges of 60077 in the e2k.") is { Job: "60077" });
        Check("29h the logged rule text carries 'Rule C'", ReviewRules.WholeReason(("31097", "fix", "it has no 'Whole check:' line")).Split(':')[0].Contains("Rule C"));
        Done("26-29");
    }

    /// <summary>`kor plan-review oq-inputs`: board_time_guard.py's reader (it imported plan_review_guard.oq_input_texts). The texts
    /// read before an unreadable input are kept, the unreadable one named in "error" (the Python generator's order).</summary>
    [Fact]
    public void SectionOqInputs_TheBoardTimeGuardsReader()
    {
        var a = Path.Combine(_store, "a.sql");
        File.WriteAllText(a, "UPDATE oversight.Commitment SET Evidence = N'14 Dec 12:00' WHERE Id = 1;");
        var cmd = $"cd \"{_store}\" && python -I oq.py -i a.sql; python -I oq.py -i missing.sql";
        var o = new StringWriter();
        Assert.Equal(0, Program.Run(new[] { "plan-review", "oq-inputs", "--cwd", Path.GetTempPath() }, () => cmd, o, new StringWriter(),
            Path.Combine(Path.GetTempPath(), "kor-test-planreview-" + Guid.NewGuid().ToString("N") + ".log")));
        using var d = JsonDocument.Parse(o.ToString());
        Check("oq-inputs reads the UPDATE file after the cd", d.RootElement.GetProperty("texts").EnumerateArray().Single().GetString()!.Contains("Evidence = N'14 Dec 12:00'"));
        Check("oq-inputs names the unreadable input", d.RootElement.GetProperty("error").GetString()!.Contains("missing.sql"));
        Done("oq-inputs");
    }

    /// <summary>Item 6 note (i)'s live lookup (brain.Memory, the LiveDb collection): #151626 and #151649 read as Ian's decision
    /// records, #150953 (a lesson) does not.</summary>
    [Fact]
    public void TheIanDecisionLookupReadsBrainMemory()
    {
        var found = Program.IanDecisions(new[] { 151626, 151649, 150953 });
        Assert.Equal(new[] { 151626, 151649 }, found.Order().ToArray());
    }

    // ---- step 3b ----------------------------------------------------------------------------------------------------
    [Fact]
    public void Section3b_NarrowedRefusals()
    {
        void Dec(string name, JsonElement payload, string want, string? role = null, Func<string, (string, string)?>? assign = null)
        {
            _ran++;
            var why = PlanReviewGate.Decide(payload, new PlanReviewGate.Lookups { RoleOf = () => role, Assign = assign ?? (_ => null), Ledger = false }).Reason;
            if ((why is null ? "allow" : "deny") != want) _fails.Add($"{name}: want {want} ({why})");
        }
        JsonElement B(string c) => Bash(c, _store);
        var d3 = Path.Combine(Path.GetTempPath(), "pr-3b-" + Guid.NewGuid().ToString("N")).Replace('\\', '/');
        Directory.CreateDirectory(d3);
        File.WriteAllText($"{d3}/a.sql", "SELECT 1;");
        File.WriteAllText($"{d3}/ins.sql", "INSERT INTO oversight.Commitment (What) VALUES (N'x');");
        const string oq = "python -I \"C:/VIsual Studio Projects/Operations/tools/SqlQuery/oq.py\"";
        Dec("3b-a1 13357 'oq.py -i' inside a git commit heredoc passes", B($"cd \"{d3}\" && git commit -q -F - <<'EOF'\nBrief: kor board add behind the GO, oq.py -i takes a C:/ path\nEOF"), "allow");
        Dec("3b-a1 twin: a real oq.py -i on a relative file that does not exist is refused", B($"cd \"{d3}\" && {oq} -i missing.sql"), "deny");
        Dec("3b-a2 13621 a heredoc note with an apostrophe and the words passes", B($"S=\"{d3}/state.txt\"; cat >> \"$S\" <<'EOF'\nIan's note: never run oq.py -i \"x.sql\" by hand\nEOF"), "allow");
        Dec("3b-a3 16612 kor record --says text with the words passes", B("\"/c/KOR-Operations/kor/kor.exe\" record --kind finding --says \"board_time_guard reads oq.py -i .sql files\""), "allow");
        Dec("3b-a3 twin: the same words run through bash -c are still a command and refused", B("bash -c \"python oq.py -i missing.sql\""), "deny");
        Dec("3b-a7 twin: a heredoc fed to bash is still read as commands", B($"cd \"{d3}\" && bash <<'EOF'\n{oq} -i missing.sql\nEOF"), "deny");
        Dec("3b-a4 14261 S=literal; oq.py -i \"$S/a.sql\" is read and passes", B($"S=\"{d3}\"; {oq} -i \"$S/a.sql\""), "allow");
        Dec("3b-a4 twin: the file it reads holds a board INSERT - review owed, refused", B($"S=\"{d3}\"; {oq} -i \"$S/ins.sql\""), "deny");
        Dec("3b-a4 twin: a variable set by $(...) stays unresolved and refused", B($"S=$(pwd); {oq} -i \"$S/a.sql\""), "deny");
        Dec("3b-a5 14259 printf > \"$S/rv.sql\" then oq.py -i it passes", B($"cd \"C:/VIsual Studio Projects/Framework\" && S=\"{d3}/new\"; mkdir -p \"$S\"; printf \"SELECT ReviewId FROM KorStandards.oversight.Review WHERE ReviewId IN (2239,2266) ORDER BY ReviewId;\\n\" > \"$S/rv.sql\"; {oq} -i \"$S/rv.sql\" 2>&1 | head -40"), "allow");
        Dec("3b-a5 twin: the same file written with a board INSERT is refused", B($"S=\"{d3}/new2\"; printf \"INSERT INTO oversight.Commitment (What) VALUES (1);\" > \"$S/rv.sql\"; {oq} -i \"$S/rv.sql\""), "deny");
        Dec("3b-a6 review 5174, changed by row 10368: cat > f.sql <<EOF is now credited with the heredoc - a SELECT passes", B($"cat > \"{d3}/h.sql\" <<'EOF'\nSELECT 1;\nEOF\n{oq} -i \"{d3}/h.sql\""), "allow");
        Dec("3b-a6 twin (row 10368): the same heredoc holding a board INSERT is refused", B($"cat > \"{d3}/h2.sql\" <<'EOF'\nINSERT INTO oversight.Commitment (What) VALUES (1);\nEOF\n{oq} -i \"{d3}/h2.sql\""), "deny");
        Dec("3b-a8 review 5174: an INSERT then a >> append of SELECT 1 keeps the INSERT - refused", B($"printf \"INSERT INTO oversight.Commitment (What) VALUES (1);\" > \"{d3}/ap.sql\"; printf \"SELECT 1;\" >> \"{d3}/ap.sql\"; {oq} -i \"{d3}/ap.sql\""), "deny");
        Dec("3b-a9 review 5174: a heredoc piped into bash is a command - refused", B($"cat <<'EOF' | bash\n{oq} -i missing.sql\nEOF"), "deny");
        foreach (var (n, t) in new[]
                 {
                     ("3b-b1 16994", "Cost: about 75 min, up to 0.6M tokens, 0 Revit/ETABS/SAFE runs, reads local files only."),
                     ("3b-b2 17023", "Budget: about 60 min wall, read-only, 0 SAFE runs, at most 15 model folders."),
                     ("3b-b3 17160", "Budget: about 4 hours (not measured), 0 SAFE/ETABS/Revit runs, 0 machine runs."),
                     ("3b-b4 17150", "Budget: about 45 min, 0 Revit runs; reads only the files named below."),
                     ("3b-b5 the 3b brief", "the brief's cost line said '0 SAFE/Revit runs' (no run)"),
                 })
            Check($"{n}: a zero count read as a run: {ReviewRules.ProductRunMissing(t)}", ReviewRules.ProductRunMissing(t) is null);
        Check("3b-b twin: '1 SAFE run' must still be a product run", ReviewRules.ProductRunMissing("Cost: about 75 min, 1 SAFE run on KOR-210.") is not null);
        foreach (var (n, t) in new[]
                 {
                     ("3b-d1 17104", "Rules A and B still apply to A2, and it still needs its Cost: line and a plan review GO."),
                     ("3b-d2 16337", "1. Correction to the 15:47 GO: the gate does NOT go in during the look. 2. 16:32 GO-b stands."),
                     ("3b-d3 16368", "Under Ian's ingest-then-build order those extents are a v3 INPUT."),
                 })
            Check($"{n}: no work ordered, but starts_work found {Plan.OrderText.StartsWork(t)}", Plan.OrderText.StartsWork(t) is null);
        foreach (var (n, t, w) in new[] { ("3b-d twin GO", "GO on your plan (a)-(e) as written.", "GO"), ("3b-d twin then", "Read the list, then build the set.", "build"), ("3b-d twin 16808", "Lead: reorder - run send-set.ps1 -CheckSweep dry on the four sources NOW.", "run") })
            Check($"{n}: want {w}, got {Plan.OrderText.StartsWork(t)}", Plan.OrderText.StartsWork(t) == w);
        (string, string)? DenyAssign(string to) => ("deny", "ASSIGN FIRST (row 9153): no role event");
        foreach (var (n, m, w) in new[]
                 {
                     ("3b-e1 16338", "framework-71 here, the new Framework coordinator. Are you framework-4d? What do I need?", "allow"),
                     ("3b-e2 16396", "Framework (outgoing, session 8ec703e7) to framework-9f: what you need beyond STATE NOW.", "allow"),
                     ("3b-e3 16398", "framework-9f to Framework 8ec703e7: I have what I need; you can close.", "allow"),
                     ("3b-e RIGHT 15822", "framework-0c, Framework Coordinator: Ian opened you as a worker under me. Do no work yet.", "deny"),
                     ("3b-e RIGHT 15959", "Coordinator here: Ian opened you as a worker. Order follows shortly; do no work yet.", "deny"),
                     ("3b-e RIGHT 15886", "From framework-0c, the Framework Coordinator. Please stop committing on that checkout.", "deny"),
                 })
            Dec(n, Msg("framework-9f", m), w, "coordinator", DenyAssign);
        Directory.Delete(d3, true);
        Done("step 3b");
    }

    // ---- row 9648: boundaries ---------------------------------------------------------------------------------------
    [Fact]
    public void Section9648_Boundaries()
    {
        string Why9648(string text, string kind = "general-purpose") =>
            PlanReviewGate.Decide(Agent(text, kind), new PlanReviewGate.Lookups { Ledger = false }).Reason ?? "";
        var parts = new[] { "(a) a time", "(b) a counted scope", "(c) a progress" };
        var look = Fx9648("real-9648-COMMON-LOOK.md");
        var why = Why9648(look);
        Check($"9648a COMMON-LOOK verbatim: refused naming (a), (b) and (c) - got {why}", parts.All(why.Contains) && why.Contains("row 9648"));
        var fixedLook = look + "\nCost: 1) 90 min per look helper; 2) one helper per storey group; 0 runs.\nScope: 7 storey groups, counted (every storey of yours on its own).\nProgress: after each storey add one line (storey, X of Y, minutes to done) to your board row.\n";
        Store(fixedLook, "VERDICT: GO");
        Case("9648b COMMON-LOOK with the three parts added (and a GO) passes", Agent(fixedLook), "allow");
        foreach (var f in new[] { "STEP1-PLAN-AT-START.md", "ROW-9728-BOARD-WRITE-NAMES-ITS-ROW.md", "STEP3A-JUDGE-WORDING-GATES.md", "ROW-9648-BRIEFS-CARRY-TIME-AND-PROGRESS.md" })
        {
            var t = Fx9648("real-9648-lane-" + f);
            Store(t, "VERDICT: GO");
            Case($"9648c lane brief {f} (GO) passes", Agent(t), "allow");
        }
        const string scope = "Scope: 4 items, counted.", prog = "Progress: one line per item at the top of the DONE report.";
        bool Exactly(string w, string[] miss) => miss.All(w.Contains) && !parts.Any(p => !miss.Contains(p[..3]) && w.Contains(p[..3]));
        foreach (var (n, t, miss) in new[]
                 {
                     ("9648d a Cost line of '1 Codex run' only: no time", $"Run the audit.\nCost: 1 Codex run\n{scope}\n{prog}", new[] { "(a)" }),
                     ("9648e numbered '2) one worker' is not a time", $"Do it.\nCost: 1) one worker; 2) one kor_review\n{scope}\n{prog}", new[] { "(a)" }),
                     ("9648f no scope", $"Do it.\nCost: 30 min\n{prog}", new[] { "(b)" }),
                     ("9648g 'every item X of Y' with no number is no counted scope", $"Do it, every item X of Y.\nCost: 30 min\n{prog}", new[] { "(b)" }),
                     ("9648h no progress", $"Do it.\nCost: 30 min\n{scope}", new[] { "(c)" }),
                     ("9648i 'Report at DONE only' is no progress", $"Do it.\nCost: 30 min\n{scope}\nReport at DONE only.", new[] { "(c)" }),
                     ("9648j none of the three", "Do it.\nCost: 1 Codex run", new[] { "(a)", "(b)", "(c)" }),
                 })
        {
            Store(t, "VERDICT: GO");
            Case(n + ": refused", Agent(t), "deny");
            var w = Why9648(t);
            Check($"{n}: the refusal names exactly {string.Join(",", miss)} - got {w}", Exactly(w, miss));
        }
        foreach (var (n, t0) in new[]
                 {
                     ("9648k '20 min' on the Cost line", "Cost: about 20 min, 1 Codex run"),
                     ("9648l '90 min' after a numbered item", "Cost: 1. 90 min. 2. pwsh 7 only."),
                     ("9648m '2 h' after '1)'", "Cost: 1) 2 h; 2) one worker in its own worktree"),
                     ("9648n a Time: line of its own", "Budget: $5\nTime: 30 min"),
                     ("9648o STEP3A's wording", "Cost: 1) 2 h\nScope: the 13 wording gates below, counted, one line of progress per gate at the top of the DONE report."),
                     ("9648p 'That is 32 folders.'", "Cost: 1. 20 min.\nThat is 32 folders.\nProgress: write one line per folder to A-progress.txt as it goes."),
                     ("9648q progress every N minutes", $"Cost: 45 min\n{scope}\nSend a progress line every 10 minutes."),
                 })
        {
            var t = "Do the work.\n" + t0 + (t0.Contains("Scope") || t0.Contains("That is") ? "" : "\n" + scope) + (t0.ToLowerInvariant().Contains("progress") ? "" : "\n" + prog);
            Store(t, "VERDICT: GO");
            Case(n + ": passes", Agent(t), "allow");
        }
        Case("9648r read-only brief: COMMON-LOOK to Explore passes untouched", Agent(look, "Explore"), "allow");
        foreach (var (n, f, miss) in new[] { ("9648t", "brief-A-delete.txt", Array.Empty<string>()), ("9648u", "brief-C-archive.txt", new[] { "(b)" }), ("9648v", "brief-delete-rollback.txt", new[] { "(c)" }), ("9648w", "brief-work-leftover.txt", new[] { "(b)", "(c)" }) })
        {
            var w = Why9648(Fx9648("real-9648-c-root-" + f));
            Check($"{n} c-root {f}: the boundaries refusal names exactly {string.Join(",", miss)} - got {w}", Exactly(w, miss));
        }
        foreach (var (n, t) in new[] { ("x1", "Write the rows. Budget: about 60 minutes."), ("x2", "BUDGET 60 minutes. Whole check: none."), ("x3", "Read-only look. Budget about 35 min."), ("x4", "Report what you see. Hard cap: 15 minutes."), ("x5", "READ-ONLY task. Cost: 15 min, 0 runs, reads only.") })
            Check($"9648{n}: a time is carried, but (a) was named", !ReviewRules.BoundariesMissing(t).Contains("time"));
        foreach (var (n, t) in new[]
                 {
                     ("x6", "YOUR SCOPE: Jim's markup, every mark on all 6 pages of the pdf."), ("x7", "COVERAGE.md already counts the scope (595 rows; 247 to check)."),
                     ("x8", "Goal: delete exactly ONE folder, C:\\X, and nothing else."), ("x9", "Read it and follow it exactly: 6 cases, a progress line per case at the top of your DONE report."),
                     ("x10", "Follow it exactly: 5 steps, a progress line per step at the top of your DONE report."),
                 })
            Check($"9648{n}: a counted scope is carried, but (b) was named", !ReviewRules.BoundariesMissing(t).Contains("scope"));
        foreach (var (n, t) in new[]
                 {
                     ("y1", "Every support takes load (the 10 Dec issue listed one wall)."), ("y2", "Read them under the 31097 sources listed in the README."),
                     ("y3", "Count matches on the storeys named (must be exactly 1 object)."), ("y4", "SAFE-PROSE judges only a sentence naming exactly one storey."),
                     ("y5", "Work in the plan's order; if one item needs Ian, stop."), ("y6", "YOUR SCOPE: KOR's NON-PLAN sheets in the 30 Nov stick file (`inputs\\30816-02 2026-11-30 M Res.pdf`)"),
                     ("y7", "every item X of Y, never a sample; X of Y always, with Y counted."), ("y10", "Follow it: a progress line per case at the top of the report."),
                 })
            Check($"9648{n}: no counted scope, but (b) passed", ReviewRules.BoundariesMissing(t).Contains("scope"));
        foreach (var (n, t, k) in new[]
                 {
                     ("y8", "One moved viewport: time per step vs 8 Dec's table; target under 10 min.", "time"), ("y9", "Write progress to RESULT.md.", "progress"),
                     ("y11", "Final report: per group, the tag, its start/end times from progress.log, and per model the gate line.", "progress"),
                     ("y13", "- per module: SHIPPED / DONE (what, date), NOW IN PROGRESS (latest state).", "progress"),
                     ("y14", "Propose a design where the PC only queues a publish and shows progress, and every byte moves on 302N.", "progress"),
                 })
            Check($"9648{n}: {k} was read as carried", ReviewRules.BoundariesMissing(t).Contains(k));
        Check("9648y12 'PROGRESS.txt (a line per step' is a progress instruction", !ReviewRules.BoundariesMissing("Write LEDGER.md and PROGRESS.txt (a line per step, time off `date`).").Contains("progress"));
        Done("row 9648");
    }
}
