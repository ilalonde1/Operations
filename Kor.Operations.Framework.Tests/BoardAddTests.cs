using System.Data;
using System.Diagnostics;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Kor.Operations.Framework.Cli;
using Xunit;
using Xunit.Abstractions;

namespace Kor.Operations.Framework.Tests;

// Checks the CLI's review boundary, parsing, validation and SQL read-back as Board, always rolled back.
// Does not judge a plan or exercise production commits. A reviewer approving a bad plan is still missed.
[Collection(LiveDb.Name)]
public sealed class BoardAddTests : IDisposable
{
    /// <summary>The checkout these tests run from.</summary>
    internal static string Repo()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Path.Exists(Path.Combine(dir.FullName, ".git"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("not in checkout");
    }

    private readonly string _root = Path.Combine(BoardAddTests.Repo(), "obj", "board-add", Guid.NewGuid().ToString("N"));
    private readonly string? _oldReview = Environment.GetEnvironmentVariable("PLAN_REVIEW_DIR");
    private readonly ITestOutputHelper _log;
    private string ReviewDir => Path.Combine(_root, "reviews");
    private readonly string _marker = "board-add-test-" + Guid.NewGuid().ToString("N");

    public BoardAddTests(ITestOutputHelper log)
    {
        _log = log;
        Directory.CreateDirectory(ReviewDir);
        Environment.SetEnvironmentVariable("PLAN_REVIEW_DIR", ReviewDir);
    }

    private Dictionary<string, string> Fields() => new()
    {
        ["Owner"] = "Framework test", ["What"] = _marker, ["DoneWhen"] = "read back equal; rolled back",
        ["Budget"] = "one rolled-back test; local files and Board login", ["State"] = "open",
        ["BlockedOn"] = "test dependency", ["Evidence"] = "test evidence", ["RecordedBy"] = "board-add test"
    };

    private static readonly Dictionary<string, string> Flags = new()
    {
        ["Owner"] = "--owner", ["What"] = "--what", ["DoneWhen"] = "--done-when", ["Budget"] = "--budget",
        ["State"] = "--state", ["BlockedOn"] = "--blocked-on", ["Evidence"] = "--evidence", ["RecordedBy"] = "--recorded-by"
    };
    private static string[] Args(Dictionary<string, string> fields) =>
        new[] { "board", "add" }.Concat(fields.SelectMany(p => new[] { Flags[p.Key], p.Value })).ToArray();
    private static string Canonical(Dictionary<string, string> fields) => string.Join("\n", fields.Select(p => p.Key + ": " + p.Value));
    private string FileText(string text, bool bom = false)
    {
        var path = Path.Combine(_root, Guid.NewGuid().ToString("N") + ".txt");
        File.WriteAllText(path, text, new UTF8Encoding(bom));
        return path;
    }
    private string Review(string text, string verdict = "VERDICT: GO")
    {
        var path = Path.Combine(ReviewDir, BoardTestSupport.Call("TextSha", text) + ".txt");
        File.WriteAllText(path, verdict, new UTF8Encoding(false));
        return path;
    }
    private (int Code, string Text) Run(BrainDb db, params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var code = Program.Run(args, () => null, output, error, Path.Combine(_root, "hook-errors.txt"), board: db);
        if (code == 2) Assert.Contains("kor board add:", output.ToString() + error);
        return (code, output.ToString() + error);
    }
    private int Count(BrainDb db)
    {
        using var c = db.Command("SELECT COUNT(*) FROM oversight.Commitment WHERE What LIKE @what");
        c.Parameters.Add("@what", SqlDbType.NVarChar, -1).Value = _marker + "%";
        return (int)c.ExecuteScalar()!;
    }
    private void AssertRow(BrainDb db, string printed, Dictionary<string, string> fields)
    {
        var match = Regex.Match(printed, @"board row (\d+) added \(Owner: (.*?)\) \[(.*?)\]");
        Assert.True(match.Success, printed);
        Assert.Equal(fields["Owner"], match.Groups[2].Value);
        Assert.Equal(fields.GetValueOrDefault("State", "open"), match.Groups[3].Value);
        using var c = db.Command("SELECT Owner, What, DoneWhen, Budget, State, BlockedOn, Evidence, RecordedBy, " +
            "RecordedAtUtc, DueLocal, DueUtc, UpdatedAtUtc, ClosedAtUtc FROM oversight.Commitment WHERE Id=@id");
        c.Parameters.Add("@id", SqlDbType.Int).Value = int.Parse(match.Groups[1].Value);
        using var r = c.ExecuteReader();
        Assert.True(r.Read());
        foreach (var key in Flags.Keys)
        {
            var value = r[key];
            if (fields.TryGetValue(key, out var expected)) Assert.Equal(expected, value);
            else if (key == "State") Assert.Equal("open", value);
            else if (key == "RecordedBy") Assert.Contains(" session ", Assert.IsType<string>(value));
            else Assert.Equal(DBNull.Value, value);
        }
        Assert.IsType<DateTimeOffset>(r["RecordedAtUtc"]);
        foreach (var key in new[] { "DueLocal", "DueUtc", "UpdatedAtUtc", "ClosedAtUtc" }) Assert.Equal(DBNull.Value, r[key]);
        Assert.False(r.Read());
    }

    [Fact]
    public void FlagsWithGoInsertOnceAndReadBackEveryField()
    {
        using var db = BrainDb.OpenRolledBack(KorStandardsConnection.Login.Board);
        var fields = Fields();
        Review(Canonical(fields));
        var result = Run(db, Args(fields));
        Assert.Equal(0, result.Code);
        Assert.Equal(1, Count(db));
        AssertRow(db, result.Text, fields);
        _log.WriteLine(result.Text);
    }

    [Fact]
    public void FileMultilineWhatHashesOriginalTextIncludingUnknownWordColon()
    {
        using var db = BrainDb.OpenRolledBack(KorStandardsConnection.Login.Board);
        var fields = Fields();
        fields["What"] += "\nDetails: café / exact continuation\n  indented text";
        var text = Canonical(fields) + "\n";
        Review(text);
        var result = Run(db, "board", "add", "--file", FileText(text));
        Assert.Equal(0, result.Code);
        AssertRow(db, result.Text, fields);
    }

    [Fact]
    public void NoReviewExportsCanonicalFlagsThenFileRoundTripsWithSameSha()
    {
        using var db = BrainDb.OpenRolledBack(KorStandardsConnection.Login.Board);
        var fields = Fields();
        fields["What"] += "\nDetails: round trip";
        var first = Run(db, Args(fields));
        Assert.Equal(3, first.Code);
        Assert.Equal(0, Count(db));
        var match = Regex.Match(first.Text, "kor board add --file \"([^\"]+)\"");
        Assert.True(match.Success, first.Text);
        var path = match.Groups[1].Value;
        try
        {
            var text = File.ReadAllText(path);
            Assert.Equal(Canonical(fields), text);
            var sha = BoardTestSupport.Call("TextSha", text);
            Assert.Contains("kor-board-add-" + sha[..12], path);
            Assert.Equal(sha, BoardTestSupport.Call("TextSha", text));
            Assert.Contains("kor plan-review review \"", first.Text);
            Review(text);
            var second = Run(db, "board", "add", "--file", path);
            Assert.Equal(0, second.Code);
            AssertRow(db, second.Text, fields);
            _log.WriteLine("Unreviewed flags (exit 3):\n" + first.Text);
            _log.WriteLine("Reviewed file (exit 0, transaction rolled back):\n" + second.Text);
        }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData("VERDICT: CHANGE - fix it")]
    [InlineData("VERDICT: GO\nnotes\nVERDICT: CHANGE - later wins")]
    [InlineData("prose says VERDICT: GO but is not a verdict")]
    public void NonGoRefusesAndNamesReviewFile(string verdict)
    {
        using var db = BrainDb.OpenRolledBack(KorStandardsConnection.Login.Board);
        var fields = Fields();
        var path = Review(Canonical(fields), verdict);
        var result = Run(db, Args(fields));
        Assert.Equal(3, result.Code);
        Assert.Contains(path, result.Text);
        Assert.Equal(0, Count(db));
    }

    [Fact]
    public void ExactColumnLimitsAndTrailingValueNewlineSurviveFileRoundTrip()
    {
        using var db = BrainDb.OpenRolledBack(KorStandardsConnection.Login.Board);
        var fields = Fields();
        fields["Owner"] = new string('o', 60);
        fields["RecordedBy"] = new string('r', 99) + "\n";
        fields["BlockedOn"] = new string('b', 400);
        fields["Budget"] = new string('b', 400);
        fields["What"] += new string('w', 600);
        fields["DoneWhen"] = new string('d', 600);
        fields["Evidence"] = new string('e', 600);
        var first = Run(db, Args(fields));
        Assert.Equal(3, first.Code);
        var path = Regex.Match(first.Text, "kor board add --file \"([^\"]+)\"").Groups[1].Value;
        try
        {
            Review(File.ReadAllText(path));
            var added = Run(db, "board", "add", "--file", path);
            Assert.Equal(0, added.Code);
            AssertRow(db, added.Text, fields);
            Assert.EndsWith(fields["What"][..120] + Environment.NewLine, added.Text);
        }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData("Owner")]
    [InlineData("What")]
    [InlineData("DoneWhen")]
    [InlineData("Budget")]
    public void MissingRequiredFieldNamesItAndWritesNothing(string key)
    {
        using var db = BrainDb.OpenRolledBack(KorStandardsConnection.Login.Board);
        var fields = Fields();
        fields.Remove(key);
        var result = Run(db, Args(fields));
        Assert.Equal(2, result.Code);
        Assert.Contains(key, result.Text);
        Assert.Equal(0, Count(db));
    }

    [Theory]
    [InlineData("Owner", 60)]
    [InlineData("RecordedBy", 100)]
    [InlineData("BlockedOn", 400)]
    [InlineData("Budget", 400)]
    public void ColumnLimitRefusesBeforeReviewOrSizedParameterTruncation(string key, int limit)
    {
        using var db = BrainDb.OpenRolledBack(KorStandardsConnection.Login.Board);
        var fields = Fields();
        fields[key] = new string('x', limit + 1);
        Review(Canonical(fields));
        var result = Run(db, Args(fields));
        Assert.Equal(2, result.Code);
        Assert.Contains(key, result.Text);
        Assert.Equal(0, Count(db));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BlockedRequiresBlockedOn(bool supplied)
    {
        using var db = BrainDb.OpenRolledBack(KorStandardsConnection.Login.Board);
        var fields = Fields();
        fields["State"] = "blocked";
        if (!supplied) fields.Remove("BlockedOn");
        Review(Canonical(fields));
        var result = Run(db, Args(fields));
        Assert.Equal(supplied ? 0 : 2, result.Code);
        Assert.Equal(supplied ? 1 : 0, Count(db));
        if (supplied) AssertRow(db, result.Text, fields);
        else Assert.Contains("BlockedOn", result.Text);
    }

    [Theory]
    [InlineData("duplicate", "line 9")]
    [InlineData("known-value-line", "line 3")]
    [InlineData("bom", "save without a BOM")]
    public void AmbiguousOrBomInputRefuses(string kind, string message)
    {
        using var db = BrainDb.OpenRolledBack(KorStandardsConnection.Login.Board);
        var fields = Fields();
        var text = Canonical(fields);
        if (kind == "duplicate") text += "\nOwner: different";
        if (kind == "known-value-line") text = text.Replace("\nDoneWhen:", "\n  State: this is part of What\nDoneWhen:");
        var result = Run(db, "board", "add", "--file", FileText(text, kind == "bom"));
        Assert.Equal(2, result.Code);
        Assert.Contains(message, result.Text);
        Assert.Equal(0, Count(db));
    }

    [Fact]
    public void FlagValueStartingKnownKeyCannotChangeFieldsOnFileReplay()
    {
        using var db = BrainDb.OpenRolledBack(KorStandardsConnection.Login.Board);
        var fields = Fields();
        fields["What"] += "\nState: blocked";
        var result = Run(db, Args(fields));
        Assert.Equal(2, result.Code);
        Assert.Contains("What", result.Text);
        Assert.Contains("line 2", result.Text);
        Assert.Equal(0, Count(db));
    }

    [Fact]
    public void ReviewedFileCannotBeOverriddenByUnreviewedFlags()
    {
        using var db = BrainDb.OpenRolledBack(KorStandardsConnection.Login.Board);
        var text = Canonical(Fields());
        Review(text);
        var result = Run(db, "board", "add", "--file", FileText(text), "--what", "unreviewed replacement");
        Assert.Equal(2, result.Code);
        Assert.Contains("--file", result.Text);
        Assert.Equal(0, Count(db));
    }

    [Fact]
    public void ClosedBoardConnectionReturnsOneEvenWithHookAndLeavesNoRow()
    {
        using var db = BrainDb.OpenRolledBack(KorStandardsConnection.Login.Board);
        var fields = Fields();
        Review(Canonical(fields));
        db.Cn.Close();
        var result = Run(db, Args(fields).Append("--hook").ToArray());
        Assert.Equal(1, result.Code);
        Assert.Contains("connection", result.Text, StringComparison.OrdinalIgnoreCase);
        using var verify = BrainDb.OpenRolledBack(KorStandardsConnection.Login.Board);
        Assert.Equal(0, Count(verify));
    }

    [Fact]
    public void DefaultStateAndRecordedByAreFrozenInExportedFlags()
    {
        using var db = BrainDb.OpenRolledBack(KorStandardsConnection.Login.Board);
        var fields = Fields();
        fields.Remove("State"); fields.Remove("RecordedBy"); fields.Remove("BlockedOn"); fields.Remove("Evidence");
        var oldSession = Environment.GetEnvironmentVariable("CLAUDE_CODE_SESSION_ID");
        Environment.SetEnvironmentVariable("CLAUDE_CODE_SESSION_ID", "12345678-remaining-session");
        try
        {
            var result = Run(db, Args(fields));
            Assert.Equal(3, result.Code);
            var path = Regex.Match(result.Text, "kor board add --file \"([^\"]+)\"").Groups[1].Value;
            var text = File.ReadAllText(path);
            Assert.Contains("State: open", text);
            Assert.Contains(" session 12345678", text);
            Review(text);
            var added = Run(db, "board", "add", "--file", path);
            Assert.Equal(0, added.Code);
            AssertRow(db, added.Text, fields);
            File.Delete(path);
        }
        finally { Environment.SetEnvironmentVariable("CLAUDE_CODE_SESSION_ID", oldSession); }
    }

    [Fact]
    public void HelpIsSpecificToBoardAdd()
    {
        using var db = BrainDb.OpenRolledBack(KorStandardsConnection.Login.Board);
        var result = Run(db, "board", "add", "--help");
        Assert.Equal(0, result.Code);
        Assert.Contains("kor board add --owner", result.Text);
        Assert.Contains("--done-when", result.Text);
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("PLAN_REVIEW_DIR", _oldReview);
        Directory.Delete(_root, recursive: true);
    }
}

internal static class BoardTestSupport
{
    internal static string Python(string code, string input = "", Action<ProcessStartInfo>? setup = null)
    {
        var psi = new ProcessStartInfo("python") { RedirectStandardInput = true, RedirectStandardOutput = true,
            RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        psi.ArgumentList.Add("-I"); psi.ArgumentList.Add("-X"); psi.ArgumentList.Add("utf8");
        psi.ArgumentList.Add("-c"); psi.ArgumentList.Add(code);
        psi.Environment["PYTHONIOENCODING"] = "utf-8";
        psi.StandardInputEncoding = new UTF8Encoding(false);
        psi.StandardOutputEncoding = Encoding.UTF8;
        setup?.Invoke(psi);
        using var p = Process.Start(psi)!;
        var output = p.StandardOutput.ReadToEndAsync();
        var error = p.StandardError.ReadToEndAsync();
        p.StandardInput.Write(input); p.StandardInput.Close();
        if (!p.WaitForExit(30000)) { p.Kill(entireProcessTree: true); throw new TimeoutException("Python oracle timed out"); }
        Assert.True(p.ExitCode == 0, error.GetAwaiter().GetResult());
        return output.GetAwaiter().GetResult().TrimEnd('\r', '\n');
    }
    internal static string Call(string method, params object[] args)
    {
        var type = typeof(BrainDb).Assembly.GetType("Kor.Operations.Framework.Board.BoardReview");
        Assert.True(type is not null, "Missing BoardReview contract (cases-first red)");
        var member = type!.GetMethod(method, BindingFlags.Static | BindingFlags.Public);
        Assert.NotNull(member);
        return (string)member.Invoke(null, args)!;
    }
}
