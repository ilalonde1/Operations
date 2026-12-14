using System.Text;
using Xunit;
using Xunit.Abstractions;

namespace Kor.Operations.Framework.Tests;

// Until 14 Dec this was a live differential against Framework tools/plan_review_guard.py. IAN'S PLAN step 6 deletes that
// Python (kor plan-review is its port), so its answers are FROZEN here: every expected sha below is the value the Python's
// text_sha printed in the last differential run (14 Dec, Operations plan-review-port, 51 of 51 passing against the Python
// at Framework b908094); the store order and verdicts were already stated values. Covers text hashes, store selection and
// verdicts; does not prove the reviewer is competent. A change to the C# that alters a sha breaks every stored review.
[Collection(LiveDb.Name)]
public sealed class BoardReviewCompatibilityTests
{
    private readonly ITestOutputHelper _log;
    public BoardReviewCompatibilityTests(ITestOutputHelper log) => _log = log;

    [Theory]
    [InlineData("one\ttwo\tthree", "6899ee404683a14e8c2a03149860df25d67d34d9cd4dae7350cbe91e4b3976be")]
    [InlineData(" one\r\ntwo\nthree\r ", "6899ee404683a14e8c2a03149860df25d67d34d9cd4dae7350cbe91e4b3976be")]
    [InlineData("café\u00a0東京\u2003😀", "4c0a9e0657a22d7ab67bf4956a2399d6a9c2eecad3f1ff027f02b6c8cdc47f67")]
    [InlineData("one\u001ftwo\u001cthree\u001dend\u001e", "841b12fbfd9b18e23300ee4d17ec6331fbde45c10f62d179627d0a4776e07a97")]
    [InlineData("Owner: Framework\nWhat: Test flags\nDoneWhen: Read back\nBudget: one test\nState: open\nRecordedBy: test session 12345678", "fc4fea3889fdf54757ed8e5cda6a7abc46ab4b8d804d7b47fe42cc7d60cba8c6")]
    public void TextShaEqualsThePythonsFrozenValue(string text, string python)
    {
        Assert.Equal(python, BoardTestSupport.Call("TextSha", text));
        _log.WriteLine(python);
    }

    [Fact]
    public void EntirePythonWhitespaceSetEqualsPort()
    {
        var text = string.Concat(Enumerable.Range(0, 0x10000).Where(n => char.IsWhiteSpace((char)n) || n is >= 0x1c and <= 0x1f)
            .Select(n => "a" + (char)n + "b"));
        Assert.Equal("4026c328e20dae4f638a7908d7bd3125770ca73c1b61e1e4368b338fa2e2eef4", BoardTestSupport.Call("TextSha", text));
    }

    /// <summary>Python's tempfile order: TMPDIR, TEMP, TMP. With TMPDIR unset and TEMP writable the store is TEMP's
    /// claude-plan-reviews (the Python printed C:\Users\ilalonde\AppData\Local\Temp\claude-plan-reviews here on 14 Dec).</summary>
    [Fact]
    public void DefaultStoreIsTempsClaudePlanReviews()
    {
        var names = new[] { "PLAN_REVIEW_DIR", "TMPDIR" };
        var old = names.ToDictionary(n => n, Environment.GetEnvironmentVariable);
        try
        {
            foreach (var n in names) Environment.SetEnvironmentVariable(n, null);
            var temp = Environment.GetEnvironmentVariable("TEMP");
            Assert.False(string.IsNullOrEmpty(temp));
            var actual = BoardTestSupport.Call("StoreDirectory");
            Assert.Equal(Path.Combine(Path.GetFullPath(temp!), "claude-plan-reviews"), actual);
            _log.WriteLine("C#: " + actual);
        }
        finally { foreach (var pair in old) Environment.SetEnvironmentVariable(pair.Key, pair.Value); }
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
            Assert.Equal(Path.Combine(root, winner, "claude-plan-reviews"), BoardTestSupport.Call("StoreDirectory"));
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
            var sha = BoardTestSupport.Call("TextSha", text);
            File.WriteAllText(Path.Combine(root, sha + ".txt"), review, new UTF8Encoding(false));
            Assert.Equal(expected, BoardTestSupport.Call("StoredVerdict", text));
        }
        finally
        {
            Environment.SetEnvironmentVariable("PLAN_REVIEW_DIR", old);
            Directory.Delete(root, recursive: true);
        }
    }
}
