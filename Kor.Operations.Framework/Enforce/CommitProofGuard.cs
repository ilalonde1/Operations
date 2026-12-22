using System.Text.RegularExpressions;
using Kor.Operations.Framework.Capture;

namespace Kor.Operations.Framework.Enforce;

/// <summary>
/// IAN'S PLAN step 6 (row 9657): Framework tools/commit_proof_guard.py (row 2033) ported, two of its four rules, on Ian's yes of
/// 14 Dec (#156211). R1 (red proof) and R2 (review size) are dropped with no replacement, and so is R3's slot-take branch: the
/// machine lock is kor machine take. 86 real refusals were judged: R3 52 right, 14 wrong; R4 5 of 5 right.
///
/// R3 NO STEP AFTER A FAILURE. A step that can fail (dotnet test|build|publish, pytest, npm test, python on a *_test.py or
/// test_*.py, git commit) and, across a ';' or newline, in the same repo root: after a test or build, a git commit or push; after a
/// commit, a git push, or a git add that a later commit picks up without naming its own paths (the first commit's staged files
/// would land under the second message).
/// NOT REFUSED: another repo (cd, Set-Location, pushd, git -C and literal variables followed by the role guard's ShellWalk); a step
/// whose failure exits (`step || { ...; exit 1; }`); a later step under an `if` or `[ ]` on the earlier one's result ($?,
/// PIPESTATUS, LASTEXITCODE, a variable set since, its output file); after a test or build, a later test or build joined with &amp;&amp;.
///
/// R4 REVIEW YOUR OWN SHA. `kor_review.py review` given a HEAD-relative revision (HEAD, HEAD~1, X..HEAD).
///
/// R5 ONE REVIEW PER RANGE (row 10474): CommitProofGuard.Once.cs states it, its N, what it does not see and its same-class miss.
///
/// WHERE: R3 and R4 in sessions whose --module is Framework, whatever repo they commit in, as the Python hook was wired; widening them
/// to the other KOR folders is a separate decision of Ian's. R5 in every KOR repo session (Ian 21 Dec 19:3x, row 10474).
/// DOES NOT SEE: a step inside ( ), { } or a called script; a step behind timeout (R4 and R5 read `timeout N python ...`), then or
/// another wrapper, git with an option other than -C, a python test script whose path holds a space (a quoted kor_review.py path is
/// read since row 10474), a quoted "HEAD" (the Python's limits); which branch of an
/// `if` on the result a step is in (else is the right one after `-ne 0`); a
/// failure hidden by a pipe (BashGuard's pipefail rule); a failed push or review; a test's repo is the folder it runs in, not the
/// project it names. A command the lexer cannot read is allowed.
/// SAME-CLASS MISS: `dotnet test X; echo "exit $?" &amp;&amp; kor-publish` - a send that is not git runs after the failed test.
/// </summary>
public static partial class CommitProofGuard
{
    public const string GuardName = "commit-proof";

    /// <summary>kor enforce --only commit-proof: this guard alone (the replay).</summary>
    public const string OnlyName = "commit-proof";

    /// <summary>R3 and R4 run only in this module's sessions; R5 runs in every module's.</summary>
    public const string Module = "Framework";

    public sealed record Refusal(string Rule, string Why);

    /// <summary>One top-level command: its text, its words (no redirects), the separator before it and where it starts.</summary>
    internal sealed record Step(string Text, List<string> Words, string Before, int Start);

    private static readonly TimeSpan T = TimeSpan.FromSeconds(1);
    private const RegexOptions I = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    // the step must be the command itself (after env assignments), never a word in its arguments
    private const string Env = @"\A\s*(?:[A-Za-z_]\w*=\S*\s+)*";
    private const string Git = Env + @"git\b(?:\s+-C\s+(?:""[^""]*""|'[^']*'|\S+))?\s+";
    private const string Python = Env + @"(?:\S*[/\\])?(?:python[\w.]*|py)(?:\s+-\S+)*\s+['""]?";
    private static readonly Regex Test = new(Env + @"(?:dotnet\s+(?:test|build|publish)\b|pytest\b|npm\s+(?:run\s+)?test\b)|"
                                             + Python + @"\S*(?:_test\.py|test_\w+\.py)\b", I, T);
    private static readonly Regex Commit = new(Git + @"commit\b", I, T);
    private static readonly Regex Push = new(Git + @"push\b", I, T);
    private static readonly Regex Add = new(Git + @"add\b", I, T);
    // row 10474: the script's path quoted with spaces (the form pre_push_review prints), an env value quoted with spaces (R5's
    // override) and `timeout N` in front are read too - this widens R4 to those forms as well
    private static readonly Regex Review = new(ReviewPython + @"(?:""[^""\n]*kor_review\.py""|'[^'\n]*kor_review\.py'|[^\s'""]*kor_review\.py)\s+review\b(?<args>[^\n]*)", I, T);
    private static readonly Regex HeadRev = new(@"(?:^|[\s.])HEAD(?:[~^]\d*)*(?=$|\s|\.\.)", RegexOptions.CultureInvariant, T);
    private static readonly Regex Condition = new(@"\A(?:(?:if|elif)\b|\[|test\s)", RegexOptions.CultureInvariant, T);
    private static readonly Regex Status = new(@"\$\?|PIPESTATUS|LASTEXITCODE", I, T);
    private static readonly Regex Assigned = new(@"\A(?:export\s+)?\$?([A-Za-z_]\w*)\s*=", RegexOptions.CultureInvariant, T);
    private static readonly Regex Output = new(@"(?:>>?(?!>)|\btee(?:\s+-a)?|Out-File|Tee-Object)\s*(?!/dev/null|\$null)(""[^""]+""|'[^']+'|[^\s""'&|;]+)", I, T);

    /// <summary>The refusal for a Bash / PowerShell command, or null (allow).</summary>
    public static Refusal? Decide(string tool, string command, string? cwd)
    {
        if (tool is not ("Bash" or "PowerShell")) return null;
        if (!command.Contains("git", StringComparison.OrdinalIgnoreCase) && !command.Contains("kor_review", StringComparison.OrdinalIgnoreCase)) return null;
        var steps = Steps(command, tool);
        for (var k = 1; k < steps.Count; k++)
            for (var j = k - 1; j >= 0; j--)
                if (Follows(steps, j, k, command, tool, cwd) is { } later)
                    return new("R3 NO STEP AFTER A FAILURE",
                        $"`{Head(steps[later])}` comes after `{Head(steps[j])}` across a ';' or newline, so it runs even when that step failed. "
                        + "Join them with && (or if ...; then ...; fi).");
        return steps.Any(s => Review.Match(s.Text) is { Success: true } m && HeadRev.IsMatch(m.Groups["args"].Value))
            ? new("R4 REVIEW YOUR OWN SHA", "kor_review given a HEAD-relative revision reviews whatever commit landed last in a shared checkout. "
                + "Take your sha from `git log -1 --format=%H -- <your path>` and pass it.")
            : null;
    }

    public static string Says(Refusal r) => $"COMMIT PROOF GUARD (row 2033): {r.Rule}: {r.Why}";

    /// <summary>The step that must not run when step j fails (k, or the add before commit k), or null.</summary>
    private static int? Follows(List<Step> s, int j, int k, string command, string tool, string? cwd)
    {
        var test = Test.IsMatch(s[j].Text);
        if (!test && !Commit.IsMatch(s[j].Text)) return null;
        var commits = Commit.IsMatch(s[k].Text);
        if (!commits && !Push.IsMatch(s[k].Text) || !RunsAnyway(s, j, k, test)) return null;
        string? Dir(int x) => Place(command, s[x], tool, cwd);
        var here = Dir(j);
        if (!SameRepo(here, Dir(k))) return null;
        if (test || !commits) return k;
        if (CommitScopeGuard.Parse(s[k].Words.SkipWhile(w => w != "commit").Skip(1).ToList()).Paths.Count > 0) return null;   // it names its own paths
        for (var a = j + 1; a < k; a++)
            if (Add.IsMatch(s[a].Text) && RunsAnyway(s, j, a, test) && SameRepo(here, Dir(a))) return a;
        return null;
    }

    /// <summary>Whether step k runs when step j failed: a ';' or newline between them, and nothing that gates k on j.</summary>
    private static bool RunsAnyway(List<Step> s, int j, int k, bool test)
    {
        var cut = Enumerable.Range(j + 1, k - j).FirstOrDefault(x => s[x].Before is ";" or "\n", -1);
        if (cut < 0) return false;
        if (Enumerable.Range(j + 1, cut - j - 1).Any(x => s[x].Before == "||" && Regex.IsMatch(s[x].Text, @"(?:\A|[;{&|\n])\s*(?:exit|return)\b", I, T))) return false;
        // the && chain k ends: a condition on j's result, or (after a test or build) a later test or build whose own exit code counts
        for (var x = k; x - 1 > j && s[x].Before is "&&" or "|"; x--)
            if (s[x].Before == "&&" && (test && Test.IsMatch(s[x - 1].Text) || OnResult(s, j, x - 1))) return false;
        // an if opened after j and not closed before k
        var open = new Stack<int>();
        for (var x = j + 1; x < k; x++)
            if (Regex.IsMatch(s[x].Text, @"\Aif\b")) open.Push(x);
            else if (Regex.IsMatch(s[x].Text, @"\Afi\b")) open.TryPop(out _);
        return !open.Any(x => Enumerable.Range(x, k - x).TakeWhile(y => !Regex.IsMatch(s[y].Text, @"\Athen\b")).Any(y => OnResult(s, j, y, true) || test && Test.IsMatch(Regex.Replace(s[y].Text, @"\Aif\s+", ""))));
    }

    /// <summary>Whether step x is a condition that reads step j's result.</summary>
    private static bool OnResult(List<Step> s, int j, int x, bool inIf = false)
    {
        var text = s[x].Text;
        if (!inIf && !Condition.IsMatch(text)) return false;
        if (Status.IsMatch(text)) return true;
        var pipe = Enumerable.Range(j + 1, x - j - 1).TakeWhile(y => s[y].Before == "|").Prepend(j);
        return pipe.SelectMany(y => Output.Matches(s[y].Text)).Any(m => text.Contains(m.Groups[1].Value.Trim('"', '\''), StringComparison.Ordinal))
               || Enumerable.Range(j + 1, x - j - 1).Select(y => Assigned.Match(s[y].Text)).Any(m => m.Success
                   && Regex.IsMatch(text, @"\$\{?" + m.Groups[1].Value + @"\b", RegexOptions.None, T));
    }

    /// <summary>The folder a step works in, git -C applied: the role guard's walk of the command up to and with the step's verb.</summary>
    private static string? Place(string command, Step step, string tool, string? cwd)
    {
        var verb = new[] { Test, Commit, Push, Add }.Select(r => r.Match(step.Text)).First(m => m.Success);
        var last = new CoordinatorRoleGuard.ShellWalk(command[..(step.Start + verb.Length)], tool == "PowerShell" ? Shell.PowerShell : Shell.Bash, cwd)
            .Steps().Last(x => x.Segment.Depth == 0 && !x.Assigned);
        var at = last.Program == "git" ? last.Words.IndexOf("-C") : -1;
        return at < 0 ? last.Dir : CoordinatorRoleGuard.Resolve(last.Words[at + 1], last.Dir) ?? last.Words[at + 1];
    }

    /// <summary>The same git root; where a folder has none on this disk, one folder holding the other.</summary>
    private static bool SameRepo(string? a, string? b)
    {
        if (a is null || b is null) return a == b;
        if (BashGuard.GitRoot(a) is { } x && BashGuard.GitRoot(b) is { } y) return x.Equals(y, StringComparison.OrdinalIgnoreCase);
        var (p, q) = (CommitScopeGuard.Norm(a).TrimEnd('/'), CommitScopeGuard.Norm(b).TrimEnd('/'));
        return (p + "/").StartsWith(q + "/", StringComparison.Ordinal) || (q + "/").StartsWith(p + "/", StringComparison.Ordinal);
    }

    /// <summary>The command's top-level steps, cut at ; newline &amp;&amp; || | &amp; outside ( ) and { }, on <see cref="BoardTimeGuard"/>'s lexer
    /// (quotes, heredoc bodies, comments and $( ) are text).</summary>
    internal static List<Step> Steps(string command, string tool)
    {
        var steps = new List<Step>();
        var words = new List<string>();
        int depth = 0, start = -1;
        var (before, target) = ("", false);
        void Cut(int at, string next)
        {
            if (start >= 0)
                steps.Add(new(Regex.Replace(command[start..at], tool == "PowerShell" ? @"`\r?\n" : @"\\\r?\n", " ").Trim(), words, before, start));
            else if (before is "&&" or "||" or "|" || next == "&") return;   // a newline after &&, or PowerShell's call operator
            (before, start, words, target) = (next, -1, new(), false);
        }
        foreach (var t in BoardTimeGuard.ShellTokens(command, tool).Tokens)
        {
            if (t.Kind == "heredoc") continue;
            var op = t.Kind == "op";
            var redirect = op && (t.Value[0] is '<' or '>' || t.Value == "&" && (t.At > 0 && command[t.At - 1] == '>' || command.AsSpan(t.At).StartsWith("&>")));
            if (op && depth == 0 && !redirect && t.Value is ";" or "\n" or "&&" or "||" or "|" or "&") { Cut(t.At, t.Value); continue; }
            if (start < 0) start = t.At;
            if (!op && !target && !Regex.IsMatch(command[t.At..Math.Min(t.At + 2, command.Length)], @"\A\d[<>]")) words.Add(t.Value);
            target = redirect;
            if (t.Value == (op ? "(" : "{")) depth++;
            else if (t.Value == (op ? ")" : "}")) depth = Math.Max(0, depth - 1);
        }
        Cut(command.Length, "");
        return steps;
    }

    private static string Head(Step s) => s.Text.Length <= 80 ? s.Text : s.Text[..80];
}
