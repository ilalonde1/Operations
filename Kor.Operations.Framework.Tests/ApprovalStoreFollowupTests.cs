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

    // These measure actual work and stored physical lines, not wall-clock thresholds. They do not cover
    // simultaneous writers or escaped token letters; a transcript encoding IAN-APPROVED- as Unicode escapes
    // would evade the byte pre-check (Claude's literal-token encoding is the documented assumption).
    [Fact]
    public void NoTokenAppendReadsOnlyTheTailWithoutJsonParsingOrDatabaseCalls()
    {
        File.WriteAllText(PathOf, string.Concat(Enumerable.Repeat("{}\n", 10000)));
        Assert.Equal(0, ApprovalStore.Ingest(_session, PathOf, _now, _root));
        var old = CheckCache.LoadRole(_root, _session)!.ApprovalScan!;
        const string block = "\r\n{not json}\r{}\n";
        File.AppendAllText(PathOf, block);
        var work = new ApprovalStore.ScanWork();
        Assert.Equal(0, ApprovalStore.Ingest(_session, PathOf, _now, _root, null, work));
        Assert.Equal(Encoding.UTF8.GetByteCount(block), work.BytesRead);
        Assert.Equal(0, work.ParsedLines);
        Assert.Equal(0, work.DatabaseCalls);
        var scan = CheckCache.LoadRole(_root, _session)!.ApprovalScan!;
        Assert.Equal(old.Length + work.BytesRead, scan.Length);
        Assert.Equal(old.Line + 3, scan.Line);
        Assert.NotEqual(old.TailHash, scan.TailHash);
        var unchanged = new ApprovalStore.ScanWork();
        Assert.Equal(0, ApprovalStore.Ingest(_session, PathOf, _now, _root, null, unchanged));
        Assert.Equal(0, unchanged.BytesRead);
        Assert.Equal(0, unchanged.ParsedLines);
        Assert.Equal(0, unchanged.DatabaseCalls);
    }

    [Fact]
    public void NoTokenAppendWorksWithAClosedDatabase()
    {
        File.WriteAllText(PathOf, "{}\n");
        using var db = BrainDb.OpenRolledBack();
        Assert.Equal(0, ApprovalStore.Ingest(_session, PathOf, _now, _root, db));
        db.Cn.Close();
        File.AppendAllText(PathOf, Line("ordinary typed prompt"));
        Assert.Equal(0, ApprovalStore.Ingest(_session, PathOf, _now, _root, db));
        File.AppendAllText(PathOf, Line("IAN-APPROVED-BUDGET 2248"));
        Assert.ThrowsAny<Exception>(() => ApprovalStore.Ingest(_session, PathOf, _now, _root, db));
    }

    [Fact]
    public void ReadHookRecordsItsTypedTokenBeforeTheNoCommandCaptureReturn()
    {
        File.WriteAllText(PathOf, Line("IAN-APPROVED-COORDINATOR-WORK"));
        var payload = JsonSerializer.Serialize(new { tool_name = "Read", tool_input = new { file_path = "README.md" },
            hook_event_name = "PostToolUse", session_id = _session, transcript_path = PathOf, cwd = _root });
        using var db = BrainDb.OpenRolledBack();
        var output = new StringWriter(); var error = new StringWriter();
        Assert.Equal(0, Program.Run(["capture-tool", "--hook", "--cache-dir", _root], () => payload, output, error,
            Path.Combine(_root, "errors.log"), db));
        var row = Assert.Single(BrainStore.Last("Framework", 1000, null, db), e => e.Session == _session);
        Assert.Equal("ian-typed", row.Outcome);
        Assert.Equal("gate", row.Kind);
        Assert.Empty(output.ToString());
        Assert.Empty(error.ToString());
    }

    [Theory]
    [InlineData("\n", 1)]
    [InlineData("\r\n", 6)]
    [InlineData("\r", 11)]
    public void FindRecordsASplitTokenAfterSkippedBlocksWithTheFullScanLineNumber(string newline, int split)
    {
        const string token = "IAN-APPROVED-COORDINATOR-WORK";
        File.WriteAllText(PathOf, "{}" + newline);
        int incrementalLine;
        using (var db = BrainDb.OpenRolledBack())
        {
            Assert.Equal(0, ApprovalStore.Ingest(_session, PathOf, _now, _root, db));
            // CR/LF boundary inside the raw 4096-byte buffer, blank and malformed complete lines included.
            File.AppendAllText(PathOf, new string(' ', 4095) + newline + "{bad}" + newline + "{}" + newline);
            var work = new ApprovalStore.ScanWork();
            Assert.Equal(0, ApprovalStore.Ingest(_session, PathOf, _now, _root, db, work));
            Assert.Equal(0, work.ParsedLines);
            Assert.Equal(0, work.DatabaseCalls);
            var prompt = Line(token);
            var padding = new string(' ', 4096 - split - prompt.IndexOf(token, StringComparison.Ordinal));
            File.AppendAllText(PathOf, padding + prompt);
            // The reader must ingest the token (split across byte-search chunks) before deciding from the DB.
            var found = ApprovalStore.Find("^" + token + "$", _now.AddHours(-12), _session, db, _now,
                callingSession: _session, transcript: PathOf, cacheDir: _root)!;
            Assert.NotNull(found);
            using var detail = JsonDocument.Parse(BrainStore.EventById(found.Id, db)!.Detail!);
            incrementalLine = detail.RootElement.GetProperty("line").GetInt32();
            Assert.Equal(5, incrementalLine);
            Assert.Equal(0, ApprovalStore.Ingest(_session, PathOf, _now, _root, db));
        }
        using var full = BrainDb.OpenRolledBack();
        var rescanned = ApprovalStore.Find("^" + token + "$", _now.AddHours(-12), _session, full, _now,
            callingSession: _session, transcript: PathOf, cacheDir: _root)!;
        using var fullDetail = JsonDocument.Parse(BrainStore.EventById(rescanned.Id, full)!.Detail!);
        Assert.Equal(incrementalLine, fullDetail.RootElement.GetProperty("line").GetInt32());
    }

    [Fact]
    public void TokenFreePartialLineIsRetriedWhenTheRestOfItsTokenArrives()
    {
        const string token = "IAN-APPROVED-COORDINATOR-WORK";
        File.WriteAllText(PathOf, "{}\n");
        var prompt = Line(token);
        var cut = prompt.IndexOf(token, StringComparison.Ordinal) + 5;
        File.AppendAllText(PathOf, prompt[..cut]);
        Assert.Equal(0, ApprovalStore.Ingest(_session, PathOf, _now, _root));
        var scan = CheckCache.LoadRole(_root, _session)!.ApprovalScan!;
        Assert.Equal(3, scan.Length);
        Assert.Equal(1, scan.Line);
        using var db = BrainDb.OpenRolledBack();
        Assert.Equal(0, ApprovalStore.Ingest(_session, PathOf, _now, _root, db));
        File.AppendAllText(PathOf, prompt[cut..^1]); // valid JSON, still waiting for its newline
        var work = new ApprovalStore.ScanWork();
        Assert.Equal(1, ApprovalStore.Ingest(_session, PathOf, _now, _root, db, work));
        Assert.Equal(1, work.ParsedLines);
        Assert.Equal(1, work.DatabaseCalls);
        File.AppendAllText(PathOf, "\n" + Line("IAN-APPROVED-BUDGET 2248"));
        var found = ApprovalStore.Find("^IAN-APPROVED-BUDGET 2248$", _now.AddHours(-12), _session, db, _now,
            callingSession: _session, transcript: PathOf, cacheDir: _root)!;
        using var detail = JsonDocument.Parse(BrainStore.EventById(found.Id, db)!.Detail!);
        Assert.Equal(3, detail.RootElement.GetProperty("line").GetInt32());
    }

    [Fact]
    public void UpdatingOnlyTheCheckpointPreservesRoleAndApprovalLogState()
    {
        var role = new CheckCache.RoleSnapshot(_now, null, new SessionRoles.Role("worker", "explicit"), _root,
            _now.AddSeconds(30), LoggedApproval: _now.AddMinutes(-1));
        CheckCache.SaveRole(_root, _session, role);
        File.WriteAllText(PathOf, "{}\n");
        Assert.Equal(0, ApprovalStore.Ingest(_session, PathOf, _now, _root));
        var saved = CheckCache.LoadRole(_root, _session)!;
        Assert.Equal(role, saved with { ApprovalScan = null });
        Assert.Equal(saved.ApprovalScan, CheckCache.LoadApprovalScan(_root, _session));
    }

    [Fact]
    public void SessionValidationRetainsTheExactAsciiAndLengthPolicy()
    {
        var previous = new System.Text.RegularExpressions.Regex(@"\A[A-Za-z0-9_-]{1,64}\z",
            System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        Assert.False(SessionRoles.ValidSession(null));
        foreach (var length in new[] { 0, 1, 63, 64, 65 })
            Assert.Equal(previous.IsMatch(new string('a', length)), SessionRoles.ValidSession(new string('a', length)));
        for (var c = 0; c <= char.MaxValue; c++)
        {
            var session = "a" + (char)c + "0";
            Assert.Equal(previous.IsMatch(session), SessionRoles.ValidSession(session));
        }
    }

    [Fact]
    public void Sha256CheckpointReusesTheTailWithoutAFullScan()
    {
        var prefix = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("{}\n", 1000)));
        File.WriteAllBytes(PathOf, prefix);
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(prefix.AsSpan(prefix.Length - 256)));
        var old = new ApprovalStore.Scan(Path.GetFullPath(PathOf), prefix.Length, File.GetLastWriteTimeUtc(PathOf), 1000, hash);
        CheckCache.SaveRole(_root, _session, new(_now, null, null, null, ApprovalScan: old));
        File.AppendAllText(PathOf, "{}\n");
        var work = new ApprovalStore.ScanWork();
        Assert.Equal(0, ApprovalStore.Ingest(_session, PathOf, _now, _root, null, work));
        Assert.Equal(3, work.BytesRead);
        var scan = CheckCache.LoadRole(_root, _session)!.ApprovalScan!;
        Assert.Equal(1001, scan.Line);
        Assert.Equal(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(PathOf)[^256..])), scan.TailHash);
    }

    [Fact]
    public void CheckpointHashMatchesManagedSha256ForEmptyShortAndLongTails()
    {
        foreach (var length in new[] { 0, 1, 255, 256, 257, 4096 })
        {
            var bytes = Enumerable.Range(0, length).Select(i => (byte)('0' + i % 8)).ToArray();
            if (length > 0) bytes[^1] = (byte)'\n';
            File.WriteAllBytes(PathOf, bytes);
            Assert.Equal(0, ApprovalStore.Ingest(_session, PathOf, _now, _root));
            var scan = CheckCache.LoadRole(_root, _session)!.ApprovalScan!;
            Assert.Equal(length, scan.Length);
            var expected = System.Security.Cryptography.SHA256.HashData(bytes.AsSpan(Math.Max(0, length - 256)));
            Assert.Equal(Convert.ToHexString(expected), scan.TailHash);
        }
    }

    [Fact]
    public void DirectFileStampMatchesFrameworkLengthAndUtcTimestamp()
    {
        File.WriteAllText(PathOf, "{}\n");
        foreach (var at in new[] { _now.UtcDateTime, new DateTime(2020, 7, 1, 12, 30, 45, DateTimeKind.Utc) })
        {
            File.SetLastWriteTimeUtc(PathOf, at);
            var expected = new FileInfo(PathOf);
            var actual = ApprovalStore.ReadStamp(PathOf);
            Assert.Equal(expected.Length, actual.Length);
            Assert.Equal(expected.LastWriteTimeUtc, actual.LastWriteUtc);
            Assert.Equal(DateTimeKind.Utc, actual.LastWriteUtc.Kind);
        }
        Assert.Throws<FileNotFoundException>(() => ApprovalStore.ReadStamp(PathOf + ".missing"));
    }

    [Fact]
    public void CheckpointWritesPreserveEscapedJsonAndUnknownRoleFields()
    {
        var cachePath = Path.Combine(_root, "kor-role-" + _session + ".json");
        var role = new CheckCache.RoleSnapshot(_now, null, new SessionRoles.Role("worker", "quoted \"é\""), _root);
        var node = System.Text.Json.Nodes.JsonNode.Parse(JsonSerializer.Serialize(role))!;
        node["future\"field"] = "line\n\\résumé";
        File.WriteAllText(cachePath, node.ToJsonString());
        var scan = new ApprovalStore.Scan("C:\\résumé\\\"quoted\".jsonl", 12, _now.UtcDateTime, 3, "escaped\n\"hash");
        foreach (var next in new[] { scan, scan with { Length = 24, Line = 6 } })
        {
            CheckCache.SaveApprovalScan(_root, _session, next);
            Assert.Equal(next, CheckCache.LoadApprovalScan(_root, _session));
            Assert.Equal(role, CheckCache.LoadRole(_root, _session)! with { ApprovalScan = null });
            using var actual = JsonDocument.Parse(File.ReadAllText(cachePath));
            Assert.Equal("line\n\\résumé", actual.RootElement.GetProperty("future\"field").GetString());
        }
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
