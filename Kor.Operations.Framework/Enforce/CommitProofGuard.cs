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
/// Since row 10824 also NOT REFUSED: a step after a gate that exits on the earlier step's failure - its status kept by the next step
/// (x=$?, x=${PIPESTATUS[0]}, $x = $LASTEXITCODE) or read there, then `if [ $x -ne 0 ]; then ...; exit N; fi`, `[ $x -ne 0 ] &amp;&amp;
/// exit N`, `(( x != 0 )) &amp;&amp; exit N`, `[ $x -eq 0 ] || exit N` or PowerShell's `if ($x -ne 0) { ...; exit N }` (replay: 2 of
/// the 3 wrong refusals, StandardDetails 22 Dec); and a push behind `grep -q ... APPROVE ... F` where F is the file a kor_review
/// step after the commit wrote (&gt;, tee, Out-File: KOR.Drafter 15 Dec, the third). Still refused: an if-block that does not exit, an
/// x kept from another step, an x set again before the gate, $? kept after a pipe, a grep of a file no review in the command wrote.
/// KNOWN MISS (older than row 10824, tested as such): PowerShell has no fi, so any `if (...)` on the result before the step is read
/// as gating it, whatever its block does.
/// R3 SAME-CLASS MISS: `dotnet test X; t=$?; if [ $t -ne 0 ]; then exit 1; fi; ...` where `...` is a script that commits - not git.
///
/// R4 REVIEW YOUR OWN SHA. `kor_review.py review` given a HEAD-relative revision (HEAD, HEAD~1, X..HEAD), in a SHARED main checkout
/// only (row 10824: the replay's 9 R4 would-refusals were all workers' range reviews in their own worktrees, 0 of 9 right). The
/// folder is R5's (--repo-root, else the walk to the review step); shared = it exists and its git root holds a .git FOLDER
/// (<see cref="BashGuard.SharedCheckout"/>, through <see cref="ReviewWorld.Shared"/> for tests). Allowed: a linked worktree (.git
/// file), a folder under no git root, a folder that does not exist. R4 DOES NOT SEE: whose commit HEAD is in a shared checkout that
/// one session alone uses; a private full clone is refused like a main checkout. R4 SAME-CLASS MISS: `review origin/develop..main`
/// in a shared checkout - the range ends at another lane's tip without naming HEAD, and is allowed.
///
/// R5 ONE REVIEW PER RANGE (row 10474): CommitProofGuard.Once.cs states it, its N, what it does not see and its same-class miss.
///
/// WHERE: R3, R4 and R5 in every KOR module's sessions, whatever repo they commit in (R5 since 21 Dec, row 10474; R3 and R4 since
/// row 10824, Ian 25 Dec "R3 to all folders after one fix; R4 narrowed first" - Framework only before). The personal folders' line
/// runs --only bash,sql-schema,asked, so none of the three runs there.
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
    public static Refusal? Decide(string tool, string command, string? cwd, ReviewWorld? world = null)
    {
        var shared = world?.Shared ?? BashGuard.SharedCheckout;
        if (tool is not ("Bash" or "PowerShell")) return null;
        if (!command.Contains("git", StringComparison.OrdinalIgnoreCase) && !command.Contains("kor_review", StringComparison.OrdinalIgnoreCase)) return null;
        var steps = Steps(command, tool);
        for (var k = 1; k < steps.Count; k++)
            for (var j = k - 1; j >= 0; j--)
                if (Follows(steps, j, k, command, tool, cwd) is { } later)
                    return new("R3 NO STEP AFTER A FAILURE",
                        $"`{Head(steps[later])}` comes after `{Head(steps[j])}` across a ';' or newline, so it runs even when that step failed. "
                        + "Join them with && (or if ...; then ...; fi).");
        if (OverTheCap(steps, command, tool, cwd, world) is { } big) return big;
        // row 10824 item 2: only in a shared main checkout - the review's folder as R5 resolves it (--repo-root, else the walk to the step)
        return steps.Any(s => Review.Match(s.Text) is { Success: true } m && HeadRev.IsMatch(m.Groups["args"].Value) && shared(ReviewFolder(command, s, tool, cwd)))
            ? new("R4 REVIEW YOUR OWN SHA", "kor_review given a HEAD-relative revision reviews whatever commit landed last in a shared checkout. "
                + "Take your sha from `git log -1 --format=%H -- <your path>` and pass it. In your own worktree it is allowed.")
            : null;
    }

    public static string Says(Refusal r) => $"COMMIT PROOF GUARD (row 2033): {r.Rule}: {r.Why}";

    public const string CapRule = "R6 COMMIT OVER THE REVIEW CAP";

    /// <summary>The one kor_review (its DIFF_CAP, GENERATED and data suffixes are read from its own text, never copied here).</summary>
    public const string KorReviewPath = "C:/VIsual Studio Projects/Framework/tools/kor_review.py";

    /// <summary>What R6 reads from kor_review.py: DIFF_CAP, the GENERATED output paths, and the data suffixes its push exception
    /// stubs (stub_data) plus every RUN_DATA suffix. Null when the file or DIFF_CAP cannot be read.</summary>
    internal sealed record ReviewLimits(int Cap, HashSet<string> Generated, HashSet<string> DataSuffixes)
    {
        public static ReviewLimits? From(string? py)
        {
            if (py is null || Regex.Match(py, @"(?m)^DIFF_CAP\s*=\s*(?<n>[\d_]+)\s*(?:#|$)", RegexOptions.None, T) is not { Success: true } m
                || !int.TryParse(m.Groups["n"].Value.Replace("_", ""), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var cap)) return null;
            var gen = new HashSet<string>(StringComparer.Ordinal);
            if (Regex.Match(py, @"(?ms)^GENERATED\s*=\s*\{\s*\n(?<b>.*?)^\}", RegexOptions.None, T) is { Success: true } g)
                foreach (Match k in Regex.Matches(g.Groups["b"].Value, @"(?m)^    ""(?<p>[^""]+)""\s*:", RegexOptions.None, T)) gen.Add(k.Groups["p"].Value);
            var data = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (Regex.Match(py, @"splitext\(parts\[-1\]\)\[1\]\s+in\s+\{(?<s>[^}]*)\}", RegexOptions.None, T) is { Success: true } d)
                foreach (Match x in Regex.Matches(d.Groups["s"].Value, @"""(?<e>\.[\w]+)""", RegexOptions.None, T)) data.Add(x.Groups["e"].Value);
            if (Regex.Match(py, @"(?ms)^RUN_DATA\s*=\s*\{(?<b>.*?)^\}", RegexOptions.None, T) is { Success: true } r)
                foreach (Match x in Regex.Matches(r.Groups["b"].Value, @"""(?<e>\.[\w]+)""", RegexOptions.None, T)) data.Add(x.Groups["e"].Value);
            return new(cap, gen, data);
        }
    }

    /// <summary>R6 (lesson #164281, 26 Dec: two Framework commits passed kor_review's diff cap, caught only after the commit and a
    /// paid review - 7021, 7023 'changes'): a `git commit` whose diff - `git diff --cached --stat --patch` (with -a, against HEAD;
    /// with a pathspec, those paths against HEAD), the patch kor_review's diff_for cuts at DIFF_CAP characters, without the
    /// commit's own header and message - is over DIFF_CAP is refused before it is made. Allowed: every path a GENERATED output
    /// (settled by rebuild, never sent to a reviewer), or every path a data file (a suffix kor_review stubs or settles as run
    /// data) - the data's own commit, which is what the refusal asks for; a merge being concluded (MERGE_HEAD present). Fails
    /// open (allowed): kor_review.py or git unreadable, a git timeout. DOES NOT SEE: `git add X &amp;&amp; git commit` in ONE command
    /// (the hook runs before the add, so the index it measures lacks X); a commit made by a script or alias; a range of commits each under the cap whose sum is over it
    /// (kor_review then reviews per commit, which works); the few hundred characters of header and message.</summary>
    private static Refusal? OverTheCap(List<Step> steps, string command, string tool, string? cwd, ReviewWorld? world)
    {
        if (!steps.Any(s => Commit.IsMatch(s.Text))) return null;
        var limits = ReviewLimits.From((world?.ReviewScript ?? ReadKorReview)());
        if (limits is null) return null;
        Func<string, string[], string?> git = world?.Git ?? ((dir, args) => Capture.Git.Run(dir, TimeSpan.FromSeconds(20), args));
        foreach (var s in steps.Where(s => Commit.IsMatch(s.Text)))
        {
            var dir = Place(command, s, tool, cwd);
            if (dir is null || !Directory.Exists(dir)) continue;
            // a merge being concluded: kor_review settles a clean merge with no reviewer and shows a merge's own resolution (--cc),
            // never the incoming side the index diff holds, and a merge cannot be split (review 7052)
            if (git(dir, new[] { "rev-parse", "-q", "--verify", "MERGE_HEAD" }) is { Length: > 0 }) continue;
            var (all, paths) = CommitScopeGuard.Parse(s.Words.SkipWhile(w => w != "commit").Skip(1).ToList());
            var against = paths.Count > 0 || all ? new[] { "HEAD" } : new[] { "--cached" };
            var spec = paths.Count > 0 ? new[] { "--" }.Concat(paths).ToArray() : Array.Empty<string>();
            var names = git(dir, new[] { "diff", "--name-only" }.Concat(against).Concat(spec).ToArray());
            if (names is null) continue;
            var files = names.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
            if (files.Count == 0 || files.All(limits.Generated.Contains)
                || files.All(f => limits.DataSuffixes.Contains(Path.GetExtension(f)))) continue;
            var patch = git(dir, new[] { "diff", "--stat", "--patch", "--no-color", "--no-ext-diff" }.Concat(against).Concat(spec).ToArray());
            if (patch is null || patch.Length <= limits.Cap) continue;
            var data = files.Where(f => limits.DataSuffixes.Contains(Path.GetExtension(f))).ToList();
            return new(CapRule,
                $"this commit's diff is {patch.Length:N0} characters, over kor_review's DIFF_CAP of {limits.Cap:N0} ({KorReviewPath}): kor_review then splits it " +
                "by path group, and a file whose own diff is over the cap is shown cut and can never be approved (seen gate) - paid for anyway (lesson #164281, " +
                "reviews 7021/7023). Split it: commit the data files on their own " +
                $"(a commit of only data or generated files passes) and the code in another. {(data.Count > 0 ? $"Data here: {string.Join(", ", data.Take(8))}{(data.Count > 8 ? $" (+{data.Count - 8} more)" : "")}." : "No data files are staged: split the code by piece.")}");
        }
        return null;
    }

    private static string? ReadKorReview()
    {
        try { return File.ReadAllText(KorReviewPath); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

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
        if (ExitsOnFailure(s, j, k)) return false;
        // the && chain k ends: a condition on j's result, or (after a test or build) a later test or build whose own exit code counts,
        // or a grep -q for APPROVE in the file a kor_review after j wrote (row 10824)
        for (var x = k; x - 1 > j && s[x].Before is "&&" or "|"; x--)
            if (s[x].Before == "&&" && (test && Test.IsMatch(s[x - 1].Text) || OnResult(s, j, x - 1) || ReviewApproved(s, j, x - 1))) return false;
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

    // row 10824 item 1: j's exit status kept the moment it ends, and a gate on it that exits when it is not 0
    private static readonly Regex StatusKept = new(@"\A(?:export\s+|local\s+)?\$?(?<n>[A-Za-z_]\w*)\s*=\s*[""']?(?:\$\?|\$\{PIPESTATUS\[0\]\}(?<p>)|\$LASTEXITCODE)[""']?\s*\z", I, T);
    private static readonly Regex NotZero = new(@"(?:-ne|-gt|!=)\s*(?:""0""|'0'|0)(?![\w.])", I, T);
    private static readonly Regex IsZero = new(@"(?:-eq|(?<![!<>=])==?)\s*(?:""0""|'0'|0)(?![\w.])", I, T);
    private static readonly Regex Exit = new(@"\A(?:then\s+)?exit\b", RegexOptions.CultureInvariant, T);
    private static readonly Regex PsExitBlock = new(@"\{(?:[^{}]*[;\n])?\s*exit\b[^{}]*\}\s*\z", I, T);

    /// <summary>Row 10824 item 1: whether, between j and k, a gate exits when j failed. j's status is kept by the step right after
    /// its pipeline (x=$?, x=${PIPESTATUS[0]} - the only one read after a pipe - or $x = $LASTEXITCODE; or that step's own condition
    /// reads $? / PIPESTATUS / LASTEXITCODE), and the gate is `if [ $x -ne 0 ]; then ...; exit N; fi` closed before k (an exit in its
    /// then-branch, at its own depth, not after ||), PowerShell's `if ($x -ne 0) { ...; exit N }`, `[ $x -ne 0 ] &amp;&amp; exit N`,
    /// `(( x != 0 )) &amp;&amp; exit N` or `[ $x -eq 0 ] || exit N`. A variable set again before the gate is no longer j's.</summary>
    private static bool ExitsOnFailure(List<Step> s, int j, int k)
    {
        var n = j + 1;
        while (n < k && s[n].Before == "|") n++;
        if (n >= k || s[n].Before is not (";" or "\n")) return false;
        var piped = n > j + 1 || s[j].Before == "|";
        var kept = StatusKept.Match(s[n].Text);
        var name = kept.Success && (!piped || kept.Groups["p"].Success) ? kept.Groups["n"].Value : null;
        if (kept.Success && name is null) return false;   // $? after a pipe is the last command's
        for (var g = name is null ? n : n + 1; g < k; g++)
        {
            var text = s[g].Text;
            if (name is not null && Assigned.Match(text) is { Success: true } again && again.Groups[1].Value == name) return false;
            var ps = Regex.IsMatch(text, @"\Aif\s*\(", RegexOptions.None, T) && text.Contains('{');
            var cond = ps ? text[..text.IndexOf('{')] : text;
            var reads = name is null
                ? g == n && (piped ? cond.Contains("PIPESTATUS[0]", StringComparison.Ordinal) : Status.IsMatch(cond))
                : Regex.IsMatch(cond, @"\$\{?" + name + @"\b", RegexOptions.None, T) || cond.StartsWith("((", StringComparison.Ordinal) && Regex.IsMatch(cond, @"\b" + name + @"\b", RegexOptions.None, T);
            if (!reads) continue;
            if (ps) { if (NotZero.IsMatch(cond) && PsExitBlock.IsMatch(text)) return true; continue; }
            if (Regex.IsMatch(text, @"\A(?:\[\[?\s|test\s|\(\()", RegexOptions.None, T) && g + 1 < k && Exit.IsMatch(s[g + 1].Text)
                && (s[g + 1].Before == "&&" && NotZero.IsMatch(cond) || s[g + 1].Before == "||" && IsZero.IsMatch(cond))) return true;
            if (!Regex.IsMatch(text, @"\Aif\s", RegexOptions.None, T) || !NotZero.IsMatch(cond)) continue;
            int depth = 1, close = -1;
            var exits = false;
            var branch = true;   // still in the then-branch
            for (var y = g + 1; y < k && close < 0; y++)
            {
                var t = s[y].Text;
                if (Regex.IsMatch(t, @"\A(?:then\s+)?if\s", RegexOptions.None, T)) depth++;
                else if (Regex.IsMatch(t, @"\Afi\b", RegexOptions.None, T) && --depth == 0) close = y;
                else if (depth == 1 && Regex.IsMatch(t, @"\A(?:else|elif)\b", RegexOptions.None, T)) branch = false;
                else if (depth == 1 && branch && Exit.IsMatch(t) && (s[y].Before is ";" or "\n" or "&&" || t.StartsWith("then", StringComparison.Ordinal))) exits = true;
            }
            if (close > 0 && exits) return true;
        }
        return false;
    }

    /// <summary>Row 10824 item 1: step x is `grep -q ... APPROVE ... F` and F is a file a kor_review step after j (or the pipe it
    /// feeds) wrote with &gt;, &gt;&gt;, tee, Out-File or Tee-Object: the step after it runs only on that review's approve. Only after a
    /// commit (review 6904's minor): after a failed test the review approves what was already committed and says nothing of the test.</summary>
    private static bool ReviewApproved(List<Step> s, int j, int x)
    {
        if (!Commit.IsMatch(s[j].Text)) return false;
        var w = s[x].Words;
        if (w.Count < 3 || w[0] != "grep" || !w.Skip(1).Any(a => Regex.IsMatch(a, @"\A(?:-[A-Za-z]*q[A-Za-z]*|--quiet|--silent)\z", RegexOptions.None, T))
            || !w.Skip(1).Any(a => a.Contains("APPROVE", StringComparison.Ordinal))) return false;
        var files = new List<string>();
        for (var r = j + 1; r < x; r++)
            if (Review.IsMatch(s[r].Text))
                for (var p = r; p < x && (p == r || s[p].Before == "|"); p++)
                    files.AddRange(Output.Matches(s[p].Text).Select(m => m.Groups[1].Value.Trim('"', '\'')));
        return files.Count > 0 && w.Skip(1).Any(a => files.Contains(a, StringComparer.Ordinal));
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
