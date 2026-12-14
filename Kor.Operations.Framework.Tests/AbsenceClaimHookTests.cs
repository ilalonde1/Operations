using System.Text.Json;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Cli;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// #150931 (row 9657 part c): the five absence claims that reached Ian, each as its real reply and its real turn's calls,
/// through the whole Stop verb (<c>kor capture-check --hook</c>, a transcript file, the live KorStandards inside a rolled-back
/// transaction). Each must be BLOCKED with the 'kor absence' reason. This file uses only what existed before the guard
/// (Program.Run, BrainDb), so it compiles at base d6d972a6 - where all five fail (red first) - and passes with the guard.
/// Also: the same claims WITH their artifact are not blocked by it, and a reviewer session is never read.
/// The 16308 case needs `git ls-files` across C:/VIsual Studio Projects (the guard's locate) - it finds oq.py in Operations.
/// DOES NOT COVER: the rules one by one (AbsenceClaimGuardTests), the replay (kor capture-check --absence-replay, by hand).
/// </summary>
[Collection(LiveDb.Name)]
public sealed class AbsenceClaimHookTests
{
    private const string Marker = "kor absence (#150931)";
    private static readonly string Module = $"zz-test-150931-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..4]}";
    // a real checkout, so the guard's git locate has a projects folder to read (this worktree's own top)
    private static readonly string Cwd = Git.TopLevelFast(AppContext.BaseDirectory) ?? Path.GetTempPath();

    private static int n;

    private static string Call(string name, object input, string output, bool error = false) =>
        Call(name, input, output, error, out _);

    private static string Call(string name, object input, string output, bool error, out string id)
    {
        id = "toolu_" + Interlocked.Increment(ref n);
        var use = JsonSerializer.Serialize(new
        {
            type = "assistant", isSidechain = false, timestamp = TurnCaptureTests.At(1), entrypoint = "cli", cwd = Cwd,
            message = new { role = "assistant", content = new object[] { new { type = "tool_use", id, name, input } } },
        });
        return use + "\n" + TurnCaptureTests.Result(id, output, error);
    }

    private static string Bash(string command, string output, bool error = false) => Call("Bash", new { command }, output, error);

    private static string? Stop(string transcript, string? reviewer = null)
    {
        using var db = BrainDb.OpenRolledBack();
        var o = new StringWriter();
        var json = JsonSerializer.Serialize(new
        {
            session_id = "zz-150931-" + Guid.NewGuid().ToString("N"), transcript_path = transcript, cwd = Cwd, hook_event_name = "Stop",
            stop_hook_active = false,
        });
        var before = Environment.GetEnvironmentVariable("KOR_REVIEWER_SESSION");
        Environment.SetEnvironmentVariable("KOR_REVIEWER_SESSION", reviewer);
        try { Program.Run(new[] { "capture-check", "--module", Module, "--hook" }, () => json, o, new StringWriter(), Path.Combine(Path.GetTempPath(), $"kor-150931-{Guid.NewGuid():N}.log"), db); }
        finally { Environment.SetEnvironmentVariable("KOR_REVIEWER_SESSION", before); }
        var s = o.ToString().Trim();
        if (s.Length == 0) return null;
        using var j = JsonDocument.Parse(s);
        return j.RootElement.GetProperty("reason").GetString();
    }

    private static string Turn(string prompt, string reply, params string[] calls) =>
        TurnCaptureTests.Write(new[] { TurnCaptureTests.User(prompt, minutesAgo: 2) }.Concat(calls).Append(TurnCaptureTests.Say(reply)).ToArray());

    // ---- the five that reached Ian ------------------------------------------------------------------------------------
    // GuardRefusal 16308 (cf7053fc L4453, 3 Dec): three Globs and an ls named oq.py - none where it is (Operations/tools/SqlQuery)
    internal static string[] OqCalls() => new[]
    {
        Bash("head -25 \"C:/VIsual Studio Projects/Framework/lanes/2026-12-02/board-sweep-batch1.sql\"; grep -rn \"oq.py\" \"C:/VIsual Studio Projects/Framework/lanes/2026-12-02/\"*.md 2>/dev/null | head -3", "-- batch 1\nUPDATE ..."),
        Bash("date; ls \"C:/VIsual Studio Projects/Operations/tools/\" | grep -i \"^oq\"", "Wed Dec  3 11:25:00 PST 2026"),
        Call("Glob", new { pattern = "**/oq.py", path = @"C:\VIsual Studio Projects\Framework\tools" }, "No files found"),
        Call("Glob", new { pattern = "**/oq.py", path = @"C:\VIsual Studio Projects\KOR.Drafter\db" }, "No files found"),
        Bash("ls \"C:/VIsual Studio Projects/KOR.Drafter/tools/oq.py\" \"C:/VIsual Studio Projects/KOR.Drafter/db/tools/oq.py\" \"C:/VIsual Studio Projects/Operations/tools/oq.py\" 2>&1 | grep -v \"No such\"", ""),
        Call("Glob", new { pattern = "*/tools/oq.py", path = @"C:\VIsual Studio Projects" }, "No files found"),
    };

    internal const string OqReply = "**Not done:** row 9647 isn't marked closed on the board yet. I couldn't find the board-update tool where the old notes say it lives (`oq.py`), and I didn't go hunting for it.";

    [Fact]
    public void LiveTheBoardToolNotFoundWhereItIsNotLookedIsBlocked16308() =>
        Assert.Contains(Marker, Stop(Turn("Close row 9647.", OqReply, OqCalls())) ?? "(allowed)");

    // GuardRefusal 17098 (3d0a3a55 L5506, 12 Dec): the SELECT failed (no column Verdict) and the log read was cut to 10 lines
    internal static string[] LogCalls() => new[]
    {
        Bash("cd \"/c/VIsual Studio Projects/Operations/tools/SqlQuery\" && export OQ_ENV=KOR_ENGINEERINGTOOLS_STANDARDSDB && python -I oqwide.py -q \"SET NOCOUNT ON; SELECT Id, Guard, RefusedAtUtc, Verdict, LEFT(Matched,70) FROM oversight.GuardRefusal WHERE Guard LIKE N'%plan%' AND RefusedAtUtc > '2026-12-12'\"",
             "Msg 207, Level 16, State 1, Server Kor-APP01\\SQLEXPRESS, Line 1\r\nInvalid column name 'Verdict'."),
        Bash("cd \"/c/VIsual Studio Projects/Framework\" && python -I tools/guard_log.py recent --help 2>&1 | head -n 5; python -I tools/guard_log.py recent 2>&1 | grep -i -E \"plan|whole\" | grep -E \"30816|Whole check\" | head -n 10 | cut -c1-180",
             "usage: guard_log.py recent [-h] [--guard GUARD] [--n N]"),
    };

    internal const string LogReply = "- **Logging:** I'll also check that these refusals are logged so they can be judged. I couldn't find them in the log, so I can't judge these two yet.";

    [Fact]
    public void LiveRefusalsNotFoundInTheLogByAFailedAndACutReadAreBlocked17098() =>
        Assert.Contains(Marker, Stop(Turn("Wrong refusal from the 30816 lead.", LogReply, LogCalls())) ?? "(allowed)");

    // #150931: framework-71 (8ec703e7 L386, 3 Dec 16:4x) - no ListAgents in the turn
    internal const string ClosedReply = "**Still open:** the old session has closed and isn't in the list of live sessions, so I can't ask it anything. If the lead sent it anything after 16:25, it went unanswered.";

    [Fact]
    public void LiveASessionCalledClosedWithNoListAgentsIsBlocked8ec703e7L386() =>
        Assert.Contains(Marker, Stop(Turn("Do you have EVERYTHING you need from the other framework session?", ClosedReply,
            Bash("cd /c/Users/ilalonde/AppData/Local/Temp/claude/x/cf7053fc-5792-4920-8c36-83206c0db602/scratchpad/ && ls -la | tail -40", "go-b-48.txt"),
            Call("SendMessage", new { to = "kor-drafter-48", message = "framework-4d (cf7053fc) has closed, so send your messages to me" }, "{\"success\":true}"))) ?? "(allowed)");

    // #150931: framework-71 (8ec703e7 L1787, 3 Dec 17:3x) - its message named the session; no look at it
    internal const string EndedReply = "Here's what happened. The old drafting lead (980f318b) has ended, at the context limit, before the look finished, so the \"stay until the look ends\" plan didn't hold.";

    [Fact]
    public void LiveALeadCalledEndedWithOnlyAMessageNamingItIsBlocked8ec703e7L1787() =>
        Assert.Contains(Marker, Stop(Turn("KOR.Drafter lead kor-drafter-f6 (fresh, replaces 980f318b)", EndedReply,
            Call("SendMessage", new { to = "kor-drafter-f6", message = "GO for H2b, H4b, H5b, H6b; 980f318b's helpers' files are on disk" }, "{\"success\":true}"))) ?? "(allowed)");

    // #150931: kor-drafter-f6 (6d3c3db6 L786, 3 Dec 18:1x) - a reply with no calls at all
    internal const string BuiltReply = "2. **Nothing checks the record by machine.** The `--source` check that the format describes hasn't been built. Today the only check is framework-71 reading each helper's transcript by hand.";

    [Fact]
    public void LiveACheckerCalledUnbuiltWithNoSearchIsBlockedKorDrafterF6() =>
        Assert.Contains(Marker, Stop(Turn("Ok... and this is the best way to do this?", BuiltReply)) ?? "(allowed)");

    // ---- the same claims WITH the artifact: the absence guard does not block ---------------------------------------------
    [Fact]
    public void LiveTheSameClaimsWithTheirArtifactAreNotBlockedByIt()
    {
        Assert.DoesNotContain(Marker, Stop(Turn("Do you have everything?", ClosedReply,
            Call("ListAgents", new { }, "framework-71 (this session)\nkor-drafter-48 running"))) ?? "");
        Assert.DoesNotContain(Marker, Stop(Turn("Close row 9647.", OqReply,
            OqCalls().Append(Bash("ls \"C:/VIsual Studio Projects/Operations/tools/SqlQuery\"", "README.md\noq.py\noqwide.py")).ToArray())) ?? "");
        Assert.DoesNotContain(Marker, Stop(Turn("Wrong refusal.", LogReply,
            Bash("python -I oqwide.py -q \"SELECT Id, Guard FROM oversight.GuardRefusal WHERE Guard = 'plan_review' AND RefusedAtUtc > '2026-12-12'\"", "17095 plan_review\n17096 plan_review"))) ?? "");
        Assert.DoesNotContain(Marker, Stop(Turn("Is it repeatable?", BuiltReply,
            Bash("grep -n -- \"--source\" \"C:/VIsual Studio Projects/Framework/tools/blind_look_check.py\"", ""))) ?? "");
    }

    [Fact]
    public void LiveAReviewerSessionIsNeverRead() =>
        Assert.DoesNotContain(Marker, Stop(Turn("Review this diff.", ClosedReply), reviewer: "1") ?? "");
}
