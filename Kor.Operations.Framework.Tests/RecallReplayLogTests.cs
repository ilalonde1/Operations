using System.Text.Json;
using Kor.Operations.Framework.Recall;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// Board row 9680: <see cref="RecallReplayLog"/> reads what the recall hook INJECTED from a transcript, joined to its call. On a fixture
/// transcript written here: a prompt with its UserPromptSubmit attachment, a Bash call with its PreToolUse attachment and the hook_success
/// copy Claude Code also writes, a job fix list, another hook's attachment, and a sidechain line.
/// Compares: the joined refs, their source, the call text (description + command, as the live hook reads it), the copies not counted.
/// Does NOT compare: a real transcript's formats beyond these (an attachment type Claude Code renames reads as nothing - the attachment
/// count beside the joined count is how a reader sees it). Same-class miss: a UserPromptSubmit attachment written BEFORE its prompt
/// would join to the previous prompt.
/// </summary>
public class RecallReplayLogTests
{
    private static string Line(object o) => JsonSerializer.Serialize(o);

    [Fact]
    public void LoggedInjectionsJoinToTheirCallsAndCopiesAreNotCounted()
    {
        var path = Path.Combine(Path.GetTempPath(), "kor-replaylog-" + Guid.NewGuid().ToString("N") + ".jsonl");
        File.WriteAllLines(path, Fixture());
        try
        {
            var t = RecallReplayLog.Read(path);
            Assert.Equal(2, t.Attachments);   // the recall ones only: not [kor spend], not the hook_success copy
            Assert.Equal(0, t.Unjoined);
            Assert.Equal(new[] { "record #157008", "board row 1647", "board row 2013" }, t.Logged.Select(l => l.Ref).ToArray());
            Assert.Equal(new[] { "brain", "brain", "job" }, t.Logged.Select(l => l.Source).ToArray());
            Assert.Equal("Close row 10361 now", t.Logged[0].Call);
            Assert.Equal("UserPromptSubmit", t.Logged[0].Event);
            Assert.Equal("Read the job config\ncat jobs/31218-01-x/job.json", t.Logged[1].Call);
            Assert.Equal("toolu_A", t.Logged[1].Key);
            Assert.DoesNotContain(t.Moments, m => m.Key == "toolu_B");   // a sidechain line is a helper's, not this session's
            Assert.Equal(2, t.Moments.Count);
        }
        finally { File.Delete(path); }
    }

    /// <summary>Review 6965: the same transcript given twice (a copied or forked session holds the same tool_use ids and prompt keys) made
    /// the replay's by-key map throw. Merged, each call is counted once with its first transcript's refs, and the repeats are counted.</summary>
    [Fact]
    public void ACallInTwoTranscriptsIsCountedOnceAndDoesNotThrow()
    {
        var dir = Path.Combine(Path.GetTempPath(), "kor-replaylog-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var a = Path.Combine(dir, "a.jsonl");
            var b = Path.Combine(dir, "b.jsonl");
            File.WriteAllLines(a, Fixture());
            File.WriteAllLines(b, Fixture());
            var (moments, logged, repeated) = RecallReplayLog.Merge(new[] { RecallReplayLog.Read(a), RecallReplayLog.Read(b) });
            Assert.Equal(2, moments.Count);
            Assert.Equal(2, repeated);
            Assert.Equal(new[] { "record #157008", "board row 1647", "board row 2013" }, logged.Select(l => l.Ref).ToArray());
            Assert.All(moments, m => Assert.Equal(a, m.File));
            Assert.All(logged, l => Assert.Equal(a, l.File));
            var byKey = moments.ToDictionary(m => m.Key, StringComparer.Ordinal);   // the map that threw
            Assert.Equal(2, byKey.Count);
        }
        finally { Directory.Delete(dir, true); }
    }

    /// <summary>Review 6975: a FORK, not a copy - the same lines under a new sessionId, plus a call after the fork. Its tool calls share
    /// their tool_use ids with the parent and merge; its copied prompt's key (prompt:{session}:{line}) is new, so that prompt and its logged
    /// ref are counted a second time. Pins the miss RecallReplayLog.Merge states; a change that fixes it changes this test.</summary>
    [Fact]
    public void AForkMergesItsToolCallsButCountsItsCopiedPromptsTwice()
    {
        var dir = Path.Combine(Path.GetTempPath(), "kor-replaylog-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var a = Path.Combine(dir, "a.jsonl");
            var b = Path.Combine(dir, "b.jsonl");
            File.WriteAllLines(a, Fixture());
            var after = Line(new { type = "assistant", sessionId = "s2", timestamp = "2026-12-20T10:01:00Z",
                                   message = new { role = "assistant", content = new object[] { new { type = "tool_use", id = "toolu_C", name = "Bash", input = new { command = "git status" } } } } });
            File.WriteAllLines(b, Fixture().Select(l => l.Replace("\"sessionId\":\"s1\"", "\"sessionId\":\"s2\"")).Append(after));
            var (moments, logged, repeated) = RecallReplayLog.Merge(new[] { RecallReplayLog.Read(a), RecallReplayLog.Read(b) });
            Assert.Equal(1, repeated);                                                        // toolu_A only
            Assert.Single(moments, m => m.Key == "toolu_A");
            Assert.Single(moments, m => m.Key == "toolu_C");                                  // the call after the fork is its own
            Assert.Equal(2, moments.Count(m => m.Event == "UserPromptSubmit"));               // the copied prompt: counted twice
            Assert.Equal(2, logged.Count(l => l.Ref == "record #157008"));                    // and its logged ref with it
            Assert.Single(logged, l => l.Ref == "board row 1647");                            // a tool call's refs: once
        }
        finally { Directory.Delete(dir, true); }
    }

    private static string[] Fixture()
    {
        var head = BrainRecall.HookHead;
        return new[]
        {
            Line(new { type = "user", sessionId = "s1", timestamp = "2026-12-20T10:00:00Z", message = new { role = "user", content = "Close row 10361 now" } }),
            Line(new { type = "attachment", sessionId = "s1", timestamp = "2026-12-20T10:00:01Z",
                       attachment = new { type = "hook_additional_context", hookEvent = "UserPromptSubmit", toolUseID = "hook-1",
                                          content = new[] { head + "\n- record #157008 [finding, Framework, 18 Dec] sd-handover: rows 10361/10356 to close" } } }),
            Line(new { type = "attachment", sessionId = "s1", timestamp = "2026-12-20T10:00:01Z",
                       attachment = new { type = "hook_additional_context", hookEvent = "UserPromptSubmit", toolUseID = "hook-2", content = new[] { "[kor spend] 5,261M raw tokens" } } }),
            Line(new { type = "assistant", sessionId = "s1", timestamp = "2026-12-20T10:00:05Z",
                       message = new { role = "assistant", content = new object[] { new { type = "tool_use", id = "toolu_A", name = "Bash", input = new { description = "Read the job config", command = "cat jobs/31218-01-x/job.json" } } } } }),
            Line(new { type = "attachment", sessionId = "s1", timestamp = "2026-12-20T10:00:06Z",
                       attachment = new { type = "hook_success", hookEvent = "PreToolUse", toolUseID = "toolu_A", stdout = head + "\n- record #1 [x]" } }),
            Line(new { type = "attachment", sessionId = "s1", timestamp = "2026-12-20T10:00:06Z",
                       attachment = new { type = "hook_additional_context", hookEvent = "PreToolUse", toolUseID = "toolu_A",
                                          content = new[] { head + "\n- board row 1647 [open, owner Virtual Drafter] cover 3D\n" + RecallReplayLog.JobHead + ", row 2031) - job 31218: 1 open row(s)\n- board row 2013 [open, owner Virtual Drafter] Ian asks\nIAN'S STANDING ASKS: 3 open row(s)" } } }),
            Line(new { type = "assistant", isSidechain = true, sessionId = "s1", timestamp = "2026-12-20T10:00:07Z",
                       message = new { role = "assistant", content = new object[] { new { type = "tool_use", id = "toolu_B", name = "Bash", input = new { command = "echo side" } } } } }),
        };
    }

    [Fact]
    public void ASampleAndItsSplitAreRedrawnTheSameAndSplitBySession()
    {
        var pop = Enumerable.Range(0, 500).Select(i => (Session: "s" + (i % 13), Id: i)).ToList();
        var a = RecallReplayLog.SampleSplit(pop, x => x.Session, 200, 9680);
        var b = RecallReplayLog.SampleSplit(pop, x => x.Session, 200, 9680);
        Assert.Equal(a.Select(x => (x.Item.Id, x.Split)), b.Select(x => (x.Item.Id, x.Split)));
        Assert.Equal(200, a.Count);
        Assert.All(a.GroupBy(x => x.Item.Session), g => Assert.Single(g.Select(x => x.Split).Distinct()));
        Assert.True(a.Count(x => x.Split == "held-back") * 2 >= 200);
        var (lo, hi) = RecallReplayLog.Wilson(21, 200);
        Assert.InRange(lo, 6.5, 7.5);
        Assert.InRange(hi, 15.0, 16.0);
    }
}
