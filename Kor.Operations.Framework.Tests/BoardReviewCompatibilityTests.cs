using System.Text;
using System.Text.Json;
using Xunit;
using Xunit.Abstractions;

namespace Kor.Operations.Framework.Tests;

// Differential against the installed Python guard, not a second copy of its expected result.
// Covers text hashes, store selection and verdicts; does not prove the reviewer is competent.
[Collection(LiveDb.Name)]
public sealed class BoardReviewCompatibilityTests
{
    private readonly ITestOutputHelper _log;
    public BoardReviewCompatibilityTests(ITestOutputHelper log) => _log = log;

    [Theory]
    [InlineData("one\ttwo\tthree")]
    [InlineData(" one\r\ntwo\nthree\r ")]
    [InlineData("café\u00a0東京\u2003😀")]
    [InlineData("one\u001ftwo\u001cthree\u001dend\u001e")]
    [InlineData("Owner: Framework\nWhat: Test flags\nDoneWhen: Read back\nBudget: one test\nState: open\nRecordedBy: test session 12345678")]
    public void TextShaEqualsPython(string text)
    {
        var python = BoardTestSupport.PythonSha(text);
        Assert.Equal(python, BoardTestSupport.Call("TextSha", text));
        _log.WriteLine(python);
    }

    [Fact]
    public void EntirePythonWhitespaceSetEqualsPort()
    {
        var text = string.Concat(Enumerable.Range(0, 0x10000).Where(n => char.IsWhiteSpace((char)n) || n is >= 0x1c and <= 0x1f)
            .Select(n => "a" + (char)n + "b"));
        Assert.Equal(BoardTestSupport.PythonSha(text), BoardTestSupport.Call("TextSha", text));
    }

    [Fact]
    public void DefaultStoreEqualsPythonOnThisMachine()
    {
        var old = Environment.GetEnvironmentVariable("PLAN_REVIEW_DIR");
        Environment.SetEnvironmentVariable("PLAN_REVIEW_DIR", null);
        try
        {
            var python = BoardTestSupport.Python("import runpy; g=runpy.run_path(" + JsonSerializer.Serialize(BoardTestSupport.Guard) + "); print(g['store_dir']())");
            var actual = BoardTestSupport.Call("StoreDirectory");
            Assert.Equal(python, actual);
            _log.WriteLine("Python and C#: " + actual);
        }
        finally { Environment.SetEnvironmentVariable("PLAN_REVIEW_DIR", old); }
    }

    [Theory]
    [InlineData("TMPDIR")]
    [InlineData("TEMP")]
    [InlineData("TMP")]
    public void TempCandidatesUsePythonPriorityAndSkipUnusableFolders(string winner)
    {
        var root = Path.Combine(BudgetStopTests.Repo(), "obj", "board-temp", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var names = new[] { "PLAN_REVIEW_DIR", "TMPDIR", "TEMP", "TMP" };
        var old = names.ToDictionary(n => n, Environment.GetEnvironmentVariable);
        try
        {
            Environment.SetEnvironmentVariable("PLAN_REVIEW_DIR", null);
            foreach (var name in names.Skip(1))
            {
                var dir = Path.Combine(root, name);
                if (Array.IndexOf(names, name) >= Array.IndexOf(names, winner)) Directory.CreateDirectory(dir);
                Environment.SetEnvironmentVariable(name, dir);
            }
            var python = BoardTestSupport.Python("import runpy; g=runpy.run_path(" + JsonSerializer.Serialize(BoardTestSupport.Guard) + "); print(g['store_dir']())");
            Assert.Equal(Path.Combine(root, winner, "claude-plan-reviews"), python);
            Assert.Equal(python, BoardTestSupport.Call("StoreDirectory"));
        }
        finally
        {
            foreach (var pair in old) Environment.SetEnvironmentVariable(pair.Key, pair.Value);
            Directory.Delete(root, recursive: true);
        }
    }

    [Theory]
    [InlineData("VERDICT: GO", "GO")]
    [InlineData("**VERDICT: GO.** - notes\r\n", "GO")]
    [InlineData("VERDICT: GO\nVERDICT: CHANGE — fix", "CHANGE")]
    [InlineData("VERDICT: CHANGE\n\tverdict: go.\t", "GO")]
    [InlineData("example VERDICT: GO", "")]
    [InlineData("VERDICT: GO extra prose", "")]
    [InlineData("\ufeffVERDICT: GO", "")]
    [InlineData("VERDİCT: GO", "GO")]
    [InlineData("VERDıCT: GO", "GO")]
    public void LastStandaloneVerdictMatchesPythonIncludingBom(string review, string expected)
    {
        var root = Path.Combine(BudgetStopTests.Repo(), "obj", "board-review", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var old = Environment.GetEnvironmentVariable("PLAN_REVIEW_DIR");
        Environment.SetEnvironmentVariable("PLAN_REVIEW_DIR", root);
        try
        {
            const string text = "some plan";
            var sha = BoardTestSupport.PythonSha(text);
            File.WriteAllText(Path.Combine(root, sha + ".txt"), review, new UTF8Encoding(false));
            var python = BoardTestSupport.Python("import runpy; g=runpy.run_path(" + JsonSerializer.Serialize(BoardTestSupport.Guard) + "); print(g['stored_verdict']('some plan') or '')");
            Assert.Equal(expected, python);
            Assert.Equal(python, BoardTestSupport.Call("StoredVerdict", text));
        }
        finally
        {
            Environment.SetEnvironmentVariable("PLAN_REVIEW_DIR", old);
            Directory.Delete(root, recursive: true);
        }
    }
}
