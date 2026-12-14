using System.Text.Json;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Enforce;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// <see cref="AbsenceClaimGuard"/> rule by rule (#150931, row 9657 part c), on turns built in memory - no transcript, no DB.
/// Must-allow: one of each class of the 29 refusals judged WRONG in Framework lanes/2026-12-13/step3a/j-absence.txt, as the
/// logged window (GuardRefusal.Matched) and, where the judgement rested on a call of the turn, that call. Must-block: the
/// judged-right 16308 and 17098 and #150931's three (also through the whole verb in AbsenceClaimHookTests). Known miss: 17121.
/// DOES NOT COVER: the hook wiring and the DB log (AbsenceClaimHookTests), git locate on disk (the 16308 hook test).
/// </summary>
public sealed class AbsenceClaimGuardTests
{
    private static int n;

    internal static TurnCapture.ToolCall Call(string name, object input, string output = "", bool error = false)
    {
        var json = JsonSerializer.Serialize(input);
        string? cmd = input.GetType().GetProperty("command")?.GetValue(input) as string;
        return new TurnCapture.ToolCall(Interlocked.Increment(ref n), "t" + n, name, cmd, @"C:\VIsual Studio Projects\Operations", false, output, error, null) { Input = json };
    }

    internal static TurnCapture.ToolCall Bash(string command, string output = "", bool error = false) => Call("Bash", new { command }, output, error);

    internal static TurnCapture.Turn Turn(string reply, params TurnCapture.ToolCall[] tools) =>
        new(new TurnCapture.Prompt(1, DateTimeOffset.UtcNow, "human", null, "go"), null, tools, Array.Empty<TurnCapture.Notification>(), reply, 9, 9);

    private static readonly Func<string, string?> NoEnv = _ => null;
    private static IReadOnlyList<string> Nowhere(string _) => Array.Empty<string>();
    private static IReadOnlyList<string> OqIsInSqlQuery(string name) =>
        name == "oq.py" ? new[] { "c:/visual studio projects/operations/tools/sqlquery/oq.py" } : Array.Empty<string>();

    private static AbsenceClaimGuard.Verdict Decide(TurnCapture.Turn t, Func<string, IReadOnlyList<string>>? locate = null) =>
        AbsenceClaimGuard.Decide(t, false, NoEnv, locate ?? Nowhere);

    // ---- must block ------------------------------------------------------------------------------------------------------
    [Fact]
    public void TheJudgedRightAndTheThreeThatReachedIanBlock()
    {
        // 16308: every look named oq.py, none reached Operations/tools/SqlQuery where it is
        var oq = Decide(Turn(AbsenceClaimHookTests.OqReply,
            Bash("grep -rn \"oq.py\" \"C:/VIsual Studio Projects/Framework/lanes/2026-12-02/\"*.md 2>/dev/null | head -3"),
            Call("Glob", new { pattern = "**/oq.py", path = @"C:\VIsual Studio Projects\Framework\tools" }, "No files found"),
            Call("Glob", new { pattern = "*/tools/oq.py", path = @"C:\VIsual Studio Projects" }, "No files found")), OqIsInSqlQuery);
        Assert.True(oq.Block);
        Assert.Contains("c:/visual studio projects/operations/tools/sqlquery/oq.py", oq.Reason);
        // 17098: the SELECT failed, the log read was cut
        Assert.True(Decide(Turn(AbsenceClaimHookTests.LogReply,
            Bash("python -I oqwide.py -q \"SELECT Id, Verdict FROM oversight.GuardRefusal WHERE Guard LIKE N'%plan%'\"", "Msg 207, Level 16, State 1\r\nInvalid column name 'Verdict'."),
            Bash("python -I tools/guard_log.py recent 2>&1 | grep -i -E \"plan|whole\" | head -n 10"))).Block);
        // #150931
        var closed = Decide(Turn(AbsenceClaimHookTests.ClosedReply, Call("SendMessage", new { to = "kor-drafter-48", message = "cf7053fc has closed" })));
        Assert.True(closed.Block);
        Assert.Equal(AbsenceClaimGuard.Kind.Session, closed.Claim!.Kind);
        Assert.Contains("ListAgents", closed.Reason);
        Assert.True(Decide(Turn(AbsenceClaimHookTests.EndedReply, Call("SendMessage", new { to = "kor-drafter-f6", message = "980f318b's files" }))).Block);
        var built = Decide(Turn(AbsenceClaimHookTests.BuiltReply));
        Assert.True(built.Block);
        Assert.Contains("--source", built.Claim!.Names);
    }

    // ---- must allow: one of each judged-wrong class ----------------------------------------------------------------------
    [Theory]
    // true and scoped: does not exist YET (13694)
    [InlineData("- **It is alive:** one test host process is running. Its result file (`index-live.trx`) does not exist yet, which is normal until the run ends.")]
    // scoped to what this session can see (13872)
    [InlineData("The only evidence I have is this conversation, and in it there is no message from you about a fresh Framework start.")]
    // self-report of this session's own actions (13880)
    [InlineData("Since all their commits are already on develop, deleting them later loses nothing, but that call is the lead's. There was no code change, no push and no board change.")]
    // deliberate: job 99999 chosen because it does not exist (15338)
    [InlineData("So use one that lifts nothing:  `IAN-APPROVED-SKIP-SAMPLE 99999`  There is no job 99999, so it proves the mechanism and unlocks nothing.")]
    // meta: about absence claims or the guard (16354, 16547, 17114)
    [InlineData("Its point is the same class of miss as mine today: a claim that something doesn't exist got through to you unchecked.")]
    [InlineData("Correct, and none of your guards caught it. They check timestamps against the clock and claims that something doesn't exist, but nothing checks a duration estimate.")]
    [InlineData("I've put it on the board as row 9725: old records claiming something can't be done or doesn't exist.")]
    // a plan to avoid naming a filter that does not exist (16512)
    [InlineData("I'll match the wording to what Codex actually builds and rebuild the PDF after reviewing round 4, so the brief doesn't name a filter or column that doesn't exist.")]
    // measured: the fetch returned 10 of 12 (17085)
    [InlineData("The fetch exited, but only 10 model folders came back, not 12. Checking which are missing and what the fetch printed:")]
    // true: kor_review reads only the diff (14253)
    [InlineData("The gate fix worked: both checkers read every code line and found no defect. What's left: the evidence is test runs and database rows the checker can't see.")]
    // evidenced: PASSED with 0 copies (17144)
    [InlineData("The hook marked the start-of-session copies check as \"refused\", but its output said COPIES CHECK PASSED with 0 copies, so there was no failed run to record.")]
    // evidenced: checked the other 26 requests (17030)
    [InlineData("I checked the other 26 remaining requests against what each Revit verb requires, and none is missing a field.")]
    // evidenced count from the run (17066)
    [InlineData("The tower is at 1,429 built and 15 failed of 2,602 as of 20:00. All 15 failures are the TC2 columns, and there are no new ones.")]
    // the replay's own wrong blocks while the rule was fixed: "doesn't mean ... missing" (15968), "nothing ... is missing" (16349),
    // model content (16345), "the command itself hasn't been built" naming no store (16111)
    [InlineData("In an agent script, `%LOCALAPPDATA%` and `%APPDATA%` point at SYSTEM's profile, so an empty result there doesn't mean the files are missing.")]
    [InlineData("The parkade's second-round findings are now recorded too (#150927), so nothing from this session is missing from the brain.")]
    [InlineData("- **Missing beams:** the east headers H3/H4 are missing on L3-L13, and two steel beams on every storey.")]
    [InlineData("**There is no command for it yet.** The office job registry has an entry for it, but the command itself hasn't been built:")]
    [InlineData("Plain text with no absence at all.")]
    public void JudgedWrongClassesAreAllowedWithNoCallsAtAll(string reply) => Assert.False(Decide(Turn(reply)).Block, Decide(Turn(reply)).Why);

    [Fact]
    public void JudgedWrongClassesThatRestedOnACallAreAllowedWithThatCall()
    {
        // 14768: proved by the failed log redirect in the same turn - its own output says No such file
        const string obj = "The run never started: `obj/` doesn't exist in the fresh worktree, so the log redirect failed. Creating it and starting again.";
        Assert.True(Decide(Turn(obj)).Block);
        Assert.False(Decide(Turn(obj, Bash("cat x.output; tail -15 \"C:/VIsual Studio Projects/Operations-machine-lock/obj/base-suite.log\"",
            "/usr/bin/bash: line 1: C:/VIsual Studio Projects/Operations-machine-lock/obj/base-suite.log: No such file or directory", error: true))).Block);
        // 16849: checked at 10:56 - ls -d final9b
        const string f9 = "The final9b build is stopped. I checked at 10:56: there is no final9b folder, so the build never ran.";
        Assert.False(Decide(Turn(f9, Bash("date; cd \"/c/VIsual Studio Projects/KOR.Drafter/work/31097-01-heather-lands/safe-2026-12-08\"; ls -d final9b 2>&1",
            "ls: cannot access 'final9b': No such file or directory"))).Block);
        // 16903: a check being made ("confirming first that it doesn't exist") - a plan, said in a condition-free clause
        Assert.False(Decide(Turn("13 of 13 matched and copied. Copying to the new FS01 folder (confirming first that it doesn't exist), then checking the copied files:",
            Bash("ls \"//KOR-FS01/Projects/31097/final9\" 2>&1", "ls: cannot access: No such file or directory"))).Block);
        // 17094: a verb list and a grep of the verbs file
        Assert.False(Decide(Turn("On tools: there is no C# verb that edits an .f2k. `TakeoffVerbs.cs` registers only `f2k-orient`.",
            Bash("ls Kor.Operations.EngineeringTools.TakeoffCli/Verbs/"),
            Call("Grep", new { pattern = "f2k-(mend|correct|edit|orient)", path = @"C:\VIsual Studio Projects\KOR.Drafter\Kor.Operations.EngineeringTools.TakeoffCli\TakeoffVerbs.cs" }))).Block);
    }

    // ---- the known miss -------------------------------------------------------------------------------------------------
    /// <summary>17121 (judged right): "a slab type that doesn't exist" - v3 held 4 foundation-slab types; the type query ran but
    /// could not see the category (#151609). A model's content, no store noun: (F) is NOT stretched to cover it.</summary>
    [Fact]
    public void KnownMissASlabTypeThatDoesNotExist17121IsAllowed() =>
        Assert.False(Decide(Turn("One fault is left: the band asks for a slab type that doesn't exist, and the fix is in the next command change.")).Block);

    // ---- the match rule -------------------------------------------------------------------------------------------------
    [Fact]
    public void TheMatchRuleNamesAndKeys()
    {
        var names = AbsenceClaimGuard.NamesIn("I couldn't find `oq.py` in Operations/tools/SqlQuery, nor row 9647 or record #150931.");
        Assert.Contains("oq.py", names);
        Assert.Contains("#9647", names);
        Assert.Contains("#150931", names);
        var keys = AbsenceClaimGuard.KeysOf(names);
        Assert.Contains("oq.py", keys);
        Assert.Contains("sqlquery", keys);
        Assert.Contains("150931", keys);
        Assert.True(AbsenceClaimGuard.HasKey("ls c:/x/obj/run.log", "obj"));
        Assert.False(AbsenceClaimGuard.HasKey("where-object { $_ }", "obj"));
    }

    [Fact]
    public void ALookNamingTheThingProvesItButACutOrFailedOneDoesNot()
    {
        const string reply = "There is no `kor_whole.py` in tools.";
        Assert.False(Decide(Turn(reply, Call("Glob", new { pattern = "**/kor_whole.py" }, "No files found"))).Block);
        Assert.False(Decide(Turn(reply, Bash("ls tools/kor_whole.py", "ls: cannot access 'tools/kor_whole.py': No such file or directory", error: true))).Block);
        Assert.True(Decide(Turn(reply, Bash("ls tools | grep kor_whole.py | head -3"))).Block);              // rule 12: cut
        Assert.True(Decide(Turn(reply, Bash("cat tools/kor_whole.py", "bash: cat: command not found", error: true))).Block);   // failed
        Assert.True(Decide(Turn(reply, Call("SendMessage", new { to = "x", message = "is kor_whole.py there?" }))).Block);    // not a look
    }

    [Fact]
    public void ALocatedFileMustBeReachedByALookOfItsFolderOrARecursiveOneAbove()
    {
        const string reply = "I couldn't find `oq.py` anywhere I looked.";
        var wrong = Call("Glob", new { pattern = "**/oq.py", path = @"C:\VIsual Studio Projects\Framework\tools" }, "No files found");
        Assert.True(Decide(Turn(reply, wrong), OqIsInSqlQuery).Block);
        Assert.False(Decide(Turn(reply, wrong), Nowhere).Block);                                                      // nowhere tracked: the name match stands
        Assert.False(Decide(Turn(reply, Bash("ls \"C:/VIsual Studio Projects/Operations/tools/SqlQuery\" | grep oq.py")), OqIsInSqlQuery).Block);
        Assert.False(Decide(Turn(reply, Call("Glob", new { pattern = "**/oq.py", path = @"C:\VIsual Studio Projects\Operations" })), OqIsInSqlQuery).Block);
        Assert.False(Decide(Turn(reply, Bash("find \"/c/VIsual Studio Projects/Operations/tools\" -name oq.py")), OqIsInSqlQuery).Block);
        Assert.True(Decide(Turn(reply, Bash("ls -Force \"C:/VIsual Studio Projects/Operations\" ; ls oq.py")), OqIsInSqlQuery).Block);   // -Force is no recursion
    }

    [Fact]
    public void ASessionClaimIsProvedOnlyByListAgentsOrALookAtItsEnd()
    {
        const string reply = "framework-4d has ended, so I am the coordinator now.";
        Assert.True(Decide(Turn(reply)).Block);
        Assert.False(Decide(Turn(reply, Call("ListAgents", new { }))).Block);
        Assert.False(Decide(Turn(reply, Bash("tail -3 C:/Users/x/.claude/projects/F/cf7053fc-5792.jsonl"))).Block);
        Assert.True(Decide(Turn(reply, Call("SendMessage", new { to = "framework-4d", message = "are you there?" }))).Block);
        // not a session claim: a negation, this session, a condition, a quote, the session's own work
        Assert.False(Decide(Turn("The lead has not ended; it is still running its suite.")).Block);
        Assert.False(Decide(Turn("KOR-210 is not running, so the SAFE run waits.")).Block);                          // a machine (review 5172)
        Assert.False(Decide(Turn("When this session has ended, the next one reads the handover.")).Block);
        Assert.False(Decide(Turn("If the helper has exited, its file is on disk.")).Block);
        Assert.False(Decide(Turn("It printed \"session has ended\" and exited 0.")).Block);
    }

    // ---- 17654 (14 Dec, the first live false block): a claim DESCRIBED or QUOTED is not a claim ---------------------------
    /// <summary>GuardRefusal 17654 (f4029ff8, 14 Dec 09:25 UTC), judged wrong: the reply described what the check refuses.
    /// Skipped only (i) after refuses/blocks/flags/catches/stops + 'a claim that' / 'a reply saying' (and its ", or that ..."
    /// coordinates), or (ii) when the claim's words are inside quotes or backticks.</summary>
    internal const string DescribedReply17654 = "- A new check refuses a claim that a session has closed, or that a named file or record doesn't exist, when nothing was actually looked at that turn.";

    [Theory]
    [InlineData(DescribedReply17654)]
    [InlineData("The Stop check blocks a claim that a helper has exited when no look ran.")]
    [InlineData("It flags a claim that the worker is not running.")]
    [InlineData("This catches a claim that framework-71 has ended.")]
    [InlineData("The Stop check stops a reply saying the lead has closed.")]
    [InlineData("It stops a reply saying the board-update script oq.py is missing.")]
    [InlineData("A new check blocks a reply saying a named file doesn't exist.")]
    [InlineData("It refused a reply saying the helper has exited, or that the file tools/kor_x.py is missing.")]
    // (ii) quoted: already allowed at base (the quoted-phrase excuse) - kept as must-allow
    [InlineData("It printed \"the session has closed\" and exited 0.")]
    [InlineData("Search the transcript for `session has closed` to find it.")]
    [InlineData("The old note said “the lead has ended” at 16:25.")]
    public void AClaimDescribedOrQuotedIsAllowed17654(string reply) => Assert.False(Decide(Turn(reply)).Block, Decide(Turn(reply)).Why);

    [Theory]
    [InlineData("The session has closed.")]
    [InlineData("I found that the session has closed.")]                                           // a plain 'that', no such verb
    [InlineData("`Kor.Foo.cs` doesn't exist.")]                                                     // a backticked NAME in a real claim
    [InlineData("The check refuses a claim that a file is gone, but the helper has exited.")]      // 'but' ends the description
    [InlineData("It refuses nothing; the session has closed.")]
    [InlineData("I stopped the helper and the session has closed.")]                               // the verb, but no 'a claim that'
    [InlineData("A check refuses a claim that a file is gone. The session has closed.")]           // a later sentence (review 5214)
    public void AClaimAfterAPlainThatOrABacktickedNameStillBlocks(string reply) => Assert.True(Decide(Turn(reply)).Block, reply);

    [Fact]
    public void OncePerReplyAndTheReviewerExemption()
    {
        var t = Turn(AbsenceClaimHookTests.ClosedReply);
        Assert.True(AbsenceClaimGuard.Decide(t, false, NoEnv, Nowhere).Block);
        Assert.False(AbsenceClaimGuard.Decide(t, true, NoEnv, Nowhere).Block);                                         // stop_hook_active
        Assert.False(AbsenceClaimGuard.Decide(t, false, k => k == "KOR_REVIEWER_SESSION" ? "1" : null, Nowhere).Block);
        Assert.True(AbsenceClaimGuard.Decide(t, false, k => k == "KOR_REVIEWER_SESSION" ? "0" : null, Nowhere).Block);
    }
}
