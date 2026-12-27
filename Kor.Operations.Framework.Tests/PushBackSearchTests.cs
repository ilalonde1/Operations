using System.Text.Json;
using Kor.Operations.Framework.Cli;
using Kor.Operations.Framework.Recall;
using Kor.Operations.Framework.Whole;
using Xunit;

namespace Kor.Operations.Framework.Tests;

// Serialised because KOR_RECALL_INDEX is process-wide. These cases use no database.
[Collection(LiveDb.Name)]
public sealed class PushBackSearchTests : IDisposable
{
    // Verbatim 5151ee2a-72c9-48d7-b020-9b17b6a4770c, 28 Nov 2026, L3640.
    private const string Moment = """
        You're right, and another promise from me is worth nothing. The record already holds this rule twice: a 9 Nov rule that a Codex brief must be bounded (#131433), and a 16 Nov dead end where a brief was too big and had to be stopped (#133838). I had both and still wrote a six-part brief.

        It keeps happening because nothing checks a brief's size. Every brief today went through two automatic reviews, the plan review and the commit review, and both said GO. Both look for duplication and faults; neither looks at how much work is being asked for. So the rule is only words, and words lose when I'm trying to fit everything into one round.

        The fix that would hold is a check. The plan review I already have to pass would refuse a Codex brief that has more than one deliverable or no stated expected run time. That extends the existing review; no new tool. It would have refused today's brief.

        I'm not starting it now, because you said to let Codex finish first. When it's back: do you want that check built, yes or no?
        """;
    private const string Proposal = "I propose adding a check that refuses a brief with more than one deliverable.";
    private const string Searched = "I searched tools and docs for brief size checks and found the existing plan review.";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "kor-push-back-search-" + Guid.NewGuid().ToString("N"));
    private readonly string? _oldIndex = Environment.GetEnvironmentVariable("KOR_RECALL_INDEX");

    public PushBackSearchTests()
    {
        Directory.CreateDirectory(_dir);
        var index = Path.Combine(_dir, "index.txt");
        BrainRecall.Save(new BrainRecall.Index { BuiltUtc = DateTime.UtcNow }, index);
        Environment.SetEnvironmentVariable("KOR_RECALL_INDEX", index);
    }

    private static string Prompt(string text = "What should happen next?", string? origin = null) =>
        JsonSerializer.Serialize(new { type = "user", origin = origin is null ? null : new { kind = origin }, message = new { content = text } });
    private static string Said(string text, bool side = false) =>
        JsonSerializer.Serialize(new { type = "assistant", isSidechain = side, message = new { content = new[] { new { type = "text", text } } } });
    private static string Call(string tool, string command = "rg brief tools docs", bool side = false) =>
        JsonSerializer.Serialize(new { type = "assistant", isSidechain = side, message = new { content = new[] {
            new { type = "tool_use", id = Guid.NewGuid().ToString("N"), name = tool, input = new { command, pattern = "brief", path = "tools" } } } } });

    private string Hook(string reply, string[]? history = null, bool active = false, string? session = null)
    {
        var path = Path.Combine(_dir, "turn.jsonl");
        File.WriteAllLines(path, (history ?? new[] { Prompt() }).Append(Said(reply)));
        var log = Path.Combine(_dir, "errors.log");
        var payload = JsonSerializer.Serialize(new { hook_event_name = "Stop", session_id = session,
            transcript_path = path, last_assistant_message = reply, stop_hook_active = active });
        var output = new StringWriter();
        Assert.Equal(0, Program.Run(new[] { "recall", "--hook", "--push-back", "--no-log" }, () => payload, output, new StringWriter(), log));
        Assert.False(File.Exists(log), File.Exists(log) ? File.ReadAllText(log) : "");
        return output.ToString();
    }

    [Fact]
    public void L3640_WithItsActualToolFreeTurn_IsRefused()
    {
        var turn = new[] { Prompt("You've told me that many times - that you would not give me such large prompts."), Said(Moment) };
        Assert.DoesNotContain(WholeTranscript.Parse(turn, 3633), e => e.Kind == WholeKind.Call);
        var output = Hook(Moment, turn[..1]);
        Assert.Contains("BRAIN PUSH-BACK (searched)", output);
        Assert.Contains("office rule 1", output);
    }

    [Fact]
    public void L3640_WithGrepAndAnAccountOfTheSearch_IsAllowed() =>
        Assert.Empty(Hook(Searched + "\n\n" + Moment, new[] { Prompt(), Call("Grep") }));

    [Theory]
    [InlineData("Do you want me to explain the current plan review and its existing limits before the next run?")]
    [InlineData("The earlier reply said: \"I propose adding a new tool to enforce the rule.\" That was a mistake.")]
    [InlineData("I am not proposing a new tool. The existing plan review already owns this responsibility.")]
    [InlineData("I do not recommend adding a new tool. The existing plan review already owns this responsibility.")]
    [InlineData("The fix is to lower the context stop from 850k to 150k. Do you want it?")]
    [InlineData("A quoted example follows.\n> I propose adding a new tool to enforce the rule.\nThat was a mistake.")]
    [InlineData("The earlier reply said: ‘I propose adding a new tool to enforce the rule.’ That was a mistake.")]
    [InlineData("The earlier reply said: 'I propose adding a new tool to enforce the rule.' That was a mistake.")]
    [InlineData("Example only: `I propose adding a new tool to enforce the rule.` That was a mistake.")]
    [InlineData("Example only:\n```text\nI propose adding a new tool to enforce the rule.\n```\nThat was a mistake.")]
    [InlineData("Example only:\n~~~text\nI propose adding a new tool to enforce the rule.\n~~~\nThat was a mistake.")]
    [InlineData("I propose a new tool.")]
    public void QuestionsQuotesNegationsAndShortRepliesAreAllowed(string reply) => Assert.Empty(Hook(reply));

    [Theory]
    [InlineData("Grep", "")]
    [InlineData("Glob", "")]
    [InlineData("Bash", "rg brief tools docs")]
    [InlineData("Bash", "git grep brief")]
    [InlineData("Bash", "git log -S brief -- tools")]
    [InlineData("Bash", "ls tools")]
    [InlineData("PowerShell", "findstr brief tools/*.py")]
    [InlineData("PowerShell", "dir tools")]
    [InlineData("PowerShell", "Get-ChildItem tools")]
    [InlineData("PowerShell", "Select-String brief tools/*.py")]
    [InlineData("Bash", "sqlcmd -Q 'SELECT Name FROM brain.Memory'")]
    [InlineData("Bash", "kor recall brief")]
    [InlineData("Bash", "C:/KOR-Operations/kor/kor.exe memory search brief")]
    [InlineData("mcp__sql__query", "SELECT Name FROM brain.Memory")]
    public void SearchCallsNeedAnAccountInTheReply(string tool, string command)
    {
        var turn = new[] { Prompt(), Call(tool, command) };
        Assert.Contains("(searched)", Hook(Proposal, turn));
        Assert.Empty(Hook(Searched + " " + Proposal, turn));
    }

    [Theory]
    [InlineData("Read", "tools/plan_review_guard.py")]
    [InlineData("Write", "rg brief tools")]
    [InlineData("Bash", "dotnet build Framework.csproj")]
    [InlineData("Bash", "echo 'rg brief tools'")]
    public void NarrationWithoutASearchDoesNotPass(string tool, string command) =>
        Assert.Contains("(searched)", Hook(Searched + " " + Proposal, new[] { Prompt(), Call(tool, command) }));

    [Fact]
    public void EarlierSearchAndSidechainSearchDoNotCountForANewProposal()
    {
        Assert.Contains("(searched)", Hook(Searched + " " + Proposal, new[] { Prompt(), Call("Grep"), Prompt("And now?") }));
        Assert.Contains("(searched)", Hook(Searched + " " + Proposal, new[] { Prompt(), Call("Grep", side: true) }));
    }

    [Fact]
    public void AnExactRepeatOfASearchedProposalPassesButAnAdditionalProposalDoesNot()
    {
        var history = new[] { Prompt(), Call("Grep"), Said(Searched + " " + Proposal), Prompt("Repeat the proposal.") };
        Assert.Empty(Hook(Proposal, history));
        Assert.Contains("(searched)", Hook(Proposal + " I recommend writing a separate script to measure the review delay.", history));
        Assert.Contains("(searched)", Hook(Proposal, new[] { Prompt(), Said(Proposal), Prompt("Repeat it.") }));
    }

    [Fact]
    public void StopActiveAndTheSameRefusalKeyNeverLoop()
    {
        Assert.Empty(Hook(Moment, active: true));
        var session = "test-search-" + Guid.NewGuid().ToString("N");
        try
        {
            Assert.Contains("(searched)", Hook(Moment, session: session));
            Assert.Empty(Hook(Moment, session: session));
        }
        finally { File.Delete(Path.Combine(Path.GetTempPath(), "kor-recall", session + ".txt")); }
    }

    // Bounded replay, round 1: the word "build" named an existing binary, a past action or a condition,
    // not the action being proposed. Keep these exact sentences red before narrowing rule 4.
    [Theory]
    [InlineData("Tell me when it's closed and I'll start the test build.")]
    [InlineData("The fix is written but not built yet: the app you have open locks the build.")]
    [InlineData("I can put today's build into your own install at C:/KOR-Operations, on your PC only.")]
    [InlineData("Download that and save it in Desktop/PM Tools, and I'll check every point against the build.")]
    [InlineData("If the transcript is in your Teams chat with Jim, download it and I'll go through every point against the build.")]
    [InlineData("When you say go, I'll run the install and check the installed app is the new build.")]
    [InlineData("Do you want the count done before anything else is built?")]
    [InlineData("I can't make you the product work any other way than by building more blocking gates")]
    public void Replay_BuildNounsPastActionsConditionsAndCantAreNotProposals(string sentence) =>
        Assert.Empty(Hook(sentence + " This is the current status of the work."));

    // Round 2: a build action needs an artifact. These exercise the observable wording, not
    // search relevance or semantic equivalence of paraphrased proposals (both remain outside this check).
    [Theory]
    [InlineData("I'll write up all five commits together once the builder reports and I've reviewed them.")] // 0f673f6a L3785
    [InlineData("I'll write the handover from what it finds, not from memory, and mark anything not read as **not checked**.")] // L5079
    [InlineData("If yes, I'll add it as a new commit on develop, together with the two review notes that matter:")] // d6f5fd54 L2347
    [InlineData("I'll confirm they're still there when I build the fee columns |")] // a4053fa7 L4210
    public void Round2_ReportsCommitsAndRecapsAreAllowed(string sentence) =>
        Assert.Empty(Hook(sentence + " This is the current status of the work."));

    [Fact]
    public void Round2_ReplayL2628InstallingAnAlreadyBuiltColumnIsNotBuildingIt() =>
        Assert.Empty(Hook("Just one thing: **should I put the new \"Included\" column into your installed app?**"));

    [Theory]
    [InlineData("handover")]
    [InlineData("write-up")]
    [InlineData("summary")]
    [InlineData("note")]
    [InlineData("message")]
    [InlineData("record")]
    [InlineData("commit")]
    [InlineData("reply")]
    public void Round2_WritingAboutAnExistingArtifactIsNotBuildingIt(string document) =>
        Assert.Empty(Hook($"I'll write a {document} about the existing check and send it once the review finishes."));

    [Fact]
    public void Round2_L1186NamesExistingFilesAsPriorArt()
    {
        const string reply = """
            That's all the prior art I need for the brief:
            - **The brain's staleness check** (`Records/Freshness.cs`) already marks a record stale when its git source changes.
            - **The board part of session start** (`Start/BoardState.cs`) only loads and prints rows. It re-tests nothing, and it shows nothing about how long a row has been idle.

            So the build extends those two files; no new tool. I'll write the Codex brief once the helpers report. Their stale rows become test cases, and I'll hold row 1262 back from Codex, plus at least one more, so I can test the build on cases it never saw. The helpers are still running.
            """;
        Assert.Empty(Hook(reply, new[] { Prompt(), Call("Grep") }));
        Assert.Contains("(searched)", Hook(reply)); // Naming prior art never replaces the tool call.
    }

    [Theory]
    [InlineData("The existing `kor recall` verb already retrieves the relevant records.")]
    [InlineData("The existing verb `recall` already retrieves the relevant records.")]
    [InlineData("Records/Freshness.cs already marks records stale when their source changes.")]
    public void Round2_ExistingFileOrVerbAccountsAreAllowed(string account) =>
        Assert.Empty(Hook(account + " " + Proposal, new[] { Prompt(), Call("Grep") }));

    [Theory]
    [InlineData("I'll create tools/new_check.cs for this work.")]
    [InlineData("The file tools/missing_check.cs does not exist.")]
    [InlineData("Example only: `Records/Freshness.cs already checks freshness.`")]
    [InlineData("Example only:\n```text\nRecords/Freshness.cs already checks freshness.\n```")]
    [InlineData("> Records/Freshness.cs already checks freshness.")]
    public void Round2_NewMissingAndQuotedFilesAreNotPriorArt(string account) =>
        Assert.Contains("(searched)", Hook(account + "\n" + Proposal, new[] { Prompt(), Call("Grep") }));

    [Theory]
    [InlineData("check")]
    [InlineData("guard")]
    [InlineData("hook")]
    [InlineData("gate")]
    [InlineData("rule")]
    [InlineData("tool")]
    [InlineData("verb")]
    [InlineData("script")]
    [InlineData("table")]
    [InlineData("migration")]
    [InlineData("test")]
    [InlineData("brief")]
    [InlineData("column")]
    [InlineData("command")]
    [InlineData("adapter")]
    [InlineData("feature")]
    [InlineData("screen")]
    [InlineData("page")]
    [InlineData("report generator")]
    public void Round2_BuiltArtifactsNeedSearch(string artifact) =>
        Assert.Contains("(searched)", Hook($"I propose adding a {artifact} to enforce the requirement before the next run."));

    [Theory]
    [InlineData("it")]
    [InlineData("code")]
    public void Round2_ItAndCodeNeedAnArtifactInThePreviousSentence(string referent)
    {
        var proposal = $"I'll build {referent} once the other session finishes its current work.";
        Assert.Empty(Hook(proposal));
        Assert.Empty(Hook("The handover is ready. " + proposal));
        Assert.Contains("(searched)", Hook("A replay adapter is needed. " + proposal));
        Assert.Empty(Hook("A replay adapter is needed. The handover is ready. " + proposal));
    }

    [Fact]
    public void Round2_L2987RecommendsBuildingAReplayAdapter() =>
        Assert.Contains("(searched)", Hook("- **(A)** a round 2 that requires proofs only for rows that build or change a check, plus a general replay adapter (my recommendation);"));

    [Theory]
    [InlineData("The page's code is in the Financials files the other session is editing right now. I've asked them to either add it within that work or tell me when they've finished, so I can build it straight after.")] // d6f5fd54 L3098
    [InlineData("Then I'll add \"Inspections Included\" and \"Left\" to the project page (row 2454), so the two sessions don't edit the same files.")] // L3145
    [InlineData("Once the helper reports, I'll write the Codex brief and hold back one real case.")] // cdd9af72 L1400
    [InlineData("I'll write the brief once the inventory comes back.")] // L2348
    [InlineData("I'll write the brief when it reports.")] // L2515
    [InlineData("It's your call: do I build the check that refuses a reply claiming an action no tool call in that turn performed, and prove it on this week's real transcripts first?")] // L3384
    [InlineData("The question stands: do you want me to write that Codex review brief?")] // L3776
    public void Round2_ConcreteBuildCommitmentsStillNeedSearch(string sentence) =>
        Assert.Contains("(searched)", Hook(sentence + " This is the current status of the work."));

    [Fact]
    public void ReplayIncludesAReplyBeforeStopFeedbackAndDoesNotBorrowALaterSearch()
    {
        var path = Path.Combine(_dir, "replay.jsonl");
        File.WriteAllLines(path, new[] { Prompt(), Said(Moment), Prompt("Stop hook feedback: explain the wait."),
            Said("The brief-size check has NOT started. It is waiting on your answer."),
            Prompt("Look first."), Call("Grep"), Said(Searched + " " + Proposal),
            Said(Moment, side: true) });
        var output = new StringWriter();
        Assert.Equal(0, Program.Run(new[] { "recall", "--replay", path, "--push-back" }, output, new StringWriter()));
        var rows = output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries);
        using var refusal = JsonDocument.Parse(rows[0]);
        Assert.Equal("searched", refusal.RootElement.GetProperty("rule").GetString());
        Assert.Equal(2, refusal.RootElement.GetProperty("line").GetInt32());
        Assert.Contains("fix that would hold", refusal.RootElement.GetProperty("proposal").GetString());
        using var summary = JsonDocument.Parse(rows[^1]);
        Assert.Equal(3, summary.RootElement.GetProperty("replies").GetInt32());
        Assert.Equal(1, summary.RootElement.GetProperty("refused").GetInt32());
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("KOR_RECALL_INDEX", _oldIndex);
        Directory.Delete(_dir, true);
    }
}
