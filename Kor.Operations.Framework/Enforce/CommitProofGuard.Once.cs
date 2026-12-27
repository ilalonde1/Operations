using System.Globalization;
using System.Text.RegularExpressions;
using Kor.Operations.Framework.Capture;

namespace Kor.Operations.Framework.Enforce;

/// <summary>
/// R5 ONE REVIEW PER RANGE (board row 10474, Ian 21 Dec 19:3x yes #158135; #133805 "one review max", #132094, #133473).
/// Refuses a `kor_review.py review` (any KOR repo session) when a commit it would send to a reviewer has, as its parent, a commit
/// on the same branch line whose newest verdict is an 'approve' recorded in the last <see cref="OnceMinutes"/> minutes, pushed or
/// not: the worker is reviewing commit by commit (commit, review, push, next commit) instead of once over the whole unpushed range.
/// N = 60: on 21 Dec the two sd-griffin-* workers' 14 same-line cycles came 0.6 to 42.2 minutes after the parent's approve (the
/// fixture's 14 refused rows; the 0.6 is review 6080's approve at 17:34:50.7 to the ui worker's review at 17:35:27.9); an hour
/// takes all 14 with room, and a piece really started more than an hour after its parent's approve is reviewed freely.
/// WHAT IT RESOLVES, as kor_review's select() would: --repo-root, else the folder the step runs in (cd, pushd, Set-Location and
/// literal variables, the role guard's ShellWalk); --shas (each sha), --piece BASE..TIP (its first-parent non-merge commits), a range
/// X..Y, one sha, or the default (@{upstream}..HEAD, else HEAD --not --remotes). The commits it would review are those whose newest
/// verdict is not 'approve' (with --again, all of them), plus the commit a `git commit` (or `git -C &lt;dir&gt; commit`) earlier in the
/// same command, in the review's repo, is about to make - the hook runs before the command (review 6176). Its parent is today's HEAD;
/// when that first commit step is `--amend`, HEAD~1 (the amended commit's parent; a later amend after a plain commit amends the
/// command's own commit, so HEAD stays). --per-commit reviews the same commits, so it is judged the same way.
/// ALWAYS ALLOWED: a commit to review whose newest verdict is 'changes' (a re-review after 'changes'); a parent on another line
/// (reachable from a ref other than this branch and its own copy on a remote, e.g. develop for a branch's first commit, or another
/// worker's branch). The upstream counts as this branch's line only when it is that copy (refs/remotes/&lt;remote&gt;/&lt;this branch's
/// name&gt;): a branch made with `git worktree add -b X origin/develop` tracks origin/develop, which is another line. Also allowed: a
/// parent this session's own transcript did not commit (<see cref="MadeHere"/>, D9 GA 27 Dec: the lead and its in-process workers
/// carry one Claude-Session trailer); with no transcript to read, a parent whose Claude-Session trailer is not proved the
/// commit's (D9 W15b, the lead's case 26 Dec 22:1x: 1c8d9f5, worker FE's,
/// approve 7019, under the lead's own range - two different trailers, or one side with none; the commit this command makes takes
/// its trailer from its own -m / -F message; two commits with no trailer are still one line's, as before, so the 21 Dec per-commit
/// cycles stay refused); a review that is the fix for a 'changes' episode of the same session (<see cref="ChangesEpisode"/>:
/// 22226, 22331); an approve older than N minutes; the override
/// <see cref="OverrideVar"/>="&lt;a reason of at least 8 words&gt;" in front of the command or set earlier in it (kor_review never reads
/// it; the allow is logged as 'R5 OVERRIDE (allowed)' only when R5 would have refused, else nothing is logged); and a git or DB
/// failure (allowed, and the hook error log says why - with an override too, never logged as an override).
/// DOES NOT SEE: row 2050's session filter (a Claude session's review takes only its own commits): the whole range is judged, so in a
/// shared checkout another lane's commit can be the one whose parent is checked; a lane whose commits carry no Claude-Session trailer
/// on a branch other lanes also commit to (Framework main) - another lane's fresh approve there counts as this line's; the same on
/// develop (or main) tracking its same-named remote: another worker's approved tip pushed to origin/develop within N minutes is
/// this line's, so a first review after pulling it is refused (KNOWN MISS, tested as such); a review run
/// from a script, behind a wrapper other than `timeout N` (one inside ( ) or { } is read), or with its folder built at run time.
/// SAME-CLASS MISS: `review --per-commit` (or --max) over a ten-commit range is ten reviewer sessions in one command, and R5 judges
/// only the parents outside the range, so it allows it.
/// THE THIRD REVIEW (D9 GA item 4, 27 Dec; #164099): a review with commits to review on a branch line that has had two DISTINCT
/// 'changes' reviewer sessions since its last approve (or the lead's last logged decision) is refused as
/// <see cref="ThirdReviewRule"/>, naming them, telling the session to report a DECISION to its lead - a re-review after 'changes'
/// included; <see cref="DecisionVar"/>="&lt;the lead's decision, 8+ words&gt;" lets it run and is logged as <see cref="DecisionRule"/>
/// (<see cref="ThirdReview"/> states the line, the count and what it does not see).
/// </summary>
public static partial class CommitProofGuard
{
    public const int OnceMinutes = 60;
    public const string OverrideVar = "KOR_REVIEW_AGAIN_BECAUSE";
    public const int OverrideWords = 8;
    public const string OnceRule = "R5 ONE REVIEW PER RANGE";
    public const string OverrideRule = "R5 OVERRIDE (allowed)";

    /// <summary>What R5 reads: git in a folder (null = it failed), the board's newest verdicts, and the clock; and what R4 reads (row
    /// 10824): whether a folder is in a shared main checkout (null = <see cref="BashGuard.SharedCheckout"/>, the disk). Tests fake them.
    /// D9 GA: <paramref name="ShellCalls"/> = the calling session's OWN transcript's shell calls from a time on (null = none to read).</summary>
    public sealed record ReviewWorld(Func<string, string[], string?> Git, BoardTimeGuard.BoardReader Board, Func<DateTimeOffset> Now,
        Func<string?, bool>? Shared = null, Func<string?>? ReviewScript = null,
        Func<DateTimeOffset, IReadOnlyList<TurnCapture.ToolCall>?>? ShellCalls = null)
    {
        public static ReviewWorld Live(BoardTimeGuard.BoardReader? board = null, string? transcript = null) =>
            new((dir, args) => Capture.Git.Run(dir, TimeSpan.FromSeconds(5), args), board ?? BoardTimeGuard.ReadBoard, () => DateTimeOffset.UtcNow,
                ShellCalls: string.IsNullOrEmpty(transcript) ? null : since => TurnCapture.ShellCallsSince(transcript, since));
    }

    /// <summary>R5's answer: a refusal, an allowed override (its reason), or neither; and (D9 GA) a lead's decision that let a third
    /// review run (to be logged as <see cref="DecisionRule"/>, its text opening with the line it holds for). A failure to read
    /// throws (the caller logs and allows).</summary>
    public sealed record Once(Refusal? Refusal, string? Override, string? Decision = null);

    // ---- D9 GA item 4: the third review after two 'changes' ------------------------------------------------------------------
    public const string ThirdReviewRule = "R5 THIRD REVIEW AFTER TWO CHANGES";
    public const string DecisionRule = "R5 LEAD DECISION (allowed)";
    public const string DecisionVar = "KOR_REVIEW_LEAD_DECISION";
    /// <summary>The 'changes' reviewer sessions a branch line may have since its last approve: one review, one re-review (#164099;
    /// worker FD's 11 rounds, about 11 USD, 26-27 Dec: oversight.Review 7046-7256, ten 'changes' sessions on one line).</summary>
    public const int ChangesSessions = 2;
    /// <summary>How far back the line's reviews are read (its commits by committer date, and the Review rows).</summary>
    public const int CapDays = 7;

    // review 6176: its own timeout, not the other partial file's T (static initialisers across partial files have no set order)
    private static readonly TimeSpan OnceT = TimeSpan.FromSeconds(1);
    private const string ReviewEnv = @"\A\s*(?:(?:export\s+)?[A-Za-z_]\w*=(?:""[^""]*""|'[^']*'|\S*)\s+)*(?:timeout\s+\S+\s+)?";
    private const string ReviewPython = ReviewEnv + @"(?:\S*[/\\])?(?:python[\w.]*|py)(?:\s+-\S+)*\s+";
    // the override only as an assignment: a step of its own, or in the env prefix of the review step itself - never quoted text
    // inside another step (a commit message naming it)
    private static Regex VarSet(string name) => new(@"\A\s*(?:[A-Za-z_]\w*=(?:""[^""]*""|'[^']*'|\S*)\s+)*(?:export\s+)?\$?(?:env:)?"
        + name + @"\s*=\s*(?:""(?<v>[^""]*)""|'(?<v>[^']*)'|(?<v>\S*))", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, OnceT);
    private static readonly Regex OverrideSet = VarSet(OverrideVar);
    private static readonly Regex DecisionSet = VarSet(DecisionVar);
    private static readonly Regex Sha = new(@"\A[0-9a-f]{40}\z", RegexOptions.CultureInvariant, OnceT);

    /// <summary>The commit a `git commit` earlier in the same command is about to make: the hook runs before the command, so it is
    /// not in git yet (review 6176's BLOCKING finding: `git commit ... &amp;&amp; kor_review.py review` was 13 of the 14 replay refusals).</summary>
    private const string Coming = "0000000000000000000000000000000000000000";

    /// <summary>A git commit earlier in the command: the folder it commits in (git -C applied) and whether it is `--amend`.</summary>
    private sealed record CommitAt(string? Dir, bool Amend, string Session = "");

    /// <summary>One review step: the folder it runs in, the git commits that come before it in the command, and the override assigned
    /// before it or in its own env prefix (null = none).</summary>
    private sealed record ReviewAt(Step Step, string? Dir, List<CommitAt> Commits, string? Override, string? Decision = null);

    private static int WordCount(string? s) => s is null ? 0 : s.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;

    /// <summary>R5 for a Bash / PowerShell command; null when no kor_review is named in it. The override is returned (to be logged)
    /// only when R5 would have refused without it; so is a lead's decision (D9 GA), only when the third-review cap would have.</summary>
    public static Once? ReviewOnce(string tool, string command, string? cwd, ReviewWorld world)
    {
        if (tool is not ("Bash" or "PowerShell") || !command.Contains("kor_review", StringComparison.OrdinalIgnoreCase)) return null;
        foreach (var r in ReviewSteps(command, tool, cwd, 0, new List<CommitAt>(), null, null))
        {
            var found = Judge(r, world, out var decided);
            if (found is { Rule: ThirdReviewRule } cap)
                return new(new(ThirdReviewRule, cap.Why + (r.Decision is null ? "" : $" ({DecisionVar} holds {WordCount(r.Decision)} word(s); it needs at least {OverrideWords}.)")), null);
            if (found is null)
            {
                if (decided is not null) return new(null, null, decided);
                continue;
            }
            var words = WordCount(r.Override);
            if (words >= OverrideWords) return new(null, r.Override, decided);
            return new(new(OnceRule, found.Why + (r.Override is null ? "" : $" ({OverrideVar} holds {words} word(s); it needs at least {OverrideWords}.)")), null);
        }
        return new(null, null);
    }

    /// <summary>Each review step in order: top-level steps, and those inside ( ) or { } (the 21 Dec composer worker ran
    /// `git commit ... &amp;&amp; (python ... review &gt; f 2&gt;&amp;1; echo ...)` four times). <paramref name="commits"/> collects the folders of
    /// the git commits met so far; <paramref name="set"/> the override assigned so far.</summary>
    private static IEnumerable<ReviewAt> ReviewSteps(string command, string tool, string? cwd, int depth, List<CommitAt> commits, string? set, string? decisionSet)
    {
        foreach (var s in Steps(command, tool))
        {
            var dir = DirAt(command, s.Start, tool, cwd);
            var assigned = OverrideSet.Match(s.Text) is { Success: true } m ? m.Groups["v"].Value.Trim() : null;
            var decision = DecisionSet.Match(s.Text) is { Success: true } dm ? dm.Groups["v"].Value.Trim() : null;
            if (Review.IsMatch(s.Text))
                yield return new(s, dir, commits.ToList(), assigned ?? set, decision ?? decisionSet);
            else if (depth < 3 && s.Text.Length > 2 && s.Text[0] is '(' or '{' && s.Text.Contains("kor_review", StringComparison.OrdinalIgnoreCase))
            {
                var inner = s.Text[1..].TrimEnd();
                if (inner.EndsWith(s.Text[0] == '(' ? ')' : '}')) inner = inner[..^1];
                foreach (var x in ReviewSteps(inner, tool, dir, depth + 1, commits, set, decisionSet)) yield return x;
            }
            if (Commit.IsMatch(s.Text)) commits.Add(new(Place(command, s, tool, cwd), s.Words.Contains("--amend"), MessageSession(command, s, Place(command, s, tool, cwd))));   // git -C applied
            if (assigned is not null) set = assigned;
            if (decision is not null) decisionSet = decision;
        }
    }

    /// <summary>The folder a step starting at <paramref name="start"/> runs in: the role guard's walk of what comes before it.</summary>
    private static string? DirAt(string command, int start, string tool, string? cwd) =>
        new CoordinatorRoleGuard.ShellWalk(command[..Math.Min(command.Length, start)] + "true", tool == "PowerShell" ? Shell.PowerShell : Shell.Bash, cwd)
            .Steps().LastOrDefault(x => x.Segment.Depth == 0 && !x.Assigned)?.Dir ?? cwd;

    /// <summary>The folder kor_review works in, as its select() reads it: --repo-root (against the walked folder), else the walked one.</summary>
    private static string? Root(Args a, string? walked) => a.RepoRoot is { } r ? CoordinatorRoleGuard.Resolve(r, walked) ?? r : walked;

    /// <summary>R4's folder for a top-level review step (row 10824): the same as R5's.</summary>
    private static string? ReviewFolder(string command, Step s, string tool, string? cwd) => Root(ReviewArgs(s.Words), DirAt(command, s.Start, tool, cwd));

    /// <summary>The refusal for the review step (<see cref="OnceRule"/> or <see cref="ThirdReviewRule"/>), or null (allow); and the
    /// lead's decision when it is what let the third review through. Throws when git or the board cannot be read for R5's own
    /// per-commit test (the third-review cap fails open on its own).</summary>
    private static Refusal? Judge(ReviewAt at, ReviewWorld w, out string? decided)
    {
        decided = null;
        var a = ReviewArgs(at.Step.Words);
        var dir = Root(a, at.Dir);
        if (dir is null || !Directory.Exists(dir)) throw new InvalidOperationException($"R5: the review's folder is unknown or missing ({dir ?? "-"})");
        string G(params string[] args) => w.Git(dir, args) ?? throw new InvalidOperationException($"R5: git {string.Join(' ', args)} failed in {dir}");
        var common = G("rev-parse", "--path-format=absolute", "--git-common-dir").Trim().Replace('\\', '/').TrimEnd('/');
        var repo = Path.GetFileName(common) == ".git" ? Path.GetFileName(Path.GetDirectoryName(common)!) : Path.GetFileName(common);
        var upstream = w.Git(dir, new[] { "rev-parse", "--symbolic-full-name", "@{upstream}" })?.Trim();
        List<string> Lines(string s) => s.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        List<string> shas;
        if (a.Piece is { } piece) shas = Lines(G("rev-list", "--reverse", "--first-parent", "--no-merges", piece));
        else if (a.Shas.Count > 0) shas = a.Shas.Select(s => G("rev-parse", "--verify", "--quiet", s + "^{commit}").Trim()).Distinct().ToList();
        else if (a.Range is { } range) shas = range.Contains("..") ? Lines(G("rev-list", "--reverse", range)) : new() { G("rev-parse", "--verify", "--quiet", range + "^{commit}").Trim() };
        else shas = string.IsNullOrEmpty(upstream) ? Lines(G("rev-list", "--reverse", "HEAD", "--not", "--remotes")) : Lines(G("rev-list", "--reverse", "@{upstream}..HEAD"));
        shas = shas.Select(s => s.ToLowerInvariant()).Where(s => Sha.IsMatch(s)).ToList();
        var parent = shas.Count == 0 ? new Dictionary<string, string>()
            : Lines(G(new[] { "rev-list", "--no-walk", "--parents" }.Concat(shas).ToArray()))
                .Select(l => l.Split(' ')).Where(p => p.Length > 1).ToDictionary(p => p[0].ToLowerInvariant(), p => p[1].ToLowerInvariant());
        // a git commit in this repo earlier in the command makes a commit the review will take (the default range, or a range to
        // HEAD): it is pending and its parent is today's HEAD - HEAD~1 when that first commit amends HEAD (no HEAD~1: a root commit
        // amended, nothing to judge)
        var toHead = a.Piece is null && a.Shas.Count == 0 && (a.Range is null || Regex.IsMatch(a.Range, @"\.\.(?:HEAD)?\z", RegexOptions.None, OnceT));
        if (toHead && at.Commits.FirstOrDefault(c => SameRepo(c.Dir, dir)) is { } first
            && (first.Amend ? w.Git(dir, new[] { "rev-parse", "--verify", "--quiet", "HEAD~1" }) : G("rev-parse", "HEAD"))?.Trim().ToLowerInvariant() is { Length: > 0 } p0)
        {
            parent[Coming] = p0;
            shas.Add(Coming);
        }
        if (shas.Count == 0) return null;
        var now = Newest(repo, shas.Concat(parent.Values).Distinct().ToList(), w.Board);
        string? Verdict(string s) => now.TryGetValue(s, out var v) ? v.Verdict : null;
        var pending = shas.Where(s => a.Again || Verdict(s) != "approve").ToList();
        if (pending.Count == 0) return null;   // nothing to review
        // D9 GA item 4: a third review after two 'changes' sessions on this line is the lead's decision, not another round
        if (ThirdReview(dir, repo, upstream, w) is { } line)
        {
            if (WordCount(at.Decision) < OverrideWords) return new(ThirdReviewRule, line.Why);
            decided = $"line {line.Key}: {at.Decision}";
        }
        if (pending.Any(s => Verdict(s) == "changes")) return null;   // a re-review after 'changes'
        var since = w.Now() - TimeSpan.FromMinutes(OnceMinutes);
        foreach (var s in pending)
        {
            if (!parent.TryGetValue(s, out var p) || pending.Contains(p) || !now.TryGetValue(p, out var pv) || pv.Verdict != "approve" || pv.At < since) continue;
            if (OtherLine(dir, p, upstream, w) is not null) continue;
            var ts = s == Coming ? at.Commits.First(c => SameRepo(c.Dir, dir)).Session : Trailer(dir, s, w);
            // D9 GA: one session = this session's own transcript ran the commit that made the parent (lead and in-process workers
            // share one Claude-Session trailer, FD's report); with no transcript to read, the trailers as before (D9 W15b)
            var own = MadeHere(dir, p, w);
            if (own == false) continue;
            if (own is null && !ts.Equals(Trailer(dir, p, w), StringComparison.Ordinal)) continue;   // not proved one session
            if (ChangesEpisode(repo, ts, p, pv.At, w) is not null) continue;
            var ago = (w.Now() - pv.At).TotalMinutes;
            return new(OnceRule, $"{(s == Coming ? "the commit this command makes" : s[..10])}'s parent {p[..10]} on this branch line got an 'approve' {ago.ToString("0", CultureInfo.InvariantCulture)} min ago "
                   + $"(oversight.Review {pv.Id}), so this is a review per commit (#133805, #132094). One kor_review over the whole unpushed range, "
                   + $"once, before push: keep committing, then review once and push. A re-review after 'changes' is always allowed. A new piece "
                   + $"that really needs its own review now: {OverrideVar}=\"<why, at least {OverrideWords} words>\" in front of the command (logged).");
        }
        return null;
    }

    /// <summary>A line that has had its two 'changes' reviews: its key (repo:ref) and the refusal's text.</summary>
    private sealed record CapHit(string Key, string Why);

    /// <summary>
    /// D9 GA item 4 (#164099; review cap, the lead's ruling 27 Dec): the branch line this review is on has had <see cref="ChangesSessions"/>
    /// or more DISTINCT reviewer sessions say 'changes' since its last all-approve session or the lead's last logged decision for it.
    /// THE LINE: the commits of the branch's last 200 reflog tips (so a rebased-away or amended commit still counts - a fix changes
    /// the shas) committed in the last <see cref="CapDays"/> days, less every commit another branch or remote holds (develop,
    /// another worker's branch); the branch's own copy on its remote stays in. A detached HEAD reads HEAD's reflog.
    /// THE COUNT: oversight.Review rows of this repo from the last <see cref="CapDays"/> days on those shas, grouped by
    /// ReviewerSession (one session writes a row per commit; a row with none is its own session): a session with any 'changes'
    /// row is a 'changes' session; one with only 'approve' rows resets the count, and so does a GuardRefusal row
    /// <see cref="DecisionRule"/> whose text opens 'line &lt;repo&gt;:&lt;ref&gt;:' (the lead's decision, set as <see cref="DecisionVar"/>).
    /// Fails open (null) when git or the board cannot be read.
    /// DOES NOT SEE: who set the decision (a worker can set it itself; it is logged under its own rule for the lead to read);
    /// reviews of the line's commits after they reached another branch or develop (they leave the line). SAME-CLASS MISS: a shared
    /// branch (Framework main, the main checkout's develop) is one line for every lane on it - two lanes' 'changes' with no
    /// approve between them refuse the third review of either (the decision lets it through).
    /// </summary>
    private static CapHit? ThirdReview(string dir, string repo, string? upstream, ReviewWorld w)
    {
        try
        {
            List<string> Lines(string? s) => (s ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
            var own = w.Git(dir, new[] { "symbolic-ref", "-q", "HEAD" })?.Trim();
            var line = string.IsNullOrEmpty(own) ? "HEAD" : own;
            if (w.Git(dir, new[] { "reflog", "show", "--format=%H", "-n", "200", line }) is not { } reflog) return null;
            var tips = Lines(reflog).Where(t => Sha.IsMatch(t.ToLowerInvariant())).Prepend("HEAD").Distinct().ToList();
            var since = w.Now() - TimeSpan.FromDays(CapDays);
            var args = new List<string> { "rev-list", "--since=" + since.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture) };
            args.AddRange(tips);
            args.Add("--not");
            const string heads = "refs/heads/", remotes = "refs/remotes/";
            if (!string.IsNullOrEmpty(own) && own.StartsWith(heads, StringComparison.Ordinal)) args.Add("--exclude=" + own[heads.Length..]);
            args.Add("--branches");
            if (OwnRemoteCopy(own, upstream)) args.Add("--exclude=" + upstream![remotes.Length..]);
            args.Add("--remotes");
            if (w.Git(dir, args.ToArray()) is not { } listed) return null;
            var shas = Lines(listed).Select(s => s.ToLowerInvariant()).Where(s => Sha.IsMatch(s)).ToHashSet(StringComparer.Ordinal);
            if (shas.Count == 0) return null;
            var key = repo + ":" + line;
            var from = since.ToUniversalTime().ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture) + " +00:00";
            var rows = w.Board("SELECT Id, Sha, Verdict, ReviewerSession, RecordedAtUtc FROM oversight.Review WHERE Repo = N'" + repo.Replace("'", "''")
                               + "' AND Verdict IN (N'approve', N'changes') AND RecordedAtUtc >= '" + from + "'")
                .Where(r => r["Sha"]?.ToString()?.Trim().ToLowerInvariant() is { } s && shas.Contains(s) && r["RecordedAtUtc"] is DateTimeOffset)
                .Select(r => (Id: Convert.ToInt32(r["Id"], CultureInfo.InvariantCulture), Verdict: r["Verdict"]?.ToString() ?? "",
                              Session: r["ReviewerSession"] is string rs && rs.Length > 0 ? rs : "row " + r["Id"], At: (DateTimeOffset)r["RecordedAtUtc"]!))
                .ToList();
            var sessions = rows.GroupBy(r => r.Session)
                .Select(g => (Session: g.Key, Changes: g.Any(r => r.Verdict == "changes"), At: g.Max(r => r.At), Lo: g.Min(r => r.Id), Hi: g.Max(r => r.Id)))
                .OrderBy(s => s.At).ToList();
            var reset = sessions.Where(s => !s.Changes).Select(s => (DateTimeOffset?)s.At).Max();
            var decisions = w.Board("SELECT MAX(RefusedAtUtc) AS At FROM oversight.GuardRefusal WHERE Guard = N'" + GuardName + "' AND [Rule] = N'" + DecisionRule
                                    + "' AND Matched LIKE N'%line " + key.Replace("'", "''").Replace("[", "[[]").Replace("%", "[%]").Replace("_", "[_]") + ":%'");
            if (decisions.FirstOrDefault()?["At"] is DateTimeOffset d && (reset is null || d > reset)) reset = d;
            var changes = sessions.Where(s => s.Changes && (reset is null || s.At > reset)).ToList();
            if (changes.Count < ChangesSessions) return null;
            var named = string.Join("; ", changes.Select(s => $"{(s.Session.Length > 8 ? s.Session[..8] : s.Session)} (oversight.Review {s.Lo}{(s.Hi > s.Lo ? "-" + s.Hi : "")}, {s.At.ToUniversalTime().ToString("dd MMM HH:mm", CultureInfo.InvariantCulture)} UTC)"));
            return new(key, $"{changes.Count} reviewer sessions said 'changes' on this branch line ({line}) since its last approve: {named}. One review, one "
                            + "re-review after 'changes', then STOP (#164099; worker FD's 11 rounds, about 11 USD, 26-27 Dec): a third review is refused. "
                            + "Report a DECISION to your lead, with the findings of those reviews. If the lead decides on another review: "
                            + $"{DecisionVar}=\"<the lead's decision, at least {OverrideWords} words>\" in front of the command (logged as '{DecisionRule}'; it "
                            + "resets the count for this line).");
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return null; }
    }

    /// <summary>The first ref holding the commit other than this branch, its own copy on a remote and remote HEADs, or null (this line
    /// only). The upstream is this line only when it is refs/remotes/&lt;remote&gt;/&lt;this branch's name&gt;: a worker branch made with
    /// `git worktree add -b X origin/develop` tracks origin/develop, and develop's tip is another line (fix round 2, item 1).</summary>
    private static string? OtherLine(string dir, string sha, string? upstream, ReviewWorld w)
    {
        var own = w.Git(dir, new[] { "symbolic-ref", "-q", "HEAD" })?.Trim();
        var refs = w.Git(dir, new[] { "for-each-ref", "--contains", sha, "--format=%(refname)", "refs/heads", "refs/remotes" })
                   ?? throw new InvalidOperationException($"R5: git for-each-ref --contains {sha[..10]} failed in {dir}");
        var ownCopy = OwnRemoteCopy(own, upstream) ? upstream : null;
        return refs.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault(r => r != own && r != ownCopy && !r.EndsWith("/HEAD", StringComparison.Ordinal));
    }

    /// <summary>True when <paramref name="upstream"/> is refs/remotes/&lt;remote&gt;/&lt;the branch's name&gt; for the branch <paramref name="own"/>.</summary>
    private static bool OwnRemoteCopy(string? own, string? upstream)
    {
        const string heads = "refs/heads/", remotes = "refs/remotes/";
        if (own is null || upstream is null || !own.StartsWith(heads, StringComparison.Ordinal) || !upstream.StartsWith(remotes, StringComparison.Ordinal)) return false;
        var rest = upstream[remotes.Length..];
        var slash = rest.IndexOf('/');
        return slash > 0 && rest[(slash + 1)..] == own[heads.Length..];
    }

    /// <summary>D9 W15b (F5.11/F5.12, 22226 and 22331): the 'changes' episode this review is the fix for, or null. A 'changes' row in
    /// the same repo whose CommitSession is the range's own (the session_... id in its Claude-Session trailer; no trailer matches a
    /// row with none, as R5's own same-session test does), recorded from <see cref="EpisodeLeadMinutes"/> minutes before the parent's
    /// approve (the same review run records them seconds apart: 6350-6353 then 6358) up to now, on another sha than the parent. Kept
    /// refused, read on the real rows 26 Dec: 23456 (no 'changes' between 6803 and the call), 23482 (none in its repo), 23485 (the
    /// only 'changes' after 6834 are another session's). Same-class misses: one session's two pieces in one repo inside the window
    /// (its first piece's 'changes' carries the second's per-commit review); every remote-session helper shares one session id.</summary>
    private static int? ChangesEpisode(string repo, string trailer, string parent, DateTimeOffset parentApproved, ReviewWorld w)
    {
        var id = Regex.Match(trailer, @"session_\w+", RegexOptions.None, OnceT) is { Success: true } m ? m.Value : "";
        var from = parentApproved - TimeSpan.FromMinutes(EpisodeLeadMinutes);
        var who = id.Length == 0 ? "(CommitSession IS NULL OR CommitSession = N'')" : "CommitSession = N'" + id.Replace("'", "''") + "'";
        var rows = w.Board("SELECT Id, Sha, Verdict, RecordedAtUtc FROM oversight.Review WHERE Repo = N'" + repo.Replace("'", "''")
                           + "' AND Verdict = N'changes' AND " + who + " AND RecordedAtUtc >= '" + from.ToUniversalTime().ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture)
                           + " +00:00' AND Sha <> '" + parent + "'");
        foreach (var r in rows)
            if (r["Verdict"]?.ToString() == "changes" && r["RecordedAtUtc"] is DateTimeOffset at && at >= from && at <= w.Now()
                && !string.Equals(r["Sha"]?.ToString()?.Trim(), parent, StringComparison.OrdinalIgnoreCase))
                return Convert.ToInt32(r["Id"], CultureInfo.InvariantCulture);
        return null;
    }

    public const int EpisodeLeadMinutes = 2;

    private static readonly Regex SessionLine = new(@"(?m)^[ \t]*Claude-Session:[ \t]*(?<v>\S+)[ \t]*\r?$", RegexOptions.CultureInvariant, OnceT);

    /// <summary>D9 W15b: the Claude-Session trailer the commit a `git commit` step makes will carry, read from its message: -m
    /// values, an -F file, or (-F -) the command's text after the step (its heredoc). "" when none is found.</summary>
    private static string MessageSession(string command, Step s, string? dir)
    {
        var w = s.Words;
        var text = new System.Text.StringBuilder();
        void FromFile(string name)
        {
            if (name == "-") text.Append(command[Math.Min(command.Length, s.Start)..]).Append('\n');
            else if (CoordinatorRoleGuard.Resolve(name, dir) is { } f && File.Exists(f))
                try { text.Append(File.ReadAllText(f)).Append('\n'); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        // -m X, -amX? no: git takes -m's value as the next word or the rest of a cluster (-qmX); --message=X, --file=X (review 7052)
        for (var i = 0; i < w.Count; i++)
        {
            var x = w[i];
            if (x.StartsWith("--message=", StringComparison.Ordinal)) { text.Append(x[10..]).Append('\n'); continue; }
            if (x.StartsWith("--file=", StringComparison.Ordinal)) { FromFile(x[7..]); continue; }
            var opt = x is "--message" ? 'm' : x is "--file" ? 'F' : '\0';
            string? rest = null;
            if (opt == '\0' && x.Length > 1 && x[0] == '-' && x[1] != '-')
                for (var k = 1; k < x.Length; k++)
                    if (x[k] is 'm' or 'F') { opt = x[k]; rest = k + 1 < x.Length ? x[(k + 1)..] : null; break; }
            if (opt == '\0') continue;
            var value = rest ?? (i + 1 < w.Count ? w[++i] : null);
            if (value is null) continue;
            if (opt == 'm') text.Append(value).Append('\n'); else FromFile(value);
        }
        var all = SessionLine.Matches(text.ToString());
        return all.Count > 0 ? all[^1].Groups["v"].Value : "";
    }

    /// <summary>D9 GA (FD's report: the lead and its in-process workers share one Claude-Session trailer): whether THIS session
    /// made <paramref name="sha"/> - its own transcript (<see cref="ReviewWorld.ShellCalls"/>; a worker's is its own subagents/
    /// file) holds a shell call that ran a committing git step naming the review's checkout (<see cref="SessionCapture.RanCommitIn"/>,
    /// FB's own-commit method, 6ca3e901) and was RUNNING when git stamped the commit: started at or before its committer time and
    /// finished at or after it (or open-ended), within <see cref="SessionCapture.OwnCommitSlack"/>. Null when there is no
    /// transcript, it cannot be read back that far, or the commit time is unknown (the caller falls back to the trailers).
    /// The checkout is named by its top folder's leaf ("Operations-ga"), and by the repo's main folder ("Operations") too.
    /// DOES NOT SEE: a commit made by a script or alias that names neither folder; a call with no start time (an old
    /// transcript line, taken as running). SAME-CLASS MISS: two of this session's calls in one checkout running at once, one
    /// committing the parent and one not - either proves it.</summary>
    private static bool? MadeHere(string dir, string sha, ReviewWorld w)
    {
        if (w.ShellCalls is null) return null;
        if (!DateTimeOffset.TryParse(w.Git(dir, new[] { "log", "-1", "--format=%cI", sha })?.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var when))
            return null;
        IReadOnlyList<TurnCapture.ToolCall>? calls;
        try { calls = w.ShellCalls(when - SessionCapture.OwnCommitSlack); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { calls = null; }
        if (calls is null) return null;
        var names = new[] { w.Git(dir, new[] { "rev-parse", "--show-toplevel" })?.Trim(), CheckoutRepo(w.Git(dir, new[] { "rev-parse", "--path-format=absolute", "--git-common-dir" })) }
            .Where(n => !string.IsNullOrEmpty(n)).Select(n => Path.GetFileName(n!.Replace('\\', '/').TrimEnd('/'))).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var slack = SessionCapture.OwnCommitSlack;
        return calls.Any(t => names.Any(n => SessionCapture.RanCommitIn(t, n))
                              && (t.StartedAt is null || t.StartedAt <= when + slack)
                              && (SessionCapture.OpenEnded(t) || t.CompletedAt >= when - slack));
    }

    /// <summary>The main folder of a repo from its common git dir (…/Operations/.git -> …/Operations).</summary>
    private static string? CheckoutRepo(string? common)
    {
        var c = common?.Trim().Replace('\\', '/').TrimEnd('/');
        return string.IsNullOrEmpty(c) ? null : Path.GetFileName(c) == ".git" ? Path.GetDirectoryName(c) : c;
    }

    private static string Trailer(string dir, string sha, ReviewWorld w) =>
        (w.Git(dir, new[] { "log", "-1", "--format=%(trailers:key=Claude-Session,valueonly,separator=%x2C)", sha }) ?? "").Trim();

    /// <summary>oversight.vw_ReviewNow's newest verdict per sha (lower case).</summary>
    private static Dictionary<string, (int Id, string Verdict, DateTimeOffset At)> Newest(string repo, List<string> shas, BoardTimeGuard.BoardReader board)
    {
        var rows = board("SELECT Id, Sha, Verdict, RecordedAtUtc FROM oversight.vw_ReviewNow WHERE Repo = N'" + repo.Replace("'", "''")
                         + "' AND Sha IN (" + string.Join(", ", shas.Select(s => "'" + s + "'")) + ")");
        var d = new Dictionary<string, (int, string, DateTimeOffset)>();
        foreach (var r in rows)
            if (r["Sha"]?.ToString()?.Trim().ToLowerInvariant() is { } s && r["RecordedAtUtc"] is DateTimeOffset at)
                d[s] = (Convert.ToInt32(r["Id"], CultureInfo.InvariantCulture), r["Verdict"]?.ToString() ?? "", at);
        return d;
    }

    private sealed record Args(string? RepoRoot, string? Piece, List<string> Shas, string? Range, bool Again);

    /// <summary>kor_review review's arguments (argparse's: --shas takes words up to the next option, comma lists split).</summary>
    private static Args ReviewArgs(List<string> words)
    {
        var at = words.FindIndex(x => x.Replace('\\', '/').EndsWith("kor_review.py", StringComparison.OrdinalIgnoreCase));
        var rest = words.Skip(at + 1).SkipWhile(x => x != "review").Skip(1).ToList();
        string? root = null, piece = null, range = null;
        var shas = new List<string>();
        var again = false;
        for (var i = 0; i < rest.Count; i++)
        {
            var x = rest[i];
            string? Value() => i + 1 < rest.Count ? rest[++i] : null;
            if (x.StartsWith("--repo-root=", StringComparison.Ordinal)) root = x[12..];
            else if (x == "--repo-root") root = Value();
            else if (x.StartsWith("--piece=", StringComparison.Ordinal)) piece = x[8..];
            else if (x == "--piece") piece = Value();
            else if (x == "--max") Value();
            else if (x == "--again") again = true;
            else if (x == "--shas")
                while (i + 1 < rest.Count && !rest[i + 1].StartsWith('-')) shas.AddRange(rest[++i].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
            else if (!x.StartsWith('-') && range is null) range = x;
        }
        return new(root, piece, shas, range, again);
    }
}
