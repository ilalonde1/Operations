using System.Reflection;
using System.Text.Json;
using Kor.Operations.Framework.Cli;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// Start failures must reach SessionStart as JSON, while fresh/enroll-check retain their lines. Compares the extracted
/// validator with the pre-fix checks on identical arguments, including Options' consumption of unknown-looking values.
/// Does not execute shell wiring or prove database availability. A mistyped executable path never reaching kor is missed.
/// Board paging is the explicit later exception to the frozen validator; newest option cases live in StartPagesTests.
/// The supported-part error now names resume; the frozen oracle below remains untouched.
/// </summary>
public class StartHookFailureTests
{
    [Theory]
    [InlineData("board", "--ownr", "unknown option '--ownr'")]
    [InlineData("bogus", null, "--part is record, resume, state, memory, records, board or all, not 'bogus'")]
    public void BadStartHookPrintsMissingPageJson(string part, string? badOption, string reason)
    {
        var args = new List<string> { "start", "--module", "Framework", "--part", part, "--hook" };
        if (badOption is not null) args.AddRange(new[] { badOption, "Framework" });
        var (code, output, error, log) = Run(args.ToArray());
        Assert.Equal(0, code);
        Assert.Equal("", error);
        Assert.Contains(reason, log);
        using var json = JsonDocument.Parse(output);
        var hook = json.RootElement.GetProperty("hookSpecificOutput");
        Assert.Equal("SessionStart", hook.GetProperty("hookEventName").GetString());
        Assert.Equal($"!! kor start --part {part} FAILED - {reason} (logged). This start page is MISSING from this session.",
                     hook.GetProperty("additionalContext").GetString());
        Assert.False(hook.TryGetProperty("watchPaths", out _));
        Assert.Single(output.Split('\n', StringSplitOptions.RemoveEmptyEntries));
    }

    [Theory]
    [InlineData("fresh", "kor fresh: COULD NOT CHECK - fresh needs --module <lane> (or --file-changed) (logged)")]
    [InlineData("enroll-check", "kor enroll-check: COULD NOT CHECK - --days takes a whole number above 0, not 'bad' (logged)")]
    public void OtherHookFailureLinesStayByteIdentical(string verb, string expected)
    {
        var (code, output, error, log) = Run(new[] { verb, "--days", "bad", "--hook" });
        Assert.Equal(0, code);
        Assert.Equal(expected + Environment.NewLine, output);
        Assert.Equal("", error);
        Assert.NotEmpty(log);
    }

    [Fact]
    public void AFailureAfterValidationIsOneLineAndJsonEscaped()
    {
        var (code, output, error, log) = Run(new[] { "--module", "M", "start", "--part", "board", "--hook" },
            () => throw new IOException("read \"problem\"\nnext"));
        Assert.Equal(0, code);
        Assert.Equal("", error);
        Assert.NotEmpty(log);
        using var json = JsonDocument.Parse(output);
        Assert.Equal("!! kor start --part board FAILED - read \"problem\" next (logged). This start page is MISSING from this session.",
            json.RootElement.GetProperty("hookSpecificOutput").GetProperty("additionalContext").GetString());
        Assert.Single(output.Split('\n', StringSplitOptions.RemoveEmptyEntries));
    }

    private static (int Code, string Output, string Error, string Log) Run(string[] args, Func<string?>? stdin = null)
    {
        var path = Path.Combine(Path.GetTempPath(), $"kor-start-failure-{Guid.NewGuid():N}.log");
        try
        {
            var output = new StringWriter();
            var error = new StringWriter();
            var code = Program.Run(args, stdin ?? (() => "{}"), output, error, path);
            return (code, output.ToString(), error.ToString(), File.Exists(path) ? File.ReadAllText(path) : "");
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void SharedValidationMatchesOriginalChecksOnTheSameArguments()
    {
        var method = typeof(BrainDb).Assembly.GetType("Kor.Operations.Framework.Start.StartOptions")?.GetMethod("Validate");
        Assert.NotNull(method); // commit A compiles against the old library and fails here, rather than at compilation
        foreach (var args in ArgumentCases())
        foreach (var hook in new[] { false, true })
        {
            var tokens = new[] { "start" }.Concat(args.Where(a => a != "--hook")).ToArray();
            var oldOptions = OriginalOptions.Parse(tokens);
            var newOptions = Program.Options.Parse(tokens);
            Assert.Equal(oldOptions.Positional, newOptions.Positional);
            Assert.Equal(oldOptions.Named.OrderBy(x => x.Key), newOptions.Named.OrderBy(x => x.Key));
            Assert.Equal(oldOptions.Owners, newOptions.Owners);
            Assert.Equal(oldOptions.Many.Keys.Order(), newOptions.Many.Keys.Order());
            foreach (var key in oldOptions.Many.Keys) Assert.Equal(oldOptions.Many[key], newOptions.Many[key]);
            var expected = OriginalValidation(args, hook);
            // Start-page extension: boards now accept paging; the frozen oracle otherwise remains unchanged.
            if (expected == "--page and --pages belong to --part memory or records")
                expected = oldOptions.Get("--part") == "board" ? null : "--page and --pages belong to --part memory, records or board";
            expected = expected?.Replace("--part is record, state,", "--part is record, resume, state,", StringComparison.Ordinal)
                .Replace("--part record, state,", "--part record, resume, state,", StringComparison.Ordinal);
            var actual = (string?)method!.Invoke(null, new object[] { args, hook });
            Assert.True(expected == actual, $"hook={hook}, [{string.Join(" | ", args)}]: expected {expected ?? "valid"}, actual {actual ?? "valid"}");
        }
    }

    internal static IEnumerable<string[]> ArgumentCases()
    {
        yield return Array.Empty<string>();
        yield return new[] { "--module" };
        foreach (var tail in new[]
        {
            "", "--part board", "--part bogus", "--part all", "--part memory --index", "--part board --index",
            "--part board --ownr Framework", "--part board --owner", "--part board --owner --ownr",
            "--part board --owner A --owner B", "--part board --owner --index", "--part board --module --ownr",
            "--part board --module First --module Last", "--part board --part memory --page 2 --pages 2",
            "--part board --plan p --tag T", "--part board --plan p --tag T --owner O", "--part memory --plan p",
            "--part board --plan --ownr", "--part board --plan", "--part board --plan a --plan b",
            "--part board --text", "--part board --text --hook", "--part board --bogus --page bad",
            "--part memory --page 2 --pages 1", "--part memory --page 0", "--part memory --pages -1",
            "--part memory --page 1.0", "--part memory --pages 2147483648", "--part memory --page +1",
            "--part memory --page 01", "--part memory --page -1", "--part memory --page --ownr",
            "--part memory --page", "--part memory --pages", "--part board --page 1", "--part board --pages bad",
            "--part memory --pages bad --page wrong", "--part records --page 2 --pages 2", "--part board stray -x",
            "--part board --Module M", "--part board --unknown=value", "--part board --owner --hook"
        })
            yield return new[] { "--module", "M" }.Concat(tail.Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToArray();
        yield return new[] { "--module", "M", "--part", "memory", "--page", " 1 " };
        yield return new[] { "--module", "", "--part", "board", "--owner", "" };
        // Every global valued/repeated option consumes the following token even if it resembles an unknown option.
        var valued = typeof(Program.Options).GetField("Valued", BindingFlags.NonPublic | BindingFlags.Static);
        // The parser may move to the library; the contract is pinned by the explicit list below as well.
        var names = valued?.GetValue(null) as string[] ?? new[]
        {
            "--module", "--prompts-dir", "--read-replay", "--dir", "--result", "--last", "--kind", "--because", "--body-file", "--source-path", "--name",
            "--says", "--source", "--cap", "--session", "--description", "--check", "--check-ref", "--issue", "--kinds", "--restates", "--timeout",
            "--part", "--start-source", "--cache-dir", "--page", "--pages", "--cutoff", "--tool", "--pattern", "--memory", "--hits", "--command",
            "--path", "--cwd", "--file", "--what", "--days", "--tag", "--replay", "--enforce", "--since", "--window-hours", "--auto-compact-window",
            "--auto-compact-model", "--ceiling", "--spend-root", "--budget", "--top", "--as-of", "--floor", "--job", "--base-sequence", "--new-sequence",
            "--root", "--pick", "--row", "--step", "--ref", "--projects-dir"
        };
        foreach (var name in names.Concat(new[] { "--owner", "--refuse", "--allow", "--doc", "--plan" }))
            yield return new[] { "--module", "M", "--part", "board", name, "--ownr" };
    }

    // Frozen pre-fix StartVerb checks (267bfdba), with throws converted to reasons. Uses the CLI's Options semantics.
    private static string? OriginalValidation(string[] args, bool hook)
    {
        var o = OriginalOptions.Parse(new[] { "start" }.Concat(args.Where(a => a != "--hook")).ToArray());
        if (o.Positional.Skip(1).FirstOrDefault(a => a.StartsWith("--", StringComparison.Ordinal)) is { } unknown)
            return $"unknown option '{unknown}'";
        if (o.Get("--module") is null) return "start needs --module <lane>";
        var part = o.Get("--part") ?? "all";
        if (part is not ("record" or "state" or "memory" or "records" or "board" or "all"))
            return $"--part is record, state, memory, records, board or all, not '{part}'";
        var plans = o.All("--plan");
        if (plans.Count > 0 && part is not ("board" or "all")) return "--plan belongs to --part board or all";
        if (plans.Count > 0 && o.Get("--tag") is not null && o.Owners.Count == 0)
            return "--plan needs --owner on a tagged board: plan titles are not filtered by tag";
        if (o.Get("--index") is not null && part != "memory") return "--index belongs to --part memory";
        if (hook && o.Get("--text") is not null)
            return "--hook prints the SessionStart JSON and --text prints plain text: give one (review row 194)";
        if (hook && part == "all")
            return "--hook prints ONE part's SessionStart JSON: --part record, state, memory, records or board (one hook entry each)";
        int Count(string name) => o.Get(name) is null ? 1 : o.Int(name) ?? throw new ArgumentException($"{name} takes a whole number, not '{o.Get(name)}'");
        try
        {
            var pages = Count("--pages");
            var page = Count("--page");
            var paged = o.Get("--page") is not null || o.Get("--pages") is not null;
            if (part is not ("memory" or "records") && paged) return "--page and --pages belong to --part memory or records";
            return pages < 1 || page < 1 || page > pages ? $"--page {page} --pages {pages}: need 1 <= page <= pages" : null;
        }
        catch (ArgumentException e) { return e.Message; }
    }

    // Frozen 267bfdba parser: keeps the old/new comparison independent of the production parser move.
    private sealed record OriginalOptions(List<string> Positional, Dictionary<string, string> Named)
    {
        private static readonly string[] Valued =
        {
            "--module", "--prompts-dir", "--read-replay", "--dir", "--result", "--last", "--kind", "--because", "--body-file", "--source-path", "--name",
            "--says", "--source", "--cap", "--session", "--description", "--check", "--check-ref", "--issue",
            "--kinds", "--restates", "--timeout", "--part", "--start-source", "--cache-dir", "--page", "--pages", "--cutoff",
            "--tool", "--pattern", "--memory", "--hits", "--command", "--path", "--cwd", "--file", "--what", "--days", "--tag",
            "--replay", "--enforce", "--since", "--window-hours", "--auto-compact-window", "--auto-compact-model", "--ceiling", "--spend-root",
            "--budget", "--top", "--as-of", "--floor", "--job",
            "--base-sequence", "--new-sequence", "--root", "--pick", "--row", "--step", "--ref", "--projects-dir",
        };

        /// <summary>Options given more than once, every value kept in order (check-add's examples).</summary>
        private static readonly string[] Repeated = { "--refuse", "--allow", "--doc", "--plan" };

        private static readonly string[] Flags = { "--explain", "--full", "--file-changed", "--resolved", "--commit-hook", "--no-helpers", "--text", "--offsets", "--all", "--never-records", "--push-back", "--proposal", "--rebuild", "--test", "--list", "--dry-run", "--index" };

        /// <summary>Every --owner given, in order (kor start --part board: one lead, several board names).</summary>
        public List<string> Owners { get; init; } = new();

        /// <summary>Every value of a repeated option (--refuse, --allow), in order.</summary>
        public Dictionary<string, List<string>> Many { get; init; } = new();

        public List<string> All(string name) => Many.TryGetValue(name, out var v) ? v : new List<string>();

        public static OriginalOptions Parse(string[] args)
        {
            var pos = new List<string>();
            var named = new Dictionary<string, string>();
            var owners = new List<string>();
            var many = new Dictionary<string, List<string>>();
            for (var i = 0; i < args.Length; i++)
            {
                if (args[i] == "--owner" && i + 1 < args.Length) { owners.Add(args[++i]); continue; }
                if (Repeated.Contains(args[i]) && i + 1 < args.Length)
                {
                    if (!many.TryGetValue(args[i], out var list)) many[args[i]] = list = new List<string>();
                    list.Add(args[++i]);
                    continue;
                }
                if (Valued.Contains(args[i]) && i + 1 < args.Length) { named[args[i]] = args[++i]; continue; }
                if (Flags.Contains(args[i])) { named[args[i]] = "1"; continue; }
                pos.Add(args[i]);
            }
            return new OriginalOptions(pos, named) { Owners = owners, Many = many };
        }

        public string? Get(string name) => Named.TryGetValue(name, out var v) ? v : null;
        public int? Int(string name) => int.TryParse(Get(name), out var n) ? n : null;
    }

}

/// <summary>Successful records fixtures through the real hook: nonempty JSON matches pre-fix bytes with its clock/path
/// supplied at runtime, and a page past its contents remains zero bytes. Does not cover populated records or watchPaths;
/// a serializer change affecting only record-part watchPaths would escape these fixtures.</summary>
[Collection(LiveDb.Name)]
public class StartHookSuccessTests
{
    [Fact]
    public void ValidNonemptyHookMatchesPreFixJsonBytes()
    {
        // Captured from the unchanged built exe at 267bfdba. Only the read clock and process path are runtime inputs.
        const string golden = """
            {"hookSpecificOutput":{"hookEventName":"SessionStart","additionalContext":"KNOWN AT START - RECORDS, page 1 of 1 - module \u0027zz-start-hook-golden\u0027 (a session-start part beside the record part \u0027KNOWN AT START\u0027 and THE BOARD; read {readAt}).\nThe module\u0027s current sourced records (brain.Memory), newest first in each kind. A record\u0027s body: \u0022{exe}\u0022 memory --module \u0022zz-start-hook-golden\u0022. Listed by their stored status: this start\u0027s freshness check is on the record part, and a record its STALE section names is stale here too.\nDECISIONS: none current.\nLESSONS: none current.\nFINDINGS: none current.\nDEAD ENDS: none current.\nOTHER: none current."}}
            """;
        using var db = BrainDb.OpenRolledBack();
        var cache = Path.Combine(Path.GetTempPath(), $"kor-start-json-golden-{Guid.NewGuid():N}");
        try
        {
            var output = new StringWriter();
            var error = new StringWriter();
            var log = Path.Combine(cache, "hook.log");
            Assert.Equal(0, Program.Run(new[] { "start", "--module", "zz-start-hook-golden", "--part", "records",
                "--hook", "--cache-dir", cache }, () => "{}", output, error, log, db));
            var match = System.Text.RegularExpressions.Regex.Match(output.ToString(), @"read (\d{4}-\d\d-\d\d \d\d:\d\d)");
            Assert.True(match.Success);
            var expected = golden.Replace("{readAt}", match.Groups[1].Value)
                .Replace("{exe}", JsonEncodedText.Encode((Environment.ProcessPath ?? "kor").Replace('\\', '/')).ToString()) + Environment.NewLine;
            Assert.Equal(System.Text.Encoding.UTF8.GetBytes(expected), System.Text.Encoding.UTF8.GetBytes(output.ToString()));
            Assert.Equal("", error.ToString());
            Assert.False(File.Exists(log));
        }
        finally { if (Directory.Exists(cache)) Directory.Delete(cache, true); }
    }

    [Fact]
    public void ValidHookPastRecordsIsByteIdenticalToBefore()
    {
        using var db = BrainDb.OpenRolledBack();
        var cache = Path.Combine(Path.GetTempPath(), $"kor-start-golden-{Guid.NewGuid():N}");
        try
        {
            var output = new StringWriter();
            var error = new StringWriter();
            var log = Path.Combine(cache, "hook.log");
            Assert.Equal(0, Program.Run(new[] { "start", "--module", "zz-start-hook-golden", "--part", "records",
                "--page", "2", "--pages", "2", "--hook", "--cache-dir", cache }, () => "{}", output, error, log, db));
            Assert.Equal(Array.Empty<byte>(), System.Text.Encoding.UTF8.GetBytes(output.ToString()));
            Assert.Equal("", error.ToString());
            Assert.False(File.Exists(log));
        }
        finally { if (Directory.Exists(cache)) Directory.Delete(cache, true); }
    }
}
