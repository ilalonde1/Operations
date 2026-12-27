using System.Text.Json;
using Kor.Operations.Framework.Recall;
using Kor.Operations.Framework.Whole;
using Xunit;

namespace Kor.Operations.Framework.Tests;

// COVERS: strict instant cut, row binding and the retained order/report grammar.
// DOES NOT COVER: SQL execution or historical row versions (the read-only replay checks the live SELECT path).
// SAME-CLASS MISS: a row edited after T may have lost its Ian quote.
public sealed class PushBackUndoneRound3Tests
{
    internal static readonly DateTimeOffset T = DateTimeOffset.Parse("2026-10-10T12:00:00+02:00");

    // JSON keeps commit A compilable on the old records: it ignores the new temporal/name fields there.
    internal static PushBack.UndoneDocument Document(int id = 8101, bool board = true,
        string text = "ALPHA-LANE: Ian: 'Keep the alpha lane running'", int seconds = -60, string kind = "decision") =>
        JsonSerializer.Deserialize<PushBack.UndoneDocument>(JsonSerializer.Serialize(new
        {
            Id = id, Board = board, Kind = board ? "open" : kind, Text = text, What = text,
            CreatedAtUtc = T.AddSeconds(seconds).ToOffset(TimeSpan.FromHours(-7)), Name = "Earlier alpha permission"
        }))!;

    internal static PushBack.UndoneTarget Target(bool board = true, int id = 8101) =>
        JsonSerializer.Deserialize<PushBack.UndoneTarget>(JsonSerializer.Serialize(new
            { Board = board, Id = id, Action = "stopped", AsOfUtc = T }))!;

    internal static PushBack.UndoneDocument Earlier(PushBack.UndoneDocument doc)
    {
        var json = System.Text.Json.Nodes.JsonNode.Parse(JsonSerializer.Serialize(doc))!;
        json["CreatedAtUtc"] = JsonSerializer.SerializeToNode(T.AddMinutes(-1));
        json["Name"] = "Earlier alpha permission";
        return json.Deserialize<PushBack.UndoneDocument>()!;
    }

    private static PushBack.Verdict Judge(PushBack.UndoneDocument doc, string reply = "Done.", bool board = true) =>
        PushBack.UndoneRefusal(reply, new[] { Target(board, doc.Id) }, new HashSet<string>(), _ => doc);

    internal static WholeEv Prompt(DateTimeOffset? at = null) => WholeTranscript.Parse(new[] {
        JsonSerializer.Serialize(new { type = "user", timestamp = at ?? T, message = new { content = "Alpha first" } }) }, 1)[0];
    internal static WholeEv Stop(string message = "For ALPHA-LANE. OverLORD STOP. Board row 8101 carries the rest.") =>
        new(2, WholeKind.Call, "SendMessage", message, "Sent", null, false) { AnswerLine = 3, Addressee = "helper-alpha" };

    [Theory]
    [InlineData(true, 0)]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    [InlineData(false, 1)]
    public void ObjectsAtOrAfterThePromptAreSilent(bool board, int seconds) =>
        Assert.False(Judge(Document(board: board, seconds: seconds,
            text: "Ian: 'Keep ALPHA-LANE running' (#910001)"), board: board).Refuse);

    [Theory]
    [InlineData(-1, true)]
    [InlineData(0, false)]
    [InlineData(1, false)]
    public void TouchedDecisionMustStrictlyPrecedePrompt(int seconds, bool refused) =>
        Assert.Equal(refused, Judge(Document(board: false, seconds: seconds), board: false).Refuse);

    [Fact]
    public void AnIanQuoteNeedsNoCitedRecord() => Assert.True(Judge(Document()).Refuse);

    [Theory]
    [InlineData("finding", "Ian: 'Keep the alpha lane running'")]
    [InlineData("decision", "Ian approved this")]
    [InlineData("decision", "Morgan: 'Keep the alpha lane running'")]
    public void TouchedRecordRequiresDecisionKindAndItsOwnIanQuote(string kind, string text) =>
        Assert.False(Judge(Document(board: false, kind: kind, text: text), board: false).Refuse);

    [Fact]
    public void CitationWithoutIanQuoteIsSilent() => Assert.False(Judge(Document(text: "Ian approved #910001")).Refuse);

    [Fact]
    public void ByIdDropNamesTheQuotedRow()
    {
        var call = new WholeEv(2, WholeKind.Call, "Bash",
            "python oq.py -Q \"UPDATE oversight.Commitment SET State=N'dropped' WHERE Id=8101\"", "OK", null, false) { AnswerLine = 3 };
        var targets = PushBack.UndoneTargets(new[] { Prompt(), call });
        Assert.Equal(8101, Assert.Single(targets).Id);
        var verdict = PushBack.UndoneRefusal("Done.", targets, new HashSet<string>(), _ => Document());
        Assert.True(verdict.Refuse);
        Assert.Contains("dropped row 8101 \"Keep the alpha lane running\"", verdict.Reason);
    }

    [Fact]
    public void TouchedDecisionNamesItselfWithoutInventingARow()
    {
        var verdict = Judge(Document(910001, false), board: false);
        Assert.True(verdict.Refuse);
        Assert.Contains("#910001 \"Keep the alpha lane running\"", verdict.Reason);
        Assert.DoesNotContain("row 8101", verdict.Reason);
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
            _ => Document(910001, false, "Ian: 'Use point form for ALPHA-LANE'")).Refuse);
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
