using System.Text;
using System.Text.Json;
using Kor.Operations.Framework.Board;
using Kor.Operations.Framework.PlanReview;
using Xunit;
using Xunit.Abstractions;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// D9 fix pass, worker FA, group W1 (Framework lanes/2026-12-26/D9B-FIX-LIST.md; Codex response 1, F1.1-F1.14): the
/// plan_review refusals part A judged WRONG, fixed by class, each with its part-A RIGHT twin kept. The prompts, messages and
/// commands are the part-A calls re-cut whole from their transcripts (ids in each case name), with only the brief / SQL
/// file paths moved to a temporary folder; the brief files themselves are fixtures written here.
/// COMPARES: allow/deny of PlanReviewGate.Decide (a temporary review store, no ledger), ReviewRules.BriefShapeReason and
/// NewWorkInFollowUp, and the F1.6 refusal's words.
/// DOES NOT COMPARE: the hook's logging; the live store's verdicts at the time of each part-A call (the store is a fixture);
/// whether a helper later read the same bytes of its brief.
/// SAME-CLASS FAULT IT WOULD MISS: a hand-over that adds work with no work word ("then tidy the other worktrees") passes
/// on the brief's GO; a wrapper's restated Goal that is wider than the brief's is not compared.
/// Runs in the LiveDb collection because it sets PLAN_REVIEW_DIR (process-wide).
/// </summary>
[Collection(LiveDb.Name)]
public sealed class PlanReviewD9Tests : IDisposable
{
    private readonly ITestOutputHelper _out;
    private readonly string _store;
    private readonly string _dir;
    private readonly string? _oldStore = Environment.GetEnvironmentVariable("PLAN_REVIEW_DIR");
    private readonly string? _oldSession = Environment.GetEnvironmentVariable("CLAUDE_CODE_SESSION_ID");
    private readonly List<string> _fails = new();
    private int _ran;

    public PlanReviewD9Tests(ITestOutputHelper output)
    {
        _out = output;
        _store = Path.Combine(Path.GetTempPath(), "plan-review-d9-" + Guid.NewGuid().ToString("N"));
        _dir = Path.Combine(_store, "scratchpad");   // the re-cut commands name the scratchpad unquoted
        Directory.CreateDirectory(_dir);
        Environment.SetEnvironmentVariable("PLAN_REVIEW_DIR", _store);
        Environment.SetEnvironmentVariable("CLAUDE_CODE_SESSION_ID", null);
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("PLAN_REVIEW_DIR", _oldStore);
        Environment.SetEnvironmentVariable("CLAUDE_CODE_SESSION_ID", _oldSession);
        try { Directory.Delete(_store, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static JsonElement J(object o) => JsonSerializer.SerializeToElement(o);
    private void Verdict(string text, string v) => File.WriteAllText(Path.Combine(_store, BoardReview.TextSha(text) + ".txt"), $"(1) ...\nVERDICT: {v}\n", new UTF8Encoding(false));
    private void Go(string text) => Verdict(text, "GO");
    private string D => _dir.Replace('\\', '/');

    private string? Why(JsonElement payload, string? role = null) =>
        PlanReviewGate.Decide(payload, new PlanReviewGate.Lookups { RoleOf = () => role, Assign = _ => null, Ledger = false }).Reason;

    private void Case(string name, JsonElement payload, string want, string? role = null)
    {
        _ran++;
        string? why;
        try { why = Why(payload, role); }
        catch (Exception e) { _fails.Add($"{name}: threw {e.GetType().Name}: {e.Message}"); return; }
        var got = why is null ? "allow" : "deny";
        if (got != want) _fails.Add($"{name}: want {want}, got {got} ({(why ?? "")[..Math.Min(260, (why ?? "").Length)]})");
    }

    private void Check(string name, bool ok, string detail = "")
    {
        _ran++;
        if (!ok) _fails.Add(name + (detail.Length > 0 ? ": " + detail : ""));
    }

    private void Done(string section)
    {
        _out.WriteLine($"{section}: {_ran - _fails.Count} of {_ran} cases as wanted");
        Assert.True(_fails.Count == 0, $"{section}: {_ran - _fails.Count} of {_ran}\n" + string.Join("\n", _fails));
    }

    private static JsonElement Agent(string prompt, string? cwd = null) =>
        J(new { tool_name = "Agent", tool_input = new { description = "d9", prompt, subagent_type = "general-purpose" }, cwd });

    private string Brief(string name, string text, string? verdict = "GO")
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllText(path, text, new UTF8Encoding(false));
        if (verdict is not null) Verdict(Py.ReadText(path), verdict);
        return path;
    }

    // a GO'd brief of the GO-FX.txt shape (fixture): its own budget, counted scope and progress
    private const string FxBrief = "# BRIEF - FX\nGoal: branch fin-r17-fx holds origin/develop 9500eb41.\nScope: 4 steps, counted.\n(1) Merge. (2) Live comparison. (3) Review. (4) Report.\n" +
                                   "Budget: 2 hours, 1 build-and-test round, up to 4 live runs, about 6 review calls and 3 confirm runs.\n" +
                                   "Progress: one line per step in NEW/progress-fx.txt with the time read from `date`, at least every 15 minutes.\n";

    // part A 22650 (wrong), re-cut: the launch prompt that hands over a GO'd .txt brief
    private static string P22650(string brief) =>
        $"Your brief, accepted by plan review, is {brief}. Read it whole and carry it out exactly.\n" +
        "Goal: branch fin-r17-fx holds origin/develop 9500eb41, matches live Deltek, and has every commit settled.\n" +
        "Done when: the 4 steps in the brief are done and the final counts are reported.\n" +
        "Scope: 4 steps, counted in the brief.\n" +
        "Budget: 120 minutes.\n" +
        "Progress: one line per step in progress-fx.txt in that folder, at least every 15 minutes.";

    // part A 22646 (right), re-cut
    private static string P22646(string brief) =>
        $"Read {brief} whole, including the ADDED part at its end, and carry it out exactly. It is your full brief.\n" +
        "Goal: branch fin-r17-fx holds origin/develop 9500eb41, matches live Deltek, and has every commit settled, ready for the lead's deciding run.\n" +
        "Done when: the 4 steps in the brief are done and the final counts are reported.\n" +
        "Scope: 4 steps, counted in the brief; worktrees Operations-fin-fx and Operations-review3 only. No push, no deploy, no database script.\n" +
        "Budget: 120 minutes, 1 build-and-test round, up to 4 live runs, about 6 review calls, 6 confirm runs.\n" +
        "Progress: one line per step in progress-fx.txt in that scratchpad, at least every 15 minutes.\n" +
        "Report at most 200 words, once, at the end; report a true fault at once.";

    // part A 22203 (wrong), re-cut: a backslash .md path, no boundary lines of its own
    private static string P22203(string brief) =>
        "You are a temporary fix worker for the Operations lead (board rows 10464 and 10473, KOR Financials). Your whole brief, already plan-reviewed GO, " +
        $"is the file {brief}; its reviewer's notes, also binding, are NOTES-A.md in the same folder. Read both in full, then execute the brief directly, " +
        "to its done-when and within its budget, and finish with the report it asks for. Do not spawn agents, push, release, deploy, write to a database or start the app.\n";

    // part A 21008 (right), re-cut: its own Serves/Cost/Scope/Progress lines come BEFORE it names its brief
    private static string P21008(string brief) =>
        "You are a temporary builder for the Framework lead.\n" +
        "Serves: Ian's decision #157387 (\"yes x3\") on rows 10366, 10367, 10368.\n" +
        "Cost: 1) 3 hours at most (an estimate, not measured); 2) 1 kor install; 3) kor_review per commit range (about $0.3-0.6 each).\n" +
        "Scope, counted: 3 rows.\n" +
        "Progress: one line per row (row, X of 3, minutes) appended to C:\\VIsual Studio Projects\\Framework\\lanes\\2026-12-20\\PROGRESS-FRAMEWORK-THREE-LIVE.md; message the lead only at DONE or for a DECISION.\n" +
        $"Your whole brief is {brief} (plan review GO) - read it whole first and follow it exactly. If a guard refuses you, stop and report its words. Your final reply is the DONE report the brief describes, or the DECISION.";

    // part A 23066 (wrong), re-cut: a Binding line after the hand-over
    private static string P23066(string brief) =>
        $"Your brief, accepted by plan review, is {brief}. Read it whole and carry it out exactly.\n" +
        "Goal: every item of board row 10571 is fixed with a test, shown not to be a fault, or marked on screen as an assumption, on branch fin-r24-words.\n" +
        "Done when: each item has its outcome and evidence, tests green, every commit approved, and the branch head is reported.\n" +
        "Scope: the items of row 10571, counted in the brief.\n" +
        "Budget: 150 minutes.\n" +
        "Progress: one line per step in progress-r10571.txt in that folder, at least every 15 minutes.\n" +
        "Binding: the second reader's notes at the end of the brief: four Daler texts, grep every on-screen string, the named assertions may be updated to the new words.";

    [Fact]
    public void F1_1_ALaunchThatHandsOverAGoBriefRidesOnItsGo()
    {
        var fx = Brief("GO-FX.txt", FxBrief).Replace('\\', '/');
        Case("22650 MustAllow: hands over a GO'd .txt brief, restating its bounds", Agent(P22650(fx)), "allow");
        var prompt = Brief("PROMPT-FX.md", FxBrief + "\nADDED 22 Dec: also confirm runs 4 to 6.\n", verdict: null).Replace('\\', '/');
        Case("22646 MustRefuse: the named brief (with its ADDED part) holds no GO", Agent(P22646(prompt)), "deny");
        Go(Py.ReadText(prompt));
        Case("22646 ...the same once that brief holds a GO passes", Agent(P22646(prompt)), "allow");

        var fixA = Brief("FIX-A.md", "# BRIEF - FIX A\nCost: 1) 90 minutes at most; 2) 0 deploys.\nScope: 5 items, counted.\nProgress: one line per item to progress-a.txt.\n");
        Case("22203 MustAllow: 'Your whole brief, already plan-reviewed GO, is the file X.md' with no bounds of its own", Agent(P22203(fixA)), "allow");
        Case("22203 ...the same with the brief's path relative to the payload cwd", Agent(P22203("FIX-A.md"), _dir), "allow");

        var three = Brief("BRIEF-FRAMEWORK-THREE-LIVE.md", "# BRIEF\nCost: 1) 3 hours at most (an estimate, not measured); 2) 1 kor install; 4) kor_review per range (about $0.3-0.6 each); 0 Revit.\n" +
                                                         "Scope, counted: 3 rows.\nProgress: one line per row (row, X of 3, minutes).\n");
        Case("21008 KEEP: its own Serves/Cost/Scope/Progress before the brief - a brief of its own, unreviewed", Agent(P21008(three)), "deny");
        var why = Why(Agent(P21008(three))) ?? "";
        Check("21008 ...the refusal says the prompt is a brief of its own", why.Contains("a brief of its own", StringComparison.Ordinal), why);
        Go(P21008(three));
        Case("21008 ...and passes once the prompt itself holds a GO", Agent(P21008(three)), "allow");

        var r71 = Brief("GO-R10571.txt", "# BRIEF - row 10571\nScope: the 15 items of row 10571, counted.\nBudget: 150 minutes, 2 review calls.\nProgress: one line per step.\n").Replace('\\', '/');
        Case("23066 MustAllow: a Binding line after the hand-over (the scope counted in the brief)", Agent(P23066(r71)), "allow");

        // what still refuses
        Case("a wrapper whose time is above the brief's is new work", Agent(P22650(fx).Replace("Budget: 120 minutes.", "Budget: 180 minutes.")), "deny");
        Case("a wrapper that orders work of its own is new work", Agent(P22650(fx) + "\nThen push the branch and deploy the app."), "deny");
        Case("a wrapper that adds a Codex run the brief does not hold is new work", Agent(P22650(fx).Replace("Budget: 120 minutes.", "Budget: 120 minutes, 2 Codex runs.")), "deny");
        Case("a wrapper that orders a new board row is new work", Agent(P22650(fx) + "\nAdd a board row for the follow-up."), "deny");
        Case("a wrapper naming a product run is new work", Agent(P22650(fx) + "\nRun the model in ETABS."), "deny");
        Case("a GO'd file named without 'your brief' lends no GO", Agent(P22650(fx).Replace("Your brief, accepted by plan review, is", "See")), "deny");
        File.AppendAllText(fx, "Edited after its GO.\n");
        Case("a brief edited after its GO no longer carries it", Agent(P22650(fx)), "deny");
        var change = Brief("GO-CH.txt", FxBrief + "x\n", verdict: "CHANGE").Replace('\\', '/');
        Case("a brief whose verdict is CHANGE lends no GO", Agent(P22650(change)), "deny");
        Check("WrapperAddsWork: over 2000 characters is not a hand-over",
            ReviewRules.WrapperAddsWork(P22650(fx) + new string('x', 2100), FxBrief) is not null);

        // 21350 (right): a prompt whose own verdict is CHANGE still refuses with the CHANGE words
        var w2 = "You are a temporary worker (fin-w2) for the Operations lead, board row 10466.\nCost: about 4 h at most.\nScope, counted: 18 findings.\nProgress: one ledger row per finding, written as each is finished.";
        Verdict(w2, "CHANGE");
        why = Why(Agent(w2)) ?? "";
        Check("21350 KEEP: the second reader said CHANGE", why.Contains("said CHANGE", StringComparison.Ordinal), why);

        // the shared resolver: a SendMessage follow-up naming a GO'd .txt brief rides on it too
        var follow = "From the Framework lead: GO on phase 5's swap and on. Cost: inside the brief's budget. Scope: phases 5 to 7 of your brief. " +
                     $"Your brief: {Brief("BRIEF-LANE.txt", "# BRIEF - lane\nCost: 1 h\nScope: 3 rows.\n")} (plan review GO). Read the TEST file first, then push the swap and run phase 6's checks. " +
                     string.Concat(Enumerable.Repeat("The lead read the release log and the test output; both agree with your report. ", 4));
        Case("a coordinator's follow-up naming its GO'd .txt brief passes (row 10368's resolver)", J(new { tool_name = "SendMessage", tool_input = new { to = "Lane X", message = follow } }), "allow", "coordinator");
        Done("D9 F1.1 hand-over to a GO'd brief");
    }

    private const string Helper = "a01c089f7a4cd9b37";
    private const string HelperBrief = "You are the deciding-run helper.\nCost: 180 minutes\nScope: 4 steps, counted.\nProgress: one line per step.";

    private string Transcript(string helper, string prompt)
    {
        var path = Path.Combine(_store, "session-" + Guid.NewGuid().ToString("N") + ".jsonl");
        var use = new { type = "assistant", message = new { role = "assistant", content = new object[] { new { type = "tool_use", id = "toolu_d9", name = "Agent", input = new { description = "x", prompt, subagent_type = "general-purpose" } } } } };
        var result = new { type = "user", message = new { role = "user", content = new object[] { new { tool_use_id = "toolu_d9", type = "tool_result", content = new object[] { new { type = "text", text = $"agentId: {helper} (internal ID)" } } } } } };
        File.WriteAllLines(path, new[] { JsonSerializer.Serialize(use), JsonSerializer.Serialize(result) });
        return path;
    }

    // part A 22769 (wrong), re-cut whole
    private const string M22769 = "Follow-up from the lead. Cost: inside the brief's budget (67 of 180 minutes used). Read only: no code change, no commit, no dotnet run (the deciding run holds all three slots until about 19:05).\n" +
        "Your report says \"LiveScreenFigures failed live: tile 414,955.31 against GL tab 818,979.37; not investigated.\" Investigate it now from what is already on disk and from the code:\n" +
        "1. The exact test name, the command and environment you ran, the time, the commit, and the full failure message (paste it, up to 30 lines).\n" +
        "2. What the two numbers are: which tile, which GL tab figure, which period and company each covers, by file:line. Are they meant to be equal? Is one a month and the other a year to date, or one net of something?\n" +
        "3. Is this test part of the release gate's live proof (DeltekProofLiveTests), which passed at 9500eb41 at 15:00 and at 38da30bf at 17:31? If not, when did it last pass, and does it pass in the full run logs (it would be skipped without KOR_FINANCIALS_RENDER_LIVE)?\n" +
        "4. Your judgement, with the evidence: a wrong figure on a screen, a test that compares two things that differ by design, a timing difference from Deltek changing, or a fault of your own run (for example the test ran in the middle of your edits, or against a stale build). If Deltek must be read to tell, write the one read-only SQL you would run and what each outcome would mean; do not run a dotnet test.\n" +
        "Write the answer to C:/Users/ilalonde/AppData/Local/Temp/claude/s/377987893740/scratchpad/livescreen-finding.md and report in at most 120 words, verdict first.";

    [Fact]
    public void F1_12_ARestatedBudgetIsNotANewOne()
    {
        Go(HelperBrief);
        var tx = Transcript(Helper, HelperBrief);
        Case("22769 MustAllow: 'Cost: inside the brief's budget (67 of 180 minutes used)' to a helper on a GO'd brief",
            J(new { tool_name = "SendMessage", tool_input = new { to = Helper, message = M22769 }, transcript_path = tx }), "allow");
        Check("21132 MustAllow: 'inside the order's budget (<file>: 90 minutes, ...)' is no new budget",
            ReviewRules.NewWorkInFollowUp("GO from the lead. Cost: inside the order's budget (lanes/2026-12-20/ORDER-SD-10427-302N-TEST-COPY.md: 90 minutes, 1 KOR-302N Revit 2024 session, 0 fleet publish).") is null);
        foreach (var (id, line) in new[]
                 {
                     ("21131", "Cost: 1) 90 minutes at most (an estimate, not measured); 2) 1 KOR-302N Revit 2024 session; 0 fleet publish, 0 changes on any other PC."),
                     ("22209", "Budget: 30 minutes, narrow runs plus the MCP tests if you touch shared text, 0 live runs. Progress: one line per item in progress-a.txt."),
                     ("23690", "BUDGET: 60 minutes. I am at my context limit: write your report to report-ship.txt in that folder as well, and ask nobody anything."),
                     ("23975", "Cost: 1) 20 minutes at most (an estimate, not measured); 2) 0 runs; 3) ONE kor_review over the new commit (about $0.1)."),
                     ("synthetic", "Cost: inside the brief's budget, plus 30 minutes more."),
                 })
            Check($"{id} KEEP: a new number on the Cost/Budget line is new work", ReviewRules.NewWorkInFollowUp(line) is not null, line);
        Case("a numbered new budget after the restatement still refuses",
            J(new { tool_name = "SendMessage", tool_input = new { to = Helper, message = M22769.Replace("(67 of 180 minutes used).", "(67 of 180 minutes used). Budget: 40 minutes more.") }, transcript_path = tx }), "deny");
        Done("D9 F1.12 restated budget");
    }

    [Fact]
    public void F1_7_To_F1_10_BriefShapeInItsOtherPhrasings()
    {
        void Shape(string id, string text, string? lacks)
        {
            var why = ReviewRules.BriefShapeReason(text);
            var missing = ReviewRules.BoundariesMissing(text);
            var ok = lacks is null ? why is null : missing.Contains(lacks) || (lacks == "cost" && !ReviewRules.HasCostLine(text));
            Check($"{id}: want {(lacks is null ? "shape passes" : "lacks " + lacks)}", ok, why ?? "(passes)");
        }
        // F1.7 + F1.9: 23710 (wrong), its boundary sentences re-cut
        Shape("23710 MustAllow 'Time budget:' and 'none needed beyond your final report'",
            "READ ONLY. Look at 4 pictures and report; change nothing, run no builds, no tests. Time budget: 5 minutes. Scope: exactly 4 pictures. Progress: none needed beyond your final report.", null);
        Shape("23689 KEEP: an inline 'BUDGET:' mid-line is not a Cost line",
            "Scope: 7 steps, counted. BUDGET: 60 minutes, no new build beyond the scripts named. READ FIRST, last 12 lines: state.md.\nProgress: one line per step (time off `date`, step, X of 7, your estimate of the minutes to done) to progress-ship.txt.", "cost");
        Shape("21138 KEEP: an inline 'Budget:' inside a sentence is not a Cost line",
            "You are a temporary prep worker for the Operations lead. Your job is OFFLINE ONLY: write the video scripts and run their own offline check. Budget: 90 min (a cap; STOP and report if passed).\nScope: 6 script files, counted.\nProgress: one line per item, times read off `date`, in PROGRESS.md (new file).", "cost");
        // F1.9
        Shape("20807 MustAllow 'Progress: none needed; report once at the end.'",
            "Cost: about 5 min, one PDF read.\nScope: the 4 report items below, counted.\nProgress: none needed; report once at the end.\n1. Page count, and how many pages the content actually takes.", null);
        Shape("21140 MustAllow 'Progress: when each item finishes, write one line'",
            "Cost: about 90 min (a cap; STOP and report if passed), 1 worker, 0 filming.\nScope: 6 script files, counted below, plus 6 offline --check runs and 1 progress file.\n" +
            "Progress: when each item finishes, write one line (item, X of 8, minutes to done) to C:\\Users\\ilalonde\\Documents\\KOR Demo Videos\\PROGRESS-FINANCIALS-HOWTO-PREP.md (a new file). The 8 items are the 6 scripts, the check run, and DONE.", null);
        Shape("22104 MustAllow 'one line when each part is written'",
            "Scope: 5 parts, counted, from files in that scratchpad.\nBudget: 20 minutes, no builds, no live runs.\nProgress: one line when each part is written, in progress-sumdata.txt in that scratchpad. Do not message the lead.", null);
        Shape("21345 KEEP: 'Progress: one line appended to X.md; report ... only at DONE' names no when",
            "Cost: 1) 15 minutes at most (an estimate, not measured); 2) 0 runs; 3) 1 kor_review (about $0.1).\nScope, counted: 1 item.\n" +
            "Progress: one line appended to C:\\VIsual Studio Projects\\Framework\\lanes\\2026-12-20\\PROGRESS-SD-START-FOLDER.md; report to the lead only at DONE or for a DECISION.", "progress");
        Shape("23210 KEEP: 'Progress lines, with times read from date, go in ...' names no when",
            "Scope, counted: 8 items.\nBudget: 90 minutes, at most 12 narrow test runs, 1 app filter run, 3 review calls. Progress lines, with times read from date, go in progress-marks.txt. Final report at most 200 words, faults first.", "progress");
        Shape("21139 KEEP: 'PROGRESS. One line per item' (no label colon, the cadence in the next sentence)",
            "Cost: about 90 min (a cap; STOP and report if passed), 1 worker.\nScope: 6 script files, counted below.\nPROGRESS. One line per item, with times read off `date`, in PROGRESS-FINANCIALS-HOWTO-PREP.md (a new file).", "progress");
        // F1.8: 23492 (wrong), re-cut
        Shape("23492 MustAllow 'ITEMS, 6:' heading",
            "BUDGET: 30 minutes, 0 dotnet runs, 0 database writes.\nITEMS, 6:\nEvery new row has What, DoneWhen, State open and a Budget.\nProgress: one line per item (item, X of 6) to progress-board.txt.", null);
        Shape("23241-shaped KEEP: a READ list of files is not a counted scope",
            "BUDGET: 30 minutes, no dotnet run.\nREAD:\nledger-1.md\nledger-2.md\nProgress: one line per file read.", "scope");
        // F1.10: 23415 (wrong), its Scope / Progress / BUDGET lines re-cut
        const string scope23415 = "Scope: the class A rows (a wrong figure on an ordinary read) with verdict TRUE, TRUE* or PARTLY (a verdict written \"TRUE in the code, needs data\" or \"code path TRUE, occurrence not checked\" counts, and so does a two-letter class that holds A, such as \"A, B\", \"C, A\" or \"F, A\"; a SAME AS row is counted once, under its target; add D101 and 1-14a, which are class A and NOT CHECKED) in ledger-1.md, ledger-2.md and ledger-3.md in that folder (parents and sub-rows), counted by you first; plus P6 of ledger-2 (a posted GL line with no ledger rows) and the six unexplained GL lines printed by the gate at 15:35 today.";
        const string rest23415 = "\nProgress: one line every 8 findings (X of Y, minutes to done) to progress-livehit.txt in that folder.";
        Shape("23415 MustAllow: a count-first scope over named files, reported X of Y",
            "BUDGET: 40 minutes, 1 run, 0 dotnet runs; every query has a 55 second timeout.\n" + scope23415 + rest23415, null);
        Shape("synthetic KEEP: 'count whatever problems you find first' names no source",
            "BUDGET: 40 minutes.\nScope: count whatever problems you find first." + rest23415, "scope");
        Shape("synthetic KEEP: a count-first scope with no X of Y report",
            "BUDGET: 40 minutes.\n" + scope23415 + "\nProgress: one line every 8 findings to progress-livehit.txt.", "scope");
        Done("D9 F1.7-F1.10 brief shape");
    }

    private static JsonElement Bash(string c, string? cwd = null) => J(new { tool_name = "Bash", tool_input = new { command = c }, cwd });

    private const string BoardRow = "SET NOCOUNT ON;\nINSERT INTO KorStandards.oversight.Commitment (Owner, What, DoneWhen, State, Budget) VALUES (N'Operations', N'x', N'y', N'open', N'1 h');\n";

    [Fact]
    public void F1_3_F1_14_F1_6_OqInputsWrittenByTheCommandAndCompileChecks()
    {
        var final = Path.Combine(_dir, "board-final.sql");
        File.WriteAllText(final, BoardRow);
        // 22665 (wrong), re-cut with the scratchpad moved: the group writes NOEXEC + GO + the board script, then runs it
        var c22665 = $"cd \"C:/VIsual Studio Projects/Operations\"; N=\"{D}\"\n" +
                     "echo \"$(date '+%H:%M') board-final.sql written; compile check without running, then plan review\" >> $N/progress-board.txt\n" +
                     "grep -nP '[^\\x00-\\x7F]' $N/board-final.sql | head; grep -n '\\$(' $N/board-final.sql | head\n" +
                     "{ echo \"SET NOEXEC ON;\"; echo \"GO\"; cat $N/board-final.sql; } > $N/noexec-check.sql\n" +
                     $"python -I tools/SqlQuery/oq.py --wide -i \"{D}/noexec-check.sql\"; echo \"exit $?\"";
        Case("22665 MustAllow: { echo NOEXEC; echo GO; cat board.sql; } > f, then oq.py -i f (compile only)", Bash(c22665), "allow");
        Case("...the same group without SET NOEXEC ON runs the insert: owes its review", Bash(c22665.Replace("echo \"SET NOEXEC ON;\"; ", "")), "deny");
        Case("...a group member that is not a literal echo or cat (a $ in the echo) leaves the file unread: refused",
            Bash(c22665.Replace("echo \"GO\";", "echo \"GO $L\";")), "deny");
        // 22322 (wrong, NOT fixable here): a group with a for-loop and $L echoes stays refused (cannot read)
        Case("22322 class stays refused: a group holding a loop", Bash($"S=\"{D}\"; \n{{\necho \"SET NOCOUNT ON;\"\nfor L in A B; do\necho \"SELECT '$L';\"\ndone\n}} > \"$S/fx-q2.sql\"; grep -c OPENQUERY \"$S/fx-q2.sql\"\npython -I tools/SqlQuery/oq.py -i \"{D}/fx-q2.sql\" > \"$S/fx.out\" 2>&1; cat \"$S/fx.out\""), "deny");

        // 22667 (wrong), re-cut: the compile-check file on disk
        var check = Path.Combine(_dir, "noexec-check.sql");
        var c22667 = $"cd \"C:/VIsual Studio Projects/Operations\"; python -I tools/SqlQuery/oq.py --wide -i \"{D}/noexec-check.sql\"; echo \"exit $?\"";
        File.WriteAllText(check, "SET NOEXEC ON;\nGO\n" + BoardRow);
        Case("22667 MustAllow: a leading SET NOEXEC ON over the board insert", Bash(c22667), "allow");
        File.WriteAllText(check, "-- compile check\nSET NOEXEC ON;\nGO\n" + BoardRow);
        Case("...a comment before it is still a leading NOEXEC", Bash(c22667), "allow");
        File.WriteAllText(check, "SET NOEXEC ON;\nGO\nSET NOEXEC OFF;\n" + BoardRow);
        Case("KEEP: NOEXEC OFF before the insert restores the review", Bash(c22667), "deny");
        File.WriteAllText(check, "IF 1=1 SET NOEXEC ON;\n" + BoardRow);
        Case("KEEP: a conditional NOEXEC is not a compile check", Bash(c22667), "deny");
        File.WriteAllText(check, "SET NOEXEC ON;\nGO\n:r other.sql\n" + BoardRow);
        Case("KEEP: a sqlcmd directive (:r) can run anything", Bash(c22667), "deny");
        File.WriteAllText(check, "SELECT 1;\nSET NOEXEC ON;\n" + BoardRow);
        Case("KEEP: NOEXEC after a first statement is not leading", Bash(c22667), "deny");

        // 22669 (wrong), re-cut: cp a GO'd board script into the repo, then run the copy by its relative path
        var repo = Path.Combine(_store, "Operations");
        Directory.CreateDirectory(Path.Combine(repo, "docs", "fin-closing-2026-12-22"));
        var msysRepo = "/" + char.ToLowerInvariant(repo[0]) + repo[2..].Replace('\\', '/');
        var msysFinal = "/" + char.ToLowerInvariant(final[0]) + final[2..].Replace('\\', '/');
        var c22669 = $"cd \"{msysRepo}\" && cp {msysFinal} docs/fin-closing-2026-12-22/board-final.sql && date && python -I tools/SqlQuery/oq.py --wide -i \"docs/fin-closing-2026-12-22/board-final.sql\" > {msysRepo}/board-final.out 2>&1; echo \"rc $?\"; cut -c1-330 {msysRepo}/board-final.out; date";
        Case("22669 KEEP-WHILE-UNREVIEWED: cp of an unreviewed board script is read and owes its review", Bash(c22669), "deny");
        Go(Py.ReadText(final));
        Case("22669 MustAllow: cp of a GO'd board script, then oq.py -i the copy", Bash(c22669), "allow");
        var unreviewed = Path.Combine(_dir, "unreviewed.sql");
        File.WriteAllText(unreviewed, BoardRow.Replace("N'x'", "N'other'"));
        Case("MustRefuse (Codex F1.3): cp unreviewed.sql copied.sql && python oq.py -i copied.sql",
            Bash($"cd \"{D}\" && cp unreviewed.sql copied.sql && python oq.py -i copied.sql"), "deny");
        Case("Copy-Item SRC DST is the same copy (PowerShell)",
            J(new { tool_name = "PowerShell", tool_input = new { command = $"Copy-Item '{unreviewed}' '{Path.Combine(_dir, "copied2.sql")}'; python -I oq.py -i '{Path.Combine(_dir, "copied2.sql")}'" } }), "deny");
        // the copies are READ (refused as an unreviewed board row, not as a file the hook cannot read)
        foreach (var (name, cmd) in new[] { ("cp", $"cd \"{D}\" && cp unreviewed.sql copied.sql && python oq.py -i copied.sql"), ("22669 shape, an unreviewed source", c22669.Replace("board-final.sql docs", "unreviewed.sql docs")) })
        {
            var w = Why(Bash(cmd)) ?? "";
            Check($"{name}: the copy is read and owes its review", w.StartsWith("PLAN REVIEW (G3/G4", StringComparison.Ordinal), w);
        }

        // F1.6: accept + oq.py in one call stays refused, and the refusal names the two-call route (21461, re-cut)
        var row = Path.Combine(_dir, "row.sql");
        File.WriteAllText(row, BoardRow.Replace("N'x'", "N'row'"));
        var c21461 = $"cd \"/c/VIsual Studio Projects/Operations\" && /c/KOR-Operations/kor/kor.exe plan-review accept \"{row.Replace('\\', '/')}\" --because \"gate moved to one C# release-check verb over a proof registry, named MCP update step added, proof not run also refuses\" 2>&1 | cut -c1-200; python -I tools/SqlQuery/oq.py -i \"{row.Replace('\\', '/')}\"";
        var why = Why(Bash(c21461)) ?? "";
        Check("21461 KEEP (by design): accept + oq.py in one call is refused", why.Length > 0);
        Check("21461 ...and the refusal says to run the accept as its own call", why.Contains("run the accept as its own call, then oq.py", StringComparison.Ordinal), why);
        Check("...a plain unreviewed oq.py run does not carry the accept words",
            !(Why(Bash($"python -I tools/SqlQuery/oq.py -i \"{row.Replace('\\', '/')}\"")) ?? "").Contains("accept as its own call", StringComparison.Ordinal));
        Done("D9 F1.3/F1.14/F1.6 oq inputs");
    }

    [Fact]
    public void F1_2_F1_4_F1_13_RegressionFixturesThatDoNotReproduceAtThePin()
    {
        // 20911 (wrong at the time, not reproducible at ee96514e): a Git Bash /c/ input path, re-cut with the path moved
        var close = Path.Combine(_store, "close10373.sql");   // the literal command quotes nothing: a path with no space
        // an Evidence-only update: since D9 rule 2 a CLOSE in the file owes a GO (CloseReview), which is not what this case tests
        File.WriteAllText(close, "UPDATE oversight.Commitment SET Evidence = N'x' WHERE Id = 10373;");
        var msys = "/" + char.ToLowerInvariant(close[0]) + close[2..].Replace('\\', '/');
        Case("20911 a /c/ input path is read", Bash($"cd \"/c/VIsual Studio Projects/Operations\" && python -I tools/SqlQuery/oq.py -i {msys} 2>&1 | tail -6"), "allow");
        // 20787: printf > "$TEMP/x.sql" then -i the same (an UPDATE, no board row) - re-cut, its file name moved under TEMP
        var name = "ev3-" + Guid.NewGuid().ToString("N") + ".sql";
        Case("20787 printf > \"$TEMP/f\" then oq.py -i \"$TEMP/f\"",
            Bash("cd \"/c/VIsual Studio Projects/Operations\" && K=\"C:/KOR-Operations/kor/kor.exe\"; S=458ed34b-d2d2-4f59-9ea6-e044aba89a36\n" +
                 $"printf '%s\\n' \"USE KorStandards;\" \"UPDATE oversight.Commitment SET Evidence = CONCAT(ISNULL(Evidence + CHAR(10), ''), N'20 Dec 14:29'), UpdatedAtUtc = SYSUTCDATETIME() WHERE Id = 10365 AND State = 'open';\" \"SELECT Id, State, RIGHT(Evidence, 90) FROM oversight.Commitment WHERE Id = 10365;\" > \"$TEMP/{name}\"; python -I tools/SqlQuery/oq.py --wide -i \"$TEMP/{name}\" | grep -E \"^10365\""),
            "allow");
        // 21011, re-cut whole: a grep pattern naming oq.py -i through xargs -0 is text
        Case("21011 grep pattern through xargs -0", Bash("cd ~/.claude/projects; find . -name \"*.jsonl\" -mtime -8 | wc -l; find . -name \"*.jsonl\" -mtime -8 -print0 | xargs -0 grep -o -h -E \"PLAN REVIEW: (cannot parse an unclosed command quote around oq.py|cannot resolve the oq.py -i input path|cannot read oq.py -i input path|oq.py -i has no input path|command nesting around oq.py)\" 2>/dev/null | sort | uniq -c"), "allow");
        Case("MustRefuse twin (22205 shape): a real run of an unreviewed board insert", Bash($"python -I tools/SqlQuery/oq.py -i \"{D}/row-22205.sql\"".Replace("row-22205.sql", WriteRow("row-22205.sql"))), "deny");
        // 20798, re-cut whole: a follow-up to a helper launched on a GO'd prompt, naming its order file
        const string h = "a01dc8ec52170d25b";
        var launch = "You are the proposal-forms helper.\nCost: 2 h\nScope: 6 steps, counted.\nProgress: one line per step.";
        Go(launch);
        const string m20798 = "From the lead. Serves: Ian's decision #157077 (ian-proposal-forms-simplified-20-dec). The app lock is free: pid 23424 has exited and no Kor.Operations.App is running (its owner read it 15:1x). Resume exactly where your DECISION stopped, as ORDER-SD-PROPOSAL-FORMS.md says: check again that no Kor.Operations.App.exe runs (if one does, STOP), then the on-screen look (suggest a change + propose a new one with a pasted screenshot, zz-sd-check titles, decline both with a reason, shots 17+ looked at), close the app through its window, then push sd-proposal-forms, fast-forward develop (merge origin/develop first if it moved, review), remove the worktree, and report DONE. The Operations lead is waiting for the app after you: say in your report the time you closed it.";
        Case("20798 follow-up inside a GO'd job", J(new { tool_name = "SendMessage", tool_input = new { to = h, message = m20798 }, transcript_path = Transcript(h, launch) }), "allow");
        Case("20798 MustRefuse twin: the same with a new numbered budget (21131's Cost line)", J(new { tool_name = "SendMessage", tool_input = new { to = h, message = m20798 + "\nCost: 1) 90 minutes at most (an estimate, not measured); 2) 1 KOR-302N Revit 2024 session." }, transcript_path = Transcript(h, launch) }), "deny");
        Case("20820 a PowerShell here-string that mentions oq.py -i is text", J(new { tool_name = "PowerShell", tool_input = new { command = C20820 } }), "allow");
        Done("D9 regression fixtures");
    }

    // part A 22662 (wrong, F1.11), re-cut: a web-fetch helper with no Cost line
    private const string P22662 = "Goal: find who the design consultants (especially the STRUCTURAL ENGINEER, also architect) are on Kinetic Design-Build Ltd.'s winning team for two Defence Construction Canada design-build housing contracts awarded about 16 Dec 2026.\n\n" +
        "Fetch and read these, and report exactly what each says (quote the relevant text, give the URL):\n1. https://www.dcc-cdc.gc.ca/industry/contract-activity\n\n" +
        "If a page fails, say so plainly and move on; do not guess. Final answer: a short list of facts found with URLs.";
    // part A 21506 (wrong, F1.21), re-cut whole
    private const string M21506 = "Framework lead: row 10474 [review per commit, again] received. I read it on the board at 19:31 (Owner Framework, open). Framework work is on hold on Ian's word (#157869) while he finishes Financials and SD, so I start it when he lifts the hold, unless he puts it first. Until then your workers can cut the waste by hand: run kor_review.py review once per finished range, never after each commit (#132094: one session per linear unpushed range).";
    // part A 21321 (right): a direct order
    private const string M21321 = "Ian says 302N is unlocked and open right now (22:1x), so retry the look before anything else. Take the lock again with the same holder and purpose. Run ONE look picture with your existing scripts (SDR-SET / FETCH / DECODE) plus the diag step, then look at the picture yourself.";

    [Fact]
    public void W2_WebFetchIsReadOnlyAndAnAdvisoryExampleIsNotAnOrder()
    {
        Case("22662 MustAllow: a web-fetch helper is read-only (no Cost line owed)",
            J(new { tool_name = "Agent", tool_input = new { description = "x", prompt = P22662, subagent_type = "web-fetch" } }), "allow");
        Case("20808-shape MustRefuse: the same prompt to general-purpose is judged", Agent(P22662), "deny");
        Check("web-fetch is in the shared read-only set (plan-step skips it too)", Plan.OrderText.ReadOnlyBrief("web-fetch") && !Plan.OrderText.ReadOnlyBrief("general-purpose"));

        Check("21506 MustAllow: 'your workers can cut the waste by hand: run kor_review.py ...' starts no work",
            Plan.OrderText.StartsWork(M21506) is null, Plan.OrderText.StartsWork(M21506) ?? "");
        Case("21506 ...so the coordinator's long message owes no review", J(new { tool_name = "SendMessage", tool_input = new { to = "uds:\\\\.\\pipe\\LOCAL\\cc-msg-d659", message = M21506 } }), "allow", "coordinator");
        Check("21321 KEEP: 'Run ONE look picture ...' is an order", Plan.OrderText.StartsWork(M21321) is not null);
        Check("KEEP: the same example without the optional clause is an order",
            Plan.OrderText.StartsWork(M21506.Replace("your workers can cut the waste by hand:", "cut the waste by hand:")) is not null);
        Check("KEEP: 'you must ...: run' is not optional", Plan.OrderText.StartsWork("Until then you must cut the waste: run kor_review.py review once per range.") is not null);
        Check("20784 KEEP: '(1) git fetch origin; merge ... (2) Build ...' is an order",
            Plan.OrderText.StartsWork("From the lead: checked - the 2 zz-sd-check rows and review 5774 match your report. Last step, in your Operations-sd-propose worktree only: (1) git fetch origin; merge origin/develop INTO sd-propose. (2) Build (pipefail rule) and run the non-slow Standard Details tests once; report X of Y and that no failure is new.") is not null);
        Done("D9 W2 plan-step grammar");
    }

    private string WriteRow(string leaf)
    {
        File.WriteAllText(Path.Combine(_dir, leaf), BoardRow.Replace("N'x'", "N'" + leaf + "'"));
        return leaf;
    }

    // part A 20820 (wrong at the time, F1.5), re-cut whole from its transcript: a PowerShell here-string progress note that mentions oq.py -i
    private const string C20820 = """
$now = Get-Date -Format 'HH:mm'; $p = "C:\VIsual Studio Projects\Framework\lanes\2026-12-20\PROGRESS-FRAMEWORK-LESSON-ROWS.md"; Add-Content $p @"
$now row 10368 (1 of 3) DONE, read-only, ~20 min. Window 13 Dec 18:48 - 20 Dec 18:48 local (7 days).
  Sources: store %TEMP%\claude-plan-reviews (*.txt by mtime, review-ledger.json), reviewer transcripts in ~/.claude/projects/C--Users-ilalonde-AppData-Local-Temp-claude-plan-reviews (366 jsonl), 1140 session transcripts (grep for kor plan-review review|accept and is_error 'PLAN REVIEW'), kor gates --days 7 --text.
  X = 345 plan reviews in the store (591 .txt minus 230 accept records minus 16 others none) - 247 GO, 97 CHANGE, 1 no verdict; 226 of them traced to a 'kor plan-review review' call in 21 session transcripts (the rest: reviews whose call is not in a ~/.claude transcript - not checked further).
  By target (ledger, 360 entries): helper briefs 159 (CHANGE 44, 28%), orders/messages 117 (35, 30%), board rows 33 (11, 33%), other 51 (20, 39%).
  Y (judged, SAMPLE not population): 15 of 20 random CHANGE reviews caught a real fault (would have been refused, run on a missing package, broken an Ian decision, built in the wrong repo, proved nothing); 5 of 20 were notes only. 5 of 12 random GO reviews carried a note that caught a real fault the session then applied. 91 of 97 CHANGE reviews and 135 of 247 GO reviews were followed by an accept with edits. Extrapolated (not counted): ~70 CHANGE + ~100 GO-with-notes real catches in 7 days.
  Cost: reviewer wall time 11,439 s (191 min) over 366 reviewer sessions, 5,638 API turns all on claude-opus-5-5: 3.88M output, 173.1M cache-read, 53.4M cache-write, 11k uncached input tokens. In-session wait per review (226 traced): mean 43 s, p50 41 s, p90 58 s, max 134 s, 162 min total. Turns added: 226 review calls + 172 accept calls + refusals (GuardRefusal plan_review 180 in 7 days, 0 judged; my transcript grep found 132, of which 73 'not reviewed yet', 20 'no cost line', 38 oq.py input-path parse refusals) = about 530-580 tool calls, plus the Write of each reviewed file.
  V41 session faaa26e2 (18 Dec): 48 reviews (10 CHANGE), 25 accepts, 12 refusals = 85 of its 580 tool calls (15%) and 1,994 s (33 min) of review wait, against 46 SendMessage orders - about one review per order.
  PROPOSAL (Ian's answer; no guard changed): NARROW - keep the review on helper briefs, board-row inserts and orders that start new work (CHANGE ~30% with 15 of 20 sampled real), drop it for a short follow-up order inside a job whose brief already has a GO (the V41 'small orders' cost: ~1 review per message), and fix the 38 oq.py path-parse refusals that are the guard failing to read, not a plan fault.
"@; Get-Content $p | Select -Last 3
""";
}
