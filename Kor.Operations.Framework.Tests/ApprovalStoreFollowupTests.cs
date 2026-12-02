using System.Text.Json;
using System.Text;
using Kor.Operations.Framework.Budget;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.Cli;
using Kor.Operations.Framework.Enforce;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>Boundary cases found while implementing the frozen approval cases: clipped tokens, DB-only exclusions,
/// transaction/checkpoint lifetime, and the CLI's calling session. Does not simulate interprocess insert races or
/// authenticate a DB login. Same-class miss: an unwired producer hook cannot deliver a token to a remote consumer.</summary>
[Collection(LiveDb.Name)]
public sealed class ApprovalStoreFollowupTests : IDisposable
{
    private readonly string _root = Path.Combine(AppContext.BaseDirectory, "approval-followup-" + Guid.NewGuid().ToString("N"));
    private readonly string _session = "zz-approval-" + Guid.NewGuid().ToString("N");
    private readonly DateTimeOffset _now = DateTimeOffset.UtcNow;
    private string PathOf => Path.Combine(_root, "repo", _session + ".jsonl");
    public ApprovalStoreFollowupTests() => Directory.CreateDirectory(Path.GetDirectoryName(PathOf)!);
    private string Line(string text) => JsonSerializer.Serialize(new { type = "user", uuid = Guid.NewGuid(), sessionId = _session,
        timestamp = _now.AddMinutes(-1), entrypoint = "cli", promptSource = "typed", message = new { role = "user", content = text } }) + "\n";

    [Fact]
    public void TruncationCannotChangeTheApprovedRowNumber()
    {
        const string wanted = "IAN-APPROVED-BUDGET 2248";
        var text = new string('x', 4000 - wanted.Length - 1) + "\n" + wanted + "0";
        File.WriteAllText(PathOf, Line(text));
        using var db = BrainDb.OpenRolledBack();
        Assert.Null(BudgetApproval.Find(2248, "IAN-APPROVED-BUDGET", _session, null, _root, _now, db, _root));
    }

    [Fact]
    public void ACompleteTokenEndingAtCharacter4000CanStillLift()
    {
        const string wanted = "IAN-APPROVED-BUDGET 2248";
        File.WriteAllText(PathOf, Line(new string('x', 4000 - wanted.Length - 1) + "\n" + wanted + "\nmore"));
        using var db = BrainDb.OpenRolledBack();
        Assert.NotNull(BudgetApproval.Find(2248, "IAN-APPROVED-BUDGET", _session, null, _root, _now, db, _root));
    }

    [Fact]
    public void TokenBeyondTheTextCapIsRecordedButCannotGrant()
    {
        File.WriteAllText(PathOf, Line(new string('x', 4000) + "\nIAN-APPROVED-BUDGET 2248"));
        using var db = BrainDb.OpenRolledBack();
        Assert.Equal(1, ApprovalStore.Ingest(_session, PathOf, _now, _root, db));
        Assert.Null(ApprovalStore.Find("IAN-APPROVED-BUDGET 2248", _now.AddHours(-12), _session, db, _now));
    }

    [Theory]
    [InlineData("> IAN-APPROVED-SKIP-SAMPLE 31218")]
    [InlineData("\"IAN-APPROVED-SKIP-SAMPLE 31218\"")]
    [InlineData("```\nIAN-APPROVED-SKIP-SAMPLE 31218\n```")]
    [InlineData("~~~\nIAN-APPROVED-SKIP-SAMPLE 31218\n~~~")]
    public void DatabaseTextStillExcludesQuotedAndFencedTokens(string text)
    {
        using var db = BrainDb.OpenRolledBack();
        BrainStore.Insert(new("Framework", "gate", null, null, "prompt " + _session + ":" + Guid.NewGuid(), "ian-typed",
            JsonSerializer.Serialize(new { at = _now.AddMinutes(-1), text }), "kor approval", _session), db);
        Assert.Null(ApprovalStore.Find("IAN-APPROVED-SKIP-SAMPLE", _now.AddHours(-12), _session, db, _now, projectsDir: _root));
    }

    [Fact]
    public void RolledBackScanNeverHidesThePromptFromANewTransaction()
    {
        File.WriteAllText(PathOf, Line("IAN-APPROVED-COORDINATOR-WORK"));
        using (var db = BrainDb.OpenRolledBack())
        {
            Assert.Equal(0, ApprovalStore.Ingest(_session + "-other", PathOf, _now, _root, db));
            Assert.Equal(1, ApprovalStore.Ingest(_session, PathOf, _now, _root, db));
            Assert.Equal(0, ApprovalStore.Ingest(_session, PathOf, _now, _root, db));
        }
        using var again = BrainDb.OpenRolledBack();
        Assert.Equal(1, ApprovalStore.Ingest(_session, PathOf, _now, _root, again));
    }

    [Fact]
    public void PartialUtf8AndLateNewlinePreservePhysicalLineNumbers()
    {
        File.WriteAllText(PathOf, "{}\n");
        var bytes = Encoding.UTF8.GetBytes(Line("IAN-APPROVED-BUDGET 2248\ncafé").Replace("\\u00E9", "é", StringComparison.Ordinal));
        var cut = Array.IndexOf(bytes, (byte)0xc3) + 1;
        Assert.True(cut > 0);
        using var db = BrainDb.OpenRolledBack();
        using (var stream = File.Open(PathOf, FileMode.Append)) stream.Write(bytes, 0, cut);
        Assert.Equal(0, ApprovalStore.Ingest(_session, PathOf, _now, _root, db));
        using (var stream = File.Open(PathOf, FileMode.Append)) stream.Write(bytes, cut, bytes.Length - cut - 1);
        Assert.Equal(1, ApprovalStore.Ingest(_session, PathOf, _now, _root, db));
        File.AppendAllText(PathOf, "\n" + Line("IAN-APPROVED-COORDINATOR-WORK"));
        Assert.Equal(1, ApprovalStore.Ingest(_session, PathOf, _now, _root, db));
        var found = ApprovalStore.Find("^IAN-APPROVED-COORDINATOR-WORK$", _now.AddHours(-12), _session, db, _now)!;
        using var detail = JsonDocument.Parse(BrainStore.EventById(found.Id, db)!.Detail!);
        Assert.Equal(3, detail.RootElement.GetProperty("line").GetInt32());
    }

    [Fact]
    public void PersistentCheckpointReadsAppendedLinesAndInvalidatesTheOldRecorderCache()
    {
        File.WriteAllText(PathOf, "{}\n");
        File.WriteAllText(Path.Combine(_root, "kor-role-" + _session + ".json"), JsonSerializer.Serialize(new
        {
            ReadAtUtc = _now, ApprovalScan = new { Transcript = PathOf, Length = 3, LastWriteUtc = File.GetLastWriteTimeUtc(PathOf), RecorderHash = "obsolete" }
        }));
        Assert.Equal(0, ApprovalStore.Ingest(_session, PathOf, _now, _root)); // no token: no SQL write
        Assert.Equal(1, CheckCache.LoadRole(_root, _session)!.ApprovalScan!.Line);
        File.AppendAllText(PathOf, "{}\n");
        Assert.Equal(0, ApprovalStore.Ingest(_session, PathOf, _now, _root));
        var scan = CheckCache.LoadRole(_root, _session)!.ApprovalScan!;
        Assert.Equal(2, scan.Line);
        Assert.Equal(new FileInfo(PathOf).Length, scan.Length);
        Assert.DoesNotContain("RecorderHash", File.ReadAllText(Path.Combine(_root, "kor-role-" + _session + ".json")));
        File.AppendAllText(PathOf, "{}\n{\"type\":");
        Assert.Equal(0, ApprovalStore.Ingest(_session, PathOf, _now, _root));
        Assert.Equal(9, CheckCache.LoadRole(_root, _session)!.ApprovalScan!.Length);
        Assert.Equal(3, CheckCache.LoadRole(_root, _session)!.ApprovalScan!.Line);
        File.AppendAllText(PathOf, "\"user\"}\n");
        Assert.Equal(0, ApprovalStore.Ingest(_session, PathOf, _now, _root));
        Assert.Equal(4, CheckCache.LoadRole(_root, _session)!.ApprovalScan!.Line);
    }

    [Fact]
    public void CliIngestsCallingSessionBeforeAnAnySessionFind()
    {
        var previous = Environment.GetEnvironmentVariable("CLAUDE_CODE_SESSION_ID");
        try
        {
            Environment.SetEnvironmentVariable("CLAUDE_CODE_SESSION_ID", _session);
            File.WriteAllText(PathOf, Line("IAN-APPROVED-SKIP-SAMPLE 31218 " + _session));
            using var db = BrainDb.OpenRolledBack();
            var output = new StringWriter(); var error = new StringWriter();
            var code = Program.Run(["approval", "find", "--pattern", "^IAN-APPROVED-SKIP-SAMPLE 31218 " + _session + "$",
                "--since-hours", "12", "--projects-dir", _root, "--cache-dir", _root], () => null, output, error, Path.Combine(_root, "errors.log"), db);
            Assert.True(code == 0, error.ToString());
            Assert.StartsWith("brain.Event #", output.ToString());
            Assert.Single(output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries));
        }
        finally { Environment.SetEnvironmentVariable("CLAUDE_CODE_SESSION_ID", previous); }
    }

    [Fact]
    public void BothConsumersDenyAndReportADatabaseFailureAfterSuccessfulIngestion()
    {
        File.WriteAllText(PathOf, Line("IAN-APPROVED-COORDINATOR-WORK\nIAN-APPROVED-BUDGET 2248"));
        using var db = BrainDb.OpenRolledBack();
        Assert.Equal(1, ApprovalStore.Ingest(_session, PathOf, _now, _root, db));
        db.Cn.Close();
        var errors = new List<Exception>();
        Assert.Null(CoordinatorApproval.Find(_session, null, PathOf, _now, db, _root, errors.Add));
        Assert.Null(BudgetApproval.Find(2248, "IAN-APPROVED-BUDGET", _session, null, _root, _now, db, _root, errors.Add));
        Assert.Equal(2, errors.Count);
        Assert.All(errors, e => Assert.Contains("database", e.Message));
    }

    public void Dispose()
    {
        using var db = BrainDb.OpenRead(KorStandardsConnection.Login.Brain, true);
        using var query = db.Command("SELECT COUNT(*) FROM brain.Event WHERE Session=@s");
        query.Parameters.AddWithValue("@s", _session);
        Assert.Equal(0, Convert.ToInt32(query.ExecuteScalar()));
        Directory.Delete(_root, true);
    }
}
