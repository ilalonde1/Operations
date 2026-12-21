using System.Text;
using System.Text.Json;
using Kor.Operations.Framework.Board;
using Kor.Operations.Framework.PlanReview;
using Xunit;
using Xunit.Abstractions;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// Row 10368 (Ian #157387 "yes x3", 20 Dec): kor plan-review narrowed as measured - (A) a FOLLOW-UP order inside a job whose
/// brief already holds a GO passes unreviewed, while an order that starts NEW work (a new budget, a new board row, over
/// 2000 characters, or a helper whose brief holds no GO) is still refused; (B) the oq.py -i preflight READS the input
/// paths it used to refuse (a heredoc-written file, a /c/ path, a PowerShell or environment variable, a for-loop value, a
/// mention in grep/echo text, a quoted script path with spaces, a segment the quote lexer cannot parse) while every
/// board-row INSERT it can read still owes its review.
/// COMPARES: allow/deny of PlanReviewGate.Decide per case, with a temporary review store and a temporary transcript.
/// DOES NOT COMPARE: the hook's logging; the live session registry; the reviewer.
/// SAME-CLASS FAULT IT WOULD MISS: new work phrased inside the old budget ("also rebuild X") passes as a follow-up.
/// Runs in the LiveDb collection because it sets PLAN_REVIEW_DIR and an environment variable.
/// </summary>
[Collection(LiveDb.Name)]
public sealed class PlanReviewNarrowTests : IDisposable
{
    private readonly ITestOutputHelper _out;
    private readonly string _store;
    private readonly string _dir;
    private readonly string? _oldStore = Environment.GetEnvironmentVariable("PLAN_REVIEW_DIR");
    private readonly string? _oldSession = Environment.GetEnvironmentVariable("CLAUDE_CODE_SESSION_ID");
    private readonly List<string> _fails = new();
    private int _ran;
    private const string EnvName = "KOR_TEST_OQ_DIR_10368";

    private const string Helper = "a0123456789abcdef";
    private const string BriefPrompt = "You are the V41 release helper. Run the release phases in your brief.\nCost: 2 h\nScope: 10 phases, counted.\nProgress: one line per phase.";

    public PlanReviewNarrowTests(ITestOutputHelper output)
    {
        _out = output;
        _store = Path.Combine(Path.GetTempPath(), "plan-review-10368-" + Guid.NewGuid().ToString("N"));
        _dir = Path.Combine(_store, "work dir");
        Directory.CreateDirectory(_dir);
        Environment.SetEnvironmentVariable("PLAN_REVIEW_DIR", _store);
        Environment.SetEnvironmentVariable("CLAUDE_CODE_SESSION_ID", null);
        Environment.SetEnvironmentVariable(EnvName, _dir);
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("PLAN_REVIEW_DIR", _oldStore);
        Environment.SetEnvironmentVariable("CLAUDE_CODE_SESSION_ID", _oldSession);
        Environment.SetEnvironmentVariable(EnvName, null);
        try { Directory.Delete(_store, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static JsonElement J(object o) => JsonSerializer.SerializeToElement(o);
    private void Go(string text) => File.WriteAllText(Path.Combine(_store, BoardReview.TextSha(text) + ".txt"), "(1) ...\nVERDICT: GO\n", new UTF8Encoding(false));

    private void Case(string name, JsonElement payload, string want, string? role = null)
    {
        _ran++;
        string? why;
        try { why = PlanReviewGate.Decide(payload, new PlanReviewGate.Lookups { RoleOf = () => role, Assign = _ => null, Ledger = false }).Reason; }
        catch (Exception e) { _fails.Add($"{name}: threw {e.GetType().Name}: {e.Message}"); return; }
        var got = why is null ? "allow" : "deny";
        if (got != want) _fails.Add($"{name}: want {want}, got {got} ({(why ?? "")[..Math.Min(220, (why ?? "").Length)]})");
    }

    private void Done(string section)
    {
        _out.WriteLine($"{section}: {_ran - _fails.Count} of {_ran} cases as wanted");
        Assert.True(_fails.Count == 0, $"{section}: {_ran - _fails.Count} of {_ran}\n" + string.Join("\n", _fails));
    }

    /// <summary>A session transcript in which an Agent call with <paramref name="prompt"/> launched <paramref name="helper"/>.</summary>
    private string Transcript(string helper, string prompt)
    {
        var path = Path.Combine(_store, "session-" + Guid.NewGuid().ToString("N") + ".jsonl");
        var use = new { type = "assistant", message = new { role = "assistant", content = new object[] { new { type = "tool_use", id = "toolu_launch1", name = "Agent", input = new { description = "release", prompt, subagent_type = "general-purpose" } } } } };
        var result = new { type = "user", message = new { role = "user", content = new object[] { new { tool_use_id = "toolu_launch1", type = "tool_result", content = new object[] { new { type = "text", text = $"Async agent launched successfully.\nagentId: {helper} (internal ID - do not mention to user. Use SendMessage with to: '{helper}')" } } } } } };
        File.WriteAllLines(path, new[] { JsonSerializer.Serialize(use), JsonSerializer.Serialize(result) });
        return path;
    }

    private static JsonElement Msg(string to, string m, string? transcript = null, string? cwd = null) =>
        J(new { tool_name = "SendMessage", tool_input = new { to, message = m }, transcript_path = transcript, cwd });

    // A follow-up of the V41 shape: over 400 characters, starts work (GO / run / push), inside the brief's budget.
    private static readonly string FollowUp = "From the Framework lead: GO on phase 5's swap and on. Serves: #156991. Cost: inside the brief's budget. " +
        "Scope: phases 5 to 7 of your brief. Read the 206 TEST file first, then push the swap and run phase 6's checks as the brief says. " +
        string.Concat(Enumerable.Repeat("The lead read the release log and the test output; both agree with your report. ", 4));

    [Fact]
    public void FollowUpsInsideAGoJobPassAndNewWorkIsStillRefused()
    {
        Go(BriefPrompt);
        var tx = Transcript(Helper, BriefPrompt);
        Case("a1 follow-up to a helper launched on a GO'd brief passes unreviewed", Msg(Helper, FollowUp, tx), "allow");
        Case("a2 the same order with no transcript (job brief unknown) is still refused", Msg(Helper, FollowUp), "deny");
        Case("a3 the same order to a helper this transcript did not launch is refused", Msg("afedcba9876543210", FollowUp, tx), "deny");
        Case("a4 a new budget is new work: refused", Msg(Helper, FollowUp + " Cost: 1 h more, one kor_review.", tx), "deny");
        Case("a5 a NEW board row is new work: refused", Msg(Helper, FollowUp + " Then add a board row for the bridge gate.", tx), "deny");
        Case("a6 over 2000 characters is not a follow-up: refused", Msg(Helper, FollowUp + string.Concat(Enumerable.Repeat("More context the helper must carry into the next phase. ", 30)), tx), "deny");
        Case("a7 a follow-up naming a product run still owes Proves:/Cheaper proof:", Msg(Helper, FollowUp + " Then run the model in ETABS.", tx), "deny");
        Case("a8 ...and passes with them", Msg(Helper, FollowUp + " Then run the model in ETABS.\nProves: the release.\nCheaper proof: none reads the model.", tx), "allow");

        var unreviewed = "You are a helper with an unreviewed brief.\nCost: 1 h\nScope: 2 items, counted.\nProgress: one line per item.";
        const string helper2 = "a1111111111111111";
        Case("a9 a helper whose launching brief holds no GO: refused", Msg(helper2, FollowUp, Transcript(helper2, unreviewed)), "deny");

        // a worker in another session (a lane), named by its GO'd brief file
        var brief = Path.Combine(_dir, "BRIEF-LANE-X.md");
        File.WriteAllText(brief, "# BRIEF - lane X\nCost: 1 h\nScope: 3 rows.\n");
        var peer = FollowUp + " Your brief: " + brief + " (plan review GO).";
        Case("a10 coordinator's follow-up naming a brief file with NO GO: refused", Msg("Lane X", peer), "deny", "coordinator");
        Go(File.ReadAllText(brief));
        Case("a11 coordinator's follow-up naming its GO'd brief file passes", Msg("Lane X", peer), "allow", "coordinator");
        Case("a12 ...relative to the payload cwd", Msg("Lane X", FollowUp + " Your brief: BRIEF-LANE-X.md.", cwd: _dir), "allow", "coordinator");
        Case("a13 ...but a new budget is still new work", Msg("Lane X", peer + " Cost: 30 min more.", cwd: _dir), "deny", "coordinator");
        File.AppendAllText(brief, "Edited after its GO.\n");
        Case("a14 a brief edited after its GO no longer carries it", Msg("Lane X", peer), "deny", "coordinator");

        Case("a16 a later number on the Cost line's paragraph is not a new budget", Msg(Helper, FollowUp + " Then check the two logs, about 20 min of reading.", tx), "allow");
        Case("a17 'Cost: 1. 20 min.' numbered is a new budget", Msg(Helper, FollowUp.Replace("Cost: inside the brief's budget.", "Cost: 1. 20 min. 2. one worker."), tx), "deny");
        Case("a18 'Cost: 30 min more; one review' is a new budget", Msg(Helper, FollowUp.Replace("Cost: inside the brief's budget.", "Cost: 30 min more; one kor_review."), tx), "deny");
        var why = PlanReviewGate.Decide(Msg(Helper, FollowUp + " Cost: 1 h more.", tx), new PlanReviewGate.Lookups { Ledger = false }).Reason ?? "";
        _ran++;
        if (!why.Contains("FOLLOW-UP") || !why.Contains("new budget")) _fails.Add("a15 the refusal names the follow-up rule and why this order is new work: " + why);
        Done("row 10368 follow-ups");
    }

    private static JsonElement Bash(string c, string? cwd = null) => J(new { tool_name = "Bash", tool_input = new { command = c }, cwd });
    private static JsonElement Pwsh(string c, string? cwd = null) => J(new { tool_name = "PowerShell", tool_input = new { command = c }, cwd });

    private static string Msys(string windowsPath) => "/" + char.ToLowerInvariant(windowsPath[0]) + windowsPath[2..].Replace('\\', '/');

    [Fact]
    public void TheOqPreflightReadsTheInputsItUsedToRefuse()
    {
        string sel = Path.Combine(_dir, "sel.sql"), row = Path.Combine(_dir, "row.sql");
        File.WriteAllText(sel, "SELECT Id FROM oversight.Commitment;");
        File.WriteAllText(row, "INSERT INTO oversight.Commitment (What) VALUES ('unreviewed');");
        var d = _dir.Replace('\\', '/');
        const string insert = "INSERT INTO oversight.Commitment (What) VALUES ('made here');";

        // (1) a heredoc-written file is read from the heredoc
        Case("b1 cat > f <<'EOF' SELECT, then oq.py -i f", Bash($"S=\"{d}\"; cat > \"$S/new1.sql\" <<'EOF'\nSELECT 1;\nEOF\npython -I oq.py -i \"$S/new1.sql\""), "allow");
        Case("b2 the same with a board-row INSERT owes its review", Bash($"S=\"{d}\"; cat > \"$S/new2.sql\" <<'EOF'\n{insert}\nEOF\npython -I oq.py -i \"$S/new2.sql\""), "deny");
        Case("b3 cat <<EOF > f form", Bash($"cd \"{d}\" && cat <<EOF > new3.sql\nSELECT 2;\nEOF\npython oq.py -i new3.sql"), "allow");
        Case("b4 tee f <<EOF form with an INSERT", Bash($"tee \"{d}/new4.sql\" <<'EOF'\n{insert}\nEOF\npython oq.py -i \"{d}/new4.sql\""), "deny");
        // (2) /c/ drive paths and cygpath
        Case("b5 a Git Bash /c/ path to a SELECT is read", Bash($"python -I oq.py -i \"{Msys(sel)}\""), "allow");
        Case("b6 a /c/ path to an INSERT is read and owes its review", Bash($"python -I oq.py -i \"{Msys(row)}\""), "deny");
        Case("b7 $(cygpath -w X)", Bash($"S=\"{Msys(_dir)}\"; python -I oq.py -i \"$(cygpath -w $S/sel.sql)\""), "allow");
        Case("b7b $(cygpath -w X) to an INSERT", Bash($"S=\"{Msys(_dir)}\"; python -I oq.py -i \"$(cygpath -w $S/row.sql)\""), "deny");
        // (3) PowerShell and environment variables
        Case("b8 PowerShell $d='...' then -i \"$d\\sel.sql\"", Pwsh($"$d='{_dir}'\npython -I 'C:\\x\\oq.py' -i \"$d\\sel.sql\""), "allow");
        Case("b9 ...and \\row.sql owes its review", Pwsh($"$d = '{_dir}'; python -I 'C:\\x\\oq.py' -i \"$d\\row.sql\""), "deny");
        Case("b10 an environment variable the command never sets", Bash($"python -I oq.py -i \"${EnvName}/sel.sql\""), "allow");
        Case("b11 $env:NAME in PowerShell, INSERT", Pwsh($"python -I oq.py -i \"$env:{EnvName}\\row.sql\""), "deny");
        Case("b12 printf > \"$ENV/f\" then -i the same", Bash($"printf '%s\\n' \"UPDATE oversight.Commitment SET State='done' WHERE Id = 1;\" > \"${EnvName}/upd.sql\"; python oq.py -i \"${EnvName}/upd.sql\""), "allow");
        // (4) for-loop values
        File.WriteAllText(Path.Combine(_dir, "ev.sql"), "SELECT 1;");
        Case("b13 for f in sel ev: every value read, all SELECTs", Bash($"S=\"{d}\"; for f in sel ev; do python -I oq.py -i \"$S/$f.sql\"; done"), "allow");
        Case("b14 for f in sel row: the INSERT owes its review", Bash($"S=\"{d}\"; for f in sel row; do python -I oq.py -i \"$S/$f.sql\"; done"), "deny");
        // (5) mentions are not runs
        Case("b15 a grep pattern through xargs naming 'oq.py -i' is text", Bash("find . -name \"*.jsonl\" -print0 | xargs -0 grep -o -h -E \"PLAN REVIEW: (cannot resolve the oq.py -i input path|oq.py -i has no input path)\" | sort | uniq -c"), "allow");
        Case("b16 do echo \"...|oq.py -i ...\" inside a loop is text", Bash("{ for id in 1 2; do echo \"$id|wrong|oq.py -i fail-closed: the guard could not read it\"; done; } > out.txt"), "allow");
        Case("b17 a sentence 'the oq.py -i input path' after an unknown verb is text", Bash("custom-tool \"cannot resolve the oq.py -i input path\""), "allow");
        Case("b18 a quoted script path with spaces, relative input after cd", Bash($"cd \"{d}\"; head -3 \"C:/Some Dir/oq.py\"; python -I \"C:/Some Dir/oq.py\" -i sel.sql 2>&1"), "allow");
        Case("b19 ...the same with the INSERT owes its review", Bash($"cd \"{d}\"; python -I \"C:/Some Dir/oq.py\" -i row.sql 2>&1"), "deny");
        Case("b20 a real run with an unknown relative path is still refused", Bash("cd; python oq.py -i somewhere.sql"), "deny");
        // (6) an input the same command writes, in a command that never names the board table
        var gen = Path.Combine(_dir, "gen-" + Guid.NewGuid().ToString("N") + ".sql");
        Case("b21 a file this PowerShell command writes, no Commitment named", Pwsh($"$out='{gen}'; [IO.File]::WriteAllLines($out, @('SELECT 1;')); python -I oq.py -i $out"), "allow");
        Case("b22 the same naming oversight.Commitment is refused (cannot read)", Pwsh($"$out='{gen}'; [IO.File]::WriteAllLines($out, @('INSERT INTO oversight.Commitment VALUES (1);')); python -I oq.py -i $out"), "deny");
        Case("b23 a missing input named once is still refused", Bash($"python -I oq.py -i \"{d}/missing-{Guid.NewGuid():N}.sql\""), "deny");
        Case("b24 a missing input the command copies in is refused", Pwsh($"$out='{gen}'; Copy-Item '{row}' $out; python -I oq.py -i $out"), "deny");
        // (7) a segment the quote lexer cannot parse
        Case("b25 unparsable segment with only -q runs (grep -iE elsewhere)", Bash("F=x.txt; echo \"n: $(grep -c \"Nelson's CAD block\" \"$F\")\"; grep -iE \"ian\" \"$F\"; python -I oq.py --wide -q \"SELECT 1\""), "allow");
        Case("b26 unparsable segment that runs oq.py -i on an absolute INSERT owes its review", Bash($"echo \"n: $(grep -c \"Nelson's CAD\" f)\"; python -I oq.py --wide -i \"{d}/row.sql\""), "deny");
        Case("b27 unparsable segment that runs oq.py -i on an absolute SELECT passes", Bash($"echo \"n: $(grep -c \"Nelson's CAD\" f)\"; python -I oq.py -i \"{d}/sel.sql\""), "allow");
        Case("b28 unparsable segment with a relative -i input is still refused", Bash("echo \"n: $(grep -c \"Nelson's CAD\" f)\"; python -I oq.py -i rel.sql"), "deny");
        Done("row 10368 oq reads");
    }
}
