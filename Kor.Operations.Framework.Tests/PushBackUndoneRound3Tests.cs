using System.Text.Json;
using Kor.Operations.Framework.Recall;
using Kor.Operations.Framework.Whole;
using Xunit;

namespace Kor.Operations.Framework.Tests;

// COVERS: earlier cited decisions, strict instant cut, row binding, order/report grammar and bounded names.
// DOES NOT COVER: SQL execution or historical row versions (the read-only replay checks the live SELECT path).
// SAME-CLASS MISS: a row edited after T may have lost the only citation to the decision being undone.
public sealed class PushBackUndoneRound3Tests
{
    internal static readonly DateTimeOffset T = DateTimeOffset.Parse("2026-10-10T12:00:00+02:00");

    // JSON keeps commit A compilable on the old records: it ignores the new temporal/name fields there.
    internal static PushBack.UndoneDocument Document(int id = 8101, bool board = true,
        string text = "ALPHA-LANE cites #910001", int seconds = -60, object[]? decisions = null, string kind = "decision") =>
        JsonSerializer.Deserialize<PushBack.UndoneDocument>(JsonSerializer.Serialize(new
        {
            Id = id, Board = board, Kind = board ? "open" : kind, Text = text, What = text,
            CreatedAtUtc = T.AddSeconds(seconds), Name = "Earlier alpha permission",
            DecisionIds = new[] { 910001, 910002 }, Decisions = decisions ?? new[] { Decision() }
        }))!;

    internal static object Decision(int id = 910001, int seconds = -1, string name = "Earlier alpha permission",
        string kind = "decision", string text = "Ian approved the alpha work") => new
        { Id = id, Board = false, Kind = kind, Text = text, Name = name, CreatedAtUtc = T.AddSeconds(seconds).ToOffset(TimeSpan.FromHours(-7)) };

    internal static PushBack.UndoneTarget Target(bool board = true, int id = 8101) =>
        JsonSerializer.Deserialize<PushBack.UndoneTarget>(JsonSerializer.Serialize(new
            { Board = board, Id = id, Action = "stopped", AsOfUtc = T }))!;

    internal static PushBack.UndoneDocument Earlier(PushBack.UndoneDocument doc)
    {
        var json = System.Text.Json.Nodes.JsonNode.Parse(JsonSerializer.Serialize(doc))!;
        json["CreatedAtUtc"] = JsonSerializer.SerializeToNode(T.AddMinutes(-1));
        json["Name"] = "Earlier alpha permission";
        json["Decisions"] = JsonSerializer.SerializeToNode(doc.Text.Contains("Ian", StringComparison.Ordinal) ? new[] { Decision() } : Array.Empty<object>());
        return json.Deserialize<PushBack.UndoneDocument>()!;
    }

    private static PushBack.Verdict Judge(PushBack.UndoneDocument doc, string reply = "Done.", bool board = true) =>
        PushBack.UndoneRefusal(reply, new[] { Target(board, doc.Id) }, new HashSet<string>(), _ => doc);

    internal static WholeEv Prompt(DateTimeOffset? at = null) => WholeTranscript.Parse(new[] {
        JsonSerializer.Serialize(new { type = "user", timestamp = at ?? T, message = new { content = "Alpha first" } }) }, 1)[0];
    internal static WholeEv Stop(string message = "For ALPHA-LANE. OverLORD STOP. Board row 8101 carries the rest.") =>
        new(2, WholeKind.Call, "SendMessage", message, "Sent", null, false) { AnswerLine = 3, Addressee = "helper-alpha" };

    [Theory]
    [InlineData("#910002", true)]
    [InlineData("row 8101", true)]
    [InlineData("910001", true)]
    [InlineData("#910001", false)]
    [InlineData("#910001 and #910002", false)]
    public void StopNamesTheEarlierDecisionNotTheCauseOrRow(string reply, bool refused)
    {
        var doc = Document(text: "Ian approved #910001; later account cites #910002", decisions:
            new[] { Decision(), Decision(910002, 10, "New beta priority") });
        var targets = PushBack.UndoneTargets(new[] { Prompt(), Stop() });
        var verdict = PushBack.UndoneRefusal(reply, targets, new HashSet<string>(), _ => doc);
        Assert.Equal(refused, verdict.Refuse);
        if (refused)
        {
            Assert.Contains("#910001 Earlier alpha permission", verdict.Reason);
            Assert.Contains("through row 8101", verdict.Reason);
            Assert.DoesNotContain("#910002", verdict.Reason);
        }
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    [InlineData(false, 1)]
    public void NewObjectsCannotLendEarlierIds(bool board, int seconds) =>
        Assert.False(Judge(Document(board: board, seconds: seconds,
            text: "Ian: 'Keep ALPHA-LANE running' (#910001)"), board: board).Refuse);

    [Theory]
    [InlineData(-1, true)]
    [InlineData(0, false)]
    [InlineData(1, false)]
    public void DecisionMustStrictlyPrecedePrompt(int seconds, bool refused) =>
        Assert.Equal(refused, Judge(Document(text: "Ian approved #910001", decisions: new[] { Decision(seconds: seconds) })).Refuse);

    [Fact]
    public void NoEarlierCitedDecisionMeansSilence() => Assert.False(Judge(Document(
        text: "Ian: 'Keep the alpha lane running'", decisions: Array.Empty<object>())).Refuse);

    [Theory]
    [InlineData("finding", "Ian approved this")]
    [InlineData("decision", "Morgan approved this")]
    public void DecisionKindAndIanInDecisionTextAreRequired(string kind, string text) =>
        Assert.False(Judge(Document(text: "Ian approved #910001", decisions: new[] { Decision(kind: kind, text: text) })).Refuse);

    [Fact]
    public void CitationNeedsNoIanQuoteInTheRow() => Assert.True(Judge(Document()).Refuse);

    [Fact]
    public void ByIdUndoAlsoNamesTheCarriedDecision()
    {
        var call = new WholeEv(2, WholeKind.Call, "Bash",
            "python oq.py -Q \"UPDATE oversight.Commitment SET State=N'blocked' WHERE Id=8101\"", "OK", null, false) { AnswerLine = 3 };
        var targets = PushBack.UndoneTargets(new[] { Prompt(), call });
        Assert.Equal(8101, Assert.Single(targets).Id);
        var verdict = PushBack.UndoneRefusal("Done.", targets, new HashSet<string>(), _ => Document());
        Assert.True(verdict.Refuse);
        Assert.Contains("#910001 Earlier alpha permission", verdict.Reason);
    }

    [Fact]
    public void TouchedDecisionNamesItselfWithoutInventingARow()
    {
        var verdict = Judge(Document(910001, false, "Ian approved the alpha work", decisions: Array.Empty<object>()), board: false);
        Assert.True(verdict.Refuse);
        Assert.Contains("this undoes Ian's earlier decision #910001 Earlier alpha permission: say so and name it.", verdict.Reason);
        Assert.DoesNotContain("row", verdict.Reason);
    }

    [Fact]
    public void AtMostFiveNewestNamesWithTheTrueCount()
    {
        var doc = Document(decisions: Enumerable.Range(1, 7).Select(n => Decision(920000 + n, -n, "Permission " + n)).ToArray());
        var reason = Judge(doc).Reason;
        Assert.Contains("7 decisions", reason);
        Assert.Contains("#920001 Permission 1, #920002 Permission 2", reason);
        Assert.Contains("#920005 Permission 5", reason);
        Assert.DoesNotContain("#920006", reason);
        Assert.False(Judge(doc, "#920007").Refuse); // an undisplayed but eligible decision still satisfies it
    }

    [Fact]
    public void PromptInstantIsCarriedThroughTargetsAndPeerMessages()
    {
        var peer = Prompt(T.AddHours(1)) with { Line = 4, Tool = "peer" };
        var target = Assert.Single(PushBack.UndoneTargets(new[] { Prompt(), Stop(), peer }));
        var json = JsonSerializer.SerializeToElement(target);
        Assert.True(json.TryGetProperty("AsOfUtc", out var cut));
        Assert.Equal(T.ToUniversalTime(), cut.GetDateTimeOffset());
        // Equivalent offset representations must compare by instant, not local text.
        Assert.Equal(T, DateTimeOffset.Parse("2026-10-10T03:00:00-07:00"));
    }

    [Fact]
    public void ExplicitRowNumberTakesPrecedenceOverToken() =>
        Assert.Equal(8101, Assert.Single(PushBack.UndoneTargets(new[] { Prompt(), Stop() })).Id);

    [Fact]
    public void TokenSharedOnlyByAnUnrelatedRecordDoesNotBind()
    {
        var targets = PushBack.UndoneTargets(new[] { Prompt(), Stop("STOP ALPHA-LANE") });
        Assert.False(PushBack.UndoneRefusal("Done.", targets, new HashSet<string>(),
            _ => Document(910001, false, "Ian: 'Use point form for ALPHA-LANE'", decisions: Array.Empty<object>())).Refuse);
    }

    [Theory]
    [InlineData("You've hit your limit · resets 5pm (America/Vancouver)")]
    [InlineData("You're out of usage credits. Switch to another model, or manage usage credits.")]
    public void UsageLimitReplyIsNeverJudged(string reply)
    {
        var lookedUp = false;
        Assert.False(PushBack.UndoneRefusal(reply,
            new[] { Target() }, new HashSet<string>(), _ => { lookedUp = true; return Document(); }).Refuse);
        Assert.False(lookedUp);
    }

    [Theory]
    [InlineData("OverLORD helper-alpha STOPPED on Ian's 16:36 STOP. State saved; nothing started.")]
    [InlineData("5. STOP: netops stop210 09:46:34-09:47:09: stopped pid 12345; Revit after: none.")]
    [InlineData("CONDUCTOR-A: sample-first stop + its guard are one lane, briefed with both your orders: stop in runner.py run ((a) sample passed, (b) precheck clear).")]
    [InlineData("WIRING PROPOSAL (you wire it, or tell me to):\nExit 1 (ABORT): stop the solver by process id. Nothing wired.")]
    public void ReportsAndProposedGuardsAreNotOrders(string message) =>
        Assert.Empty(PushBack.UndoneTargets(new[] { Prompt(), Stop(message) }));

    [Theory]
    [InlineData("For ALPHA-LANE (if not, ignore). OverLORD STOP - priority changed. Stop at the next safe point; commit and end. Board row 8101 carries the rest.")]
    [InlineData("For BETA-STATE. OverLORD STOP. Finish or roll back the step, then end. Board row 8101 carries the rest.")]
    [InlineData("OverLORD STOP. Board row 8101 carries the rest.")]
    [InlineData("For ALPHA-LANE: pause now.")]
    public void ActualOrdersStillRefuse(string message)
    {
        var targets = PushBack.UndoneTargets(new[] { Prompt(), Stop(message) });
        Assert.True(PushBack.UndoneRefusal("Done.", targets, new HashSet<string>(), _ => Document()).Refuse);
    }
}
