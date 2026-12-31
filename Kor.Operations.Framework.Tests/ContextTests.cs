using System.Text.Json;
using Kor.Operations.Framework.Cli;
using Kor.Operations.Framework.Context;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// kor context (board row 1474). COVERS: the reading (the four usage fields summed, a main transcript's sidechain skipped, a compaction's
/// postTokens, a tail with no usage widened); a prompt at 850,000 tokens carries the one line and under it none; a tool call and a Stop at
/// 860,000 pass silent; an input that is not the hook's JSON is silent. DOES NOT COVER: the spend line (SpendTests); the hook's wiring
/// (EnrollCheckTests, HookListTests); what the session then does with the line. SAME-CLASS MISS: the handover command it names changing
/// its arguments in the Framework repo.
/// </summary>
public class ContextTests
{
    private static string Assistant(long input, long cacheRead, long output, bool sidechain = false) => JsonSerializer.Serialize(new
    {
        type = "assistant", isSidechain = sidechain,
        message = new { model = "claude-opus-5-6", content = Array.Empty<object>(), usage = new { input_tokens = input, cache_read_input_tokens = cacheRead, cache_creation_input_tokens = 7, output_tokens = output } },
    });

    private static T With<T>(Func<string, T> read, params string[] lines)
    {
        var file = Path.Combine(Path.GetTempPath(), $"context-{Guid.NewGuid():N}.jsonl");
        try { File.WriteAllLines(file, lines); return read(file); }
        finally { File.Delete(file); }
    }

    private static string Hook(string ev, params string[] lines) => With(file =>
    {
        var output = new StringWriter();
        var input = JsonSerializer.Serialize(new { session_id = "zz-test-context", transcript_path = file, cwd = Path.GetTempPath(), hook_event_name = ev, tool_name = "Bash", tool_input = new { command = "dotnet build" } });
        Assert.Equal(0, Program.Run(new[] { "context", "--module", "KOR Website", "--spend-root", "off", "--hook" }, () => input, output, new StringWriter(), Path.Combine(Path.GetTempPath(), "kor-test-hook-errors.log")));
        return output.ToString();
    }, lines);

    [Fact]
    public void TheReadingSumsTheUsageSkipsASidechainAndACompactionResetsIt()
    {
        var main = Assistant(10, 190_000, 2_000);
        var side = Assistant(5, 0, 1, sidechain: true);
        var compact = JsonSerializer.Serialize(new { type = "system", subtype = "compact_boundary", compactMetadata = new { trigger = "manual", preTokens = 977_931, postTokens = 39_999 } });
        Assert.Equal(192_017, With(ContextTranscript.TokensOf, main, side));
        Assert.Equal(39_999, With(ContextTranscript.TokensOf, main, side, compact));
        Assert.Equal(1_008, With(ContextTranscript.TokensOf, main, compact, Assistant(1, 0, 1_000)));
        Assert.Equal(0, With(ContextTranscript.TokensOf, side, "not json"));
        Assert.Equal(0, ContextTranscript.TokensOf("C:/nowhere/x.jsonl"));
    }

    [Fact]
    public void ATailWithNoUsageWidensAndDoesNotReadAsAFreshSession() =>
        // one result bigger than the first 2 MB read: its partial first line is dropped, so that tail holds no usage (review row 514)
        Assert.Equal(860_107, With(ContextTranscript.TokensOf, Assistant(860_000, 0, 100), JsonSerializer.Serialize(new { type = "user", text = new string('a', 3 << 20) })));

    [Fact]
    public void APromptFrom850000CarriesTheOneLineAndUnderItNone()
    {
        var said = JsonDocument.Parse(Hook("UserPromptSubmit", Assistant(0, 849_992, 1))).RootElement.GetProperty("hookSpecificOutput");
        Assert.Equal("UserPromptSubmit", said.GetProperty("hookEventName").GetString());
        var line = said.GetProperty("additionalContext").GetString()!;
        Assert.StartsWith("This session is nearly full: write the handover and start the replacement: python -I \"C:/VIsual Studio Projects/Framework/tools/kor_handover.py\" hand ", line);
        Assert.Contains("--module \"KOR Website\"", line);
        Assert.DoesNotContain("\n", line);
        Assert.Equal("", Hook("UserPromptSubmit", Assistant(0, 849_991, 1)));
        Assert.Equal("", Hook("UserPromptSubmit", Assistant(0, 400_000, 1)));
    }

    [Theory]
    [InlineData("PreToolUse")]
    [InlineData("Stop")]
    public void AToolCallAndAStopAt860000Pass(string ev) => Assert.Equal("", Hook(ev, Assistant(0, 860_000, 1)));

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("")]
    public void BadInputIsSilent(string raw)
    {
        var output = new StringWriter();
        Assert.Equal(0, Program.Run(new[] { "context", "--hook" }, () => raw, output, new StringWriter(), Path.Combine(Path.GetTempPath(), "kor-test-hook-errors.log")));
        Assert.Equal("", output.ToString());
    }
}
