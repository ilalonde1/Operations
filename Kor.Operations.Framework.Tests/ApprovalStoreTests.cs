using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kor.Operations.Framework.Budget;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Cli;
using Kor.Operations.Framework.Enforce;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// Covers the class "local prompt text mistaken for shared, typed approval": real transcript shapes through capture-tool,
/// DB-only decisions, UUID idempotence, provenance negatives, timing/session boundaries, CLI failures and both consumers.
/// Writes use an uncommittable BrainDb and are checked absent afterwards. Does not prove delivery before a producer's
/// next hook, arbitrary Claude versions, cross-process races, or database-login authenticity. Same-class miss: a holder
/// of INSERT rights can forge ian-typed; two racing ingesters can insert the same UUID twice. The queued fixture's
/// fields were inspected at Framework/2c92fbae…jsonl L1274 (brain.Memory #133556); text/session are sanitized.
/// </summary>
[Collection(LiveDb.Name)]
public sealed class ApprovalStoreTests : IDisposable
{
    private readonly string _root = Path.Combine(AppContext.BaseDirectory, "approval-cases-" + Guid.NewGuid().ToString("N"));
    private readonly string _session = "zz-approval-" + Guid.NewGuid().ToString("N");
    private readonly BrainDb _db = BrainDb.OpenRolledBack();
    private readonly DateTimeOffset _now = DateTimeOffset.UtcNow;
    private const string Token = "IAN-APPROVED-COORDINATOR-WORK";
    private string Transcript => Path.Combine(_root, "repo", _session + ".jsonl");

    public ApprovalStoreTests() => Directory.CreateDirectory(Path.GetDirectoryName(Transcript)!);

    private JsonObject Prompt(string variant = "typed", string? text = null, DateTimeOffset? at = null)
    {
        var fixture = File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "Fixtures", "approval-prompts.jsonl"));
        var p = JsonNode.Parse(fixture[variant.StartsWith("attachment", StringComparison.Ordinal) ? 1 : 0])!.AsObject();
        p["sessionId"] = _session;
        p["uuid"] = Guid.NewGuid().ToString();
        p["timestamp"] = (at ?? _now.AddMinutes(-1)).ToString("O");
        if (p["attachment"] is JsonObject attachment)
        {
            p["session_id"] = _session;
            attachment["prompt"] = text ?? Token;
            attachment["timestamp"] = p["timestamp"]!.DeepClone();
            if (variant == "attachment-peer") attachment["origin"]!["kind"] = "peer";
            if (variant == "attachment-no-human") attachment.Remove("humanTurn");
            if (variant == "attachment-suggestion") p["promptSource"] = "suggestion_accepted";
            return p;
        }
        p["message"]!["content"] = text ?? Token;
        switch (variant)
        {
            case "sdk": p["entrypoint"] = "sdk-cli"; p["promptSource"] = "sdk"; break;
            case "meta": p["isMeta"] = true; p["promptSource"] = "system"; break;
            case "peer": p["origin"]!["kind"] = "peer"; break;
            case "side": p["isSidechain"] = true; break;
            case "suggestion": p["promptSource"] = "suggestion_accepted"; break;
            case "queued": p["promptSource"] = "queued"; break;
            case "tool": p["toolUseResult"] = new JsonObject(); p["message"]!["content"] = new JsonArray(new JsonObject { ["type"] = "tool_result", ["content"] = Token }); break;
            case "no-uuid": p.Remove("uuid"); break;
            case "other-session": p["sessionId"] = _session + "-other"; break;
            case "future": p["timestamp"] = _now.AddHours(1).ToString("O"); break;
        }
        return p;
    }

    private void Write(JsonObject prompt) => File.WriteAllText(Transcript, prompt.ToJsonString() + "\n");

    private (int Code, string Text, string Error) Run(params string[] args)
    {
        var output = new StringWriter(); var error = new StringWriter();
        var input = JsonSerializer.Serialize(new { tool_name = "Bash", tool_input = new { command = "git status --short" },
            tool_response = new { stdout = "", stderr = "" }, hook_event_name = "PostToolUse", cwd = _root,
            session_id = _session, transcript_path = Transcript });
        var code = Program.Run([..args, "--cache-dir", _root, "--projects-dir", _root], () => input, output, error,
            Path.Combine(_root, "errors.log"), _db);
        return (code, output.ToString(), error.ToString());
    }

    private (int Code, string Text, string Error) Find(string? session, string pattern = "^IAN-APPROVED-COORDINATOR-WORK$", string hours = "12") =>
        Run(["approval", "find", "--pattern", pattern, "--since-hours", hours, ..(session is null ? Array.Empty<string>() : new[] { "--session", session })]);

    private List<StoredEvent> Rows() => BrainStore.Last("Framework", 1000, "gate", _db).Where(e => e.Session == _session).ToList();

    [Theory]
    [InlineData("typed", true)]
    [InlineData("queued", true)]
    [InlineData("attachment", true)]
    [InlineData("sdk", false)]
    [InlineData("meta", false)]
    [InlineData("peer", false)]
    [InlineData("side", false)]
    [InlineData("suggestion", false)]
    [InlineData("tool", false)]
    [InlineData("no-uuid", false)]
    [InlineData("other-session", false)]
    [InlineData("future", false)]
    [InlineData("attachment-peer", false)]
    [InlineData("attachment-no-human", false)]
    [InlineData("attachment-suggestion", false)]
    public void TranscriptProvenanceIsRecordedAndFoundOnlyWhenTyped(string variant, bool allowed)
    {
        Write(Prompt(variant));
        Assert.Equal(0, Run("capture-tool").Code);
        Assert.Equal(allowed ? 1 : 0, Rows().Count);
        var found = Find(_session);
        Assert.Equal(allowed ? 0 : 1, found.Code);
        Assert.Contains(allowed ? "brain.Event #" : "no typed approval", found.Text);
    }

    [Fact]
    public void TypedUuidIsRecordedOnceEvenAfterCacheLossAndLineMovement()
    {
        var prompt = Prompt(); Write(prompt);
        Run("capture-tool"); Run("capture-tool");
        File.WriteAllText(Transcript, "{}\n" + prompt.ToJsonString() + "\n" + prompt.ToJsonString() + "\n");
        Run("capture-tool");
        var row = Assert.Single(Rows());
        Assert.Equal("ian-typed", row.Outcome);
        Assert.Equal("prompt " + _session + ":" + prompt["uuid"]!.GetValue<string>(), row.Ref);
        using var detail = JsonDocument.Parse(row.Detail!);
        var d = detail.RootElement;
        Assert.Equal(_session, d.GetProperty("session").GetString());
        Assert.Equal(1, d.GetProperty("line").GetInt32());
        Assert.Equal(prompt["timestamp"]!.GetValue<string>(), d.GetProperty("at").GetString());
        Assert.Equal("cli", d.GetProperty("entrypoint").GetString());
        Assert.Equal("typed", d.GetProperty("promptSource").GetString());
        Assert.Equal(Token, d.GetProperty("text").GetString());
        Assert.Equal(Transcript, d.GetProperty("transcript").GetString());
        Assert.Equal(0, Find(_session).Code);
    }

    [Theory]
    [InlineData("> IAN-APPROVED-COORDINATOR-WORK")]
    [InlineData("\"IAN-APPROVED-COORDINATOR-WORK\"")]
    [InlineData("```\nIAN-APPROVED-COORDINATOR-WORK\n```")]
    [InlineData("~~~\nIAN-APPROVED-COORDINATOR-WORK\n~~~")]
    [InlineData("the file says IAN-APPROVED-COORDINATOR-WORK")]
    [InlineData("ordinary prompt with no token")]
    public void QuotesFencesAndOrdinaryTextCannotLift(string text)
    {
        Write(Prompt(text: text)); Run("capture-tool");
        Assert.Equal(1, Find(_session).Code);
        Assert.Contains("no typed approval", Find(_session).Text);
    }

    [Fact]
    public void ScopeAndPromptTimeControlTheNewestMatch()
    {
        Seed(_session, _now.AddHours(-13), Token);
        Assert.Equal(1, Find(_session).Code);
        var id = Seed(_session, _now.AddMinutes(-2), Token);
        Seed(_session, _now.AddHours(-14), Token); // newest inserted row is not the newest prompt
        Assert.Equal(1, Find(_session + "-other").Code);
        Assert.Contains("brain.Event #" + id + " ", Find(null, Token + "$").Text);
        Assert.Contains("brain.Event #" + id + " ", Find(_session).Text);
        Seed(_session, _now.AddHours(1), Token);
        Assert.Contains("brain.Event #" + id + " ", Find(_session).Text);
    }

    [Fact]
    public void ReaderIngestsBeforeItsFirstDecisionAndThenNeedsOnlyDatabase()
    {
        Write(Prompt());
        var result = Invoke(typeof(CoordinatorApproval), "Find", [_session, _root, Transcript, _now], _db, _root);
        Assert.NotNull(result);
        Assert.Single(Rows());
        File.Delete(Transcript);
        Assert.Equal(0, Find(_session).Code);
        Assert.NotNull(Invoke(typeof(CoordinatorApproval), "Find", [_session, _root, null, _now], _db, _root));
    }

    [Theory]
    [InlineData("IAN-APPROVED-OVER-BUDGET")]
    [InlineData("IAN-APPROVED-BUDGET")]
    public void BudgetReaderIngestsBeforeDecisionAndUsesTheStoredRow(string token)
    {
        Write(Prompt(text: token + " 2248"));
        Assert.NotNull(Invoke(typeof(BudgetApproval), "Find", [2248, token, _session, _root, _root, _now], _db, _root));
        Assert.Single(Rows());
        File.Delete(Transcript);
        Assert.NotNull(Invoke(typeof(BudgetApproval), "Find", [2248, token, _session, _root, _root, _now], _db, _root));
        Assert.Null(Invoke(typeof(BudgetApproval), "Find", [22480, token, _session, _root, _root, _now], _db, _root));
    }

    [Fact]
    public void DbErrorNeverReturnsSuccessEvenWithHookFlagAndSaysWhy()
    {
        _db.Cn.Close();
        var failed = Run("approval", "find", "--pattern", Token, "--since-hours", "12", "--session", _session, "--hook");
        Assert.NotEqual(0, failed.Code);
        Assert.Contains("approval", failed.Error, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("database", failed.Error, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("brain.Event #", failed.Text);
    }

    [Fact]
    public void CaptureMasksCredentialsCapsTextAndNeverRecordsAnOrdinarySecretPrompt()
    {
        // Same recognized synthetic credential as SecretGuardTests; repeated 'A' is deliberately a placeholder there.
        const string secret = "ghp_ABCDEFGHIJKLMNOPQRSTuvwxyz123456";
        Write(Prompt(text: "ordinary " + secret)); Run("capture-tool");
        Assert.Empty(Rows());
        Write(Prompt(text: Token + "\n" + secret + "\n" + new string('x', 5000))); Run("capture-tool");
        var row = Assert.Single(Rows());
        Assert.DoesNotContain(secret, row.Detail!);
        using var detail = JsonDocument.Parse(row.Detail!);
        var text = detail.RootElement.GetProperty("text").GetString()!;
        Assert.Contains("[REDACTED", text);
        Assert.True(text.Length <= 4000);
    }

    [Fact]
    public void PartialAppendIsRetriedAndASecondTypedUuidIsNotSkipped()
    {
        Write(Prompt()); Run("capture-tool");
        var next = Prompt(text: "IAN-APPROVED-BUDGET 2248").ToJsonString();
        File.AppendAllText(Transcript, next[..(next.Length / 2)]); Run("capture-tool");
        File.AppendAllText(Transcript, next[(next.Length / 2)..] + "\n"); Run("capture-tool");
        Assert.Equal(2, Rows().Count);
        Assert.Equal(0, Find(_session, "^IAN-APPROVED-BUDGET 2248$").Code);
    }

    private int Seed(string session, DateTimeOffset at, string text) => BrainStore.Insert(new("Framework", "gate", null, null,
        "prompt " + session + ":" + Guid.NewGuid(), "ian-typed", JsonSerializer.Serialize(new { session, uuid = Guid.NewGuid(), line = 1,
            at, entrypoint = "cli", promptSource = "typed", text, transcript = "producer-on-another-machine.jsonl" }), "kor approval", session), _db);

    // Allows the cases commit to execute against the pre-change signatures. No replacement policy in the tests.
    internal static object? Invoke(Type type, string method, object?[] args, BrainDb db, string cache)
    {
        var m = type.GetMethod(method, BindingFlags.Public | BindingFlags.Static)!;
        var rest = m.GetParameters().Skip(args.Length).Select(p => p.Name switch { "db" => (object)db, "cacheDir" => cache, _ => p.DefaultValue });
        return m.Invoke(null, args.Concat(rest).ToArray());
    }

    public void Dispose()
    {
        _db.Dispose();
        using var verify = BrainDb.OpenRead(KorStandardsConnection.Login.Brain, true);
        using var c = verify.Command("SELECT COUNT(*) FROM brain.Event WHERE Session=@s OR Session=@other");
        c.Parameters.AddWithValue("@s", _session); c.Parameters.AddWithValue("@other", _session + "-other");
        Assert.Equal(0, Convert.ToInt32(c.ExecuteScalar()));
        Directory.Delete(_root, true);
    }
}
