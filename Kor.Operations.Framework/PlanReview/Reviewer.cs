using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Kor.Operations.Framework.PlanReview;

/// <summary>
/// <c>kor plan-review review &lt;file&gt; [--module M]</c> and <c>accept &lt;file&gt; --because "..."</c>, ported from
/// plan_review_guard.py's review(), accept(), prior_art(), names(), settle() and PROMPT.
/// review: a fresh <c>claude -p</c> session with no context and read-only tools (Read, Grep, Glob; max 16 turns: the prompt's 15 reads and the answer), given
/// the text, a <c>kor recall</c> of the nearest records and the guard's own bounded prior-art search (git grep over the 7
/// KOR repos' tracked files, 20 s per repo), answers (1) what already exists, (2) the cheapest way, (3) what is wrong,
/// (4) VERDICT: GO or VERDICT: CHANGE. Stored as &lt;sha&gt;.txt in the review store. A target may be reviewed again. A GO whose
/// SEARCH line says NOT DONE is settled to CHANGE (<see cref="Settle"/>). Exit: 0 GO, 3 CHANGE, 2 no verdict.
/// accept: certifies the exact reviewed text, or edited text at a target this session reviewed, with a reason of at least
/// 8 words (appends "VERDICT: GO"). DOES NOT COVER: a review in another session; a path renamed between reviews; a path
/// reused for a DIFFERENT brief (accepted on a reason alone); a cost line that is false.
/// MEND (27 Dec, #151652; Framework lanes/2026-12-27/BRIEF-MEND-CHECK.md) is one of the questions in the prompt, no check of its own: the reviewer sends back a brief that redoes a
/// whole where a part is wrong. DOES NOT: see work done without a brief, or a repo with no kor plan-review line (<see cref="Enroll.HookList"/> says which have one).
/// LOOP (29 Dec, Ian "YES!!!"; Framework docs/THE-LOOP.md) is another: a plan that changes how a program reads, measures or judges, to cure a kind of mistake,
/// names its score, pass mark, job set aside and outside check, or why the loop does not fit. DOES NOT: check that the score was run, or that the job stayed unopened.
/// APP and ALL (31 Dec, Ian 18:33; Framework lanes/2026-12-31/BRIEF-READER-NORTH-STAR.md): a fault is cured in the program and not in one job's file, from one whole
/// list; RUN wants the offline checks clean first. DOES NOT: run those checks, or see that a list the text gives is whole.
/// ONCE (as ANSWERED until 31 Dec), STOP and RUN (31 Dec, Ian #168665) are the questions that took the place of the refusals cut that day: brief boundaries, FIX ONCE,
/// FRESH HELPER, WHOLE CHECK FIRST, PRODUCT RUN lines and the plan step.
/// </summary>
public static class Reviewer
{
    public const string SearchRoot = @"C:\VIsual Studio Projects";
    public static readonly string[] SearchRepos = { "Framework", "Operations", "KOR.Drafter", "KOR.RevitTools", "NetworkOps", "KOR Inspections Bookings", "KOR Website", "StandardDetails" };
    private static readonly TimeSpan T = TimeSpan.FromSeconds(2);
    private static readonly Regex Name = new(@"`([^`\s]{4,60})`|\b([A-Za-z][A-Za-z0-9]*(?:[_\-.][A-Za-z0-9]+)+)\b|\b([A-Z][a-z0-9]+(?:[A-Z][a-z0-9]+)+)\b", RegexOptions.CultureInvariant, T);
    private static readonly HashSet<string> Common = new(StringComparer.Ordinal) { "c#", "e.g", "i.e", "kor.exe", "claude-code", "oversight.commitment", "oq.py", "board-row" };
    // The reviewer's own line on its search for existing work: at the start of a line, bold allowed; "DONE" with other words run on ("DONE except ...") is no such line.
    private static readonly Regex SearchLine = new(@"^[ \t]*(?:\*\*)?SEARCH:(?:\*\*)?[ \t]*(?:\*\*)?(?:(?<not>NOT DONE)\b(?:\*\*)?[ \t]*[-–—:,.]*[ \t]*(?<place>[^\r\n]*)|DONE\b(?:\*\*)?[ \t]*(?:[-–—.,;:(][^\r\n]*)?)\r?$",
        RegexOptions.Multiline | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, T);

    public const string Prompt = """
You are a fresh, independent second reader with no stake in this plan. A session is about to act on the
text below (a helper brief, a board row or a plan). The guard has ALREADY searched the 8 KOR repos for the text's own
names (PRIOR ART below). You may Read/Grep/Glob (at most 15 reads) to look further, but search ONE repo folder at a time
with a glob - e.g. path C:\VIsual Studio Projects\Operations\Kor.Operations.Framework, glob *.cs - NEVER the whole of
C:\VIsual Studio Projects: that tree holds worktrees, copies and build output and every search of it times out. If a
narrowed search still times out, say which folder and narrow again. Answer in at most 20 lines, bluntly:
(1) what already exists (code, tools, checks, reports, records, rows) that this duplicates or ignores - name paths.
    THE FRAMEWORK'S FIRST RULE (Ian 18 Nov: "Please dont rebuild what we already possess"): if the text builds or adds a
    command, verb, tool, gate, check, script or harness, list the existing ones of the same kind you found (e.g. the
    `takeoff` verbs in TakeoffVerbs.cs, tools/, gates already run by the pipeline) and say which one it should EXTEND. A
    search that timed out, was cut short or was not run is NOT evidence of absence: then the verdict is CHANGE - search
    first. The line before the last is exactly 'SEARCH: DONE' when you looked in every place where existing work of this
    kind would be, or 'SEARCH: NOT DONE - <the place you did not look>'. This is only about your search of the repos and
    folders for existing work: a database table or its rows (you have no access; the nearest records are below), a count, a date, a
    record or any other fact you could not check is a NOTE and does not touch this line. A text that builds or adds no code
    or database object of any kind, also no new logic in an existing one, ends with 'SEARCH: DONE', and a place not looked at is a NOTE;
    THE OFFICE'S NO-SCRIPTS RULES (Ian's records #1262: "everything in the app (.NET/C#) or the DB, never scripts";
    #133115: new checks and sweeps are C# verbs with tests in EngineeringTools.Core, no new Python): if the text puts a
    NEW check, verb, gate, sweep or route into a .py or .ps1 - a new script, or new logic added to an existing one (e.g. a
    new sub-command or pass in an existing .py) - the verdict is 'VERDICT: CHANGE - put it in C#: <the C# home>', naming the
    verb or class it belongs in (a `takeoff` verb in TakeoffVerbs.cs, a check in EngineeringTools.Core with its tests).
    Allowed (#131911): editing an existing script only to keep a live job running (a path, a flag, a bug in tonight's
    run) - that is not a new check and is not refused for this rule;
(2) the cheapest way to the same goal without cutting quality. Never yourself suggest a script (.py/.ps1) as the
    cheaper path to a new check, verb, gate or route: the cheap way is the existing C# verb to extend;
(3) what is wrong with it or its order;
    UNDOES (Ian, #133228): if it stops, delays or changes something Ian decided or work already ordered, it must name that
    and the cost; if it does not, say which;
    FAILS (Ian, #131887): the likeliest way it fails, and whether the text would show that before the expensive step;
    DELIVERABLE (Ian, #131887): what it changes in something Ian or the office receives, in one line, or "nothing";
    FAILS and DELIVERABLE are notes; only an unnamed undo of Ian's decision is CHANGE;
    MEND (Ian, every project, #151652: "We edit like a human - iteration. We don't start over from scratch every time" #151012;
    "you must first IDENTIFY the issue then identify the proper fix THEN MEND THAT" #151584): a text that changes something
    which already exists (code, a model, a document, a page, a plan, a handover) says what is wrong, what the fix is and what
    stays untouched. Ask: could the parts it does not name as wrong be kept, and only the faulty ones changed? If yes, and it
    rebuilds, rewrites or reruns the WHOLE, the verdict is 'VERDICT: CHANGE - mend it: keep <what is right>', naming what to
    keep. A reason counts only for the parts it covers: faults in two storeys are no reason to redo six. Making the thing
    afresh beside the old one ("a new model, not a mend of it") is a rebuild, not new work, and an approved plan does not
    excuse it. A whole passes when the reason covers the whole. A text that changes named parts passes even when it does not
    spell out the rest (a NOTE at most). Never ask this of new work, of a delete or of a text that only reads, checks or installs;
    LOOP (Ian, 29 Dec 2026, every KOR project; the page is Framework docs/THE-LOOP.md): ask this only of a text that changes how
    a program reads, measures or judges something, to cure a KIND of mistake. It must name four things: its SCORE (a count, X of
    Y, taken before the change), its PASS MARK (fixed before the first try), the JOB SET ASIDE (not opened until the end) and the
    OUTSIDE CHECK (Codex, or a person who did not make the fix). Named means it is in the text, or in a file the text points to
    for it. If one is missing, the verdict is 'VERDICT: CHANGE - loop: name <what is missing>', naming each one missing, and says
    that the way on is `kor loop open` (kor loop --help). It passes without them when it says in one line why the loop does not fit;
    APP (Ian, #171794: "I don't want work done JUST to produce something specific to this project"): a text that cures a fault in
    what a program reads, draws or writes says where in the program the general rule sits, and names a SECOND job it will be held
    against, with the count there before (a loop's score over several jobs is enough). A change in one job's own file passes only for
    a fact about that building (a level, a mark, a strength). Moving, shortening or skipping by hand what the program places is CHANGE,
    also when called this job's layout or listed as owed: 'VERDICT: CHANGE - app: <what the program should do, and where>';
    ALL (find everything, then fix once; Ian, #132382, #132913, #133820): a text that mends faults a run, a check or a look has shown
    gives, or makes before any mending, the ONE list of every fault the cheap checks show now, by kind, and says which it cures. What a
    stopped run refused is never that list, however many: it saw nothing past its stop. The list rests on offline checks of the later
    steps too, or their saved results if still current. One kind worked as a LOOP is such a list. Else 'VERDICT: CHANGE - all: <the
    checks to run>';
    LOOP (with its line), APP and ALL pass a typo, a crash with one cause (a run's list of refusals is not one) and a mend whose tests come from a
    finished review, which it names. Never ask them of a text that only reads, counts, looks, runs, installs, moves files or
    writes documents, nor of a new feature that cures no mistake;
    ONCE (Ian: MEND, #151652 "We edit like a human"; #166614 "Do NOT duplicate effort. Don't read the same results over and over"):
    READ ONCE, SAVE IT, USE IT; CHECK ONLY WHAT THE CHANGE TOUCHES. The verdict is 'VERDICT: CHANGE - once: <what is done twice or
    too wide, and the smaller way>' when the text: does again a reading, a run or work whose result is saved (name the file); orders
    all jobs, all sets or a whole suite to check an edit, without saying which of them the edit touches (the whole is run once, before
    an install, by the lead); sends a helper or Codex to open drawings, code or records already read, without naming where that reading
    is saved; or makes a full copy where a commit or a saved file would do. A second look on purpose, blind or by an outside reader,
    is no repeat, nor is the one run a new thing needs;
    STOP: are its cost, scope and done-when clear enough to stop on? CHANGE only if a helper could not tell when to stop;
    FOLDERS: a lead's own plan, not a helper's brief, with no line that starts 'Folders:' and names what it will change gets a NOTE asking for it;
    RUN: does each product run it orders (Revit, ETABS, SAFE) prove something nothing cheaper does? If not, CHANGE, naming that. A
    text that starts one names every offline check and replay that exists for that step (look for them in the product's tools) and
    says they came back clean on this very input, or lets the run start only once they have: else 'VERDICT: CHANGE - run: <the checks>';
(4) the last line exactly 'VERDICT: GO' if it is sound enough to act on (list smaller improvements above as NOTES - they
do not block), or 'VERDICT: CHANGE - <the change>' ONLY for a fault that would duplicate existing work, waste a run, ship a
fault or break one of the owner's recorded decisions. Do not withhold GO for refinements: an endless CHANGE costs more than
it saves.

NEAREST RECORDS (kor recall):
{recall}

PRIOR ART (the guard's own `git grep -l -i` over each repo's TRACKED files, 20 s per repo):
{prior}

THE TEXT:
{text}
""";

    public static string FormatPrompt(string recall, string prior, string text) =>
        Prompt.Replace("{recall}", recall).Replace("{prior}", prior).Replace("{text}", text);

    /// <summary>One child process: (exit code, stdout or null, stderr or null). Throws on a timeout or a start failure.</summary>
    public delegate (int Code, string? Out, string? Err) RunProcess(string exe, IReadOnlyList<string> args, string? input, string? cwd, TimeSpan timeout);

    public static (int Code, string? Out, string? Err) Run(string exe, IReadOnlyList<string> args, string? input, string? cwd, TimeSpan timeout) =>
        RunCore(exe, args, input, cwd, timeout, null);

    /// <summary><see cref="Run"/> with extra environment variables for the child only (this process's environment is untouched,
    /// so a test host's other classes never see them): the fresh reader's KOR_REVIEWER_SESSION=1.</summary>
    public static RunProcess RunWith(IReadOnlyDictionary<string, string> env) =>
        (exe, args, input, cwd, timeout) => RunCore(exe, args, input, cwd, timeout, env);

    private static (int Code, string? Out, string? Err) RunCore(string exe, IReadOnlyList<string> args, string? input, string? cwd, TimeSpan timeout,
                                                                IReadOnlyDictionary<string, string>? env)
    {
        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
            StandardOutputEncoding = new UTF8Encoding(false), StandardErrorEncoding = new UTF8Encoding(false), CreateNoWindow = true,
        };
        if (cwd is not null) psi.WorkingDirectory = cwd;
        foreach (var (k, v) in env ?? new Dictionary<string, string>()) psi.Environment[k] = v;
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("could not start " + exe);
        var so = p.StandardOutput.ReadToEndAsync();
        var se = p.StandardError.ReadToEndAsync();
        using (var stdin = new StreamWriter(p.StandardInput.BaseStream, new UTF8Encoding(false))) { if (input is not null) stdin.Write(input); }
        if (!p.WaitForExit((int)timeout.TotalMilliseconds))
        {
            try { p.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            throw new TimeoutException($"Command '{exe}' timed out after {timeout.TotalSeconds:0} seconds");
        }
        p.WaitForExit();
        return (p.ExitCode, so.Result, se.Result);
    }

    /// <summary>names(): the code-like names a text uses, first seen first, at most <paramref name="cap"/>.</summary>
    public static List<string> Names(string text, int cap = 8)
    {
        var out_ = new List<string>();
        foreach (Match m in Name.Matches(text))
        {
            var g = m.Groups.Values.Skip(1).First(x => x.Success).Value.Trim('.');
            if (g.Length >= 4 && !Common.Contains(g.ToLowerInvariant()) && !g.Replace(".", "").All(char.IsDigit)
                && !out_.Any(x => x.ToLowerInvariant() == g.ToLowerInvariant()))
                out_.Add(g);
            if (out_.Count >= cap) break;
        }
        return out_;
    }

    /// <summary>prior_art(): per repo, the tracked files holding any of the text's names (git grep -l -i -F).</summary>
    public static string PriorArt(string text, string root = SearchRoot, IReadOnlyList<string>? repos = null, int perRepo = 12, int timeoutSeconds = 20, RunProcess? run = null)
    {
        run ??= Run;
        var ns = Names(text);
        if (ns.Count == 0) return "(the text names no code-like identifiers to search for)";
        var lines = new List<string> { "names searched: " + string.Join(", ", ns) };
        foreach (var r in repos ?? SearchRepos)
        {
            var d = Path.Combine(root, r);
            if (!Directory.Exists(Path.Combine(d, ".git")) && !File.Exists(Path.Combine(d, ".git"))) continue;
            var args = new List<string> { "-C", d, "grep", "-l", "-i", "-F" };
            foreach (var n in ns) { args.Add("-e"); args.Add(n); }
            try
            {
                var (code, so, _) = run("git", args, null, null, TimeSpan.FromSeconds(timeoutSeconds));
                var files = code == 0 ? (so ?? "").Split('\n').Where(f => f.Length > 0).ToList() : new List<string>();
                lines.Add(files.Count > 0
                    ? $"{r}: " + string.Join(", ", files.Take(perRepo)) + (files.Count > perRepo ? $" (+{files.Count - perRepo} more)" : "")
                    : $"{r}: none");
            }
            catch (TimeoutException) { lines.Add($"{r}: git grep did not finish in {timeoutSeconds} s - search this repo yourself, by folder"); }
        }
        return string.Join("\n", lines);
    }

    /// <summary>settle(): the reviewer's last SEARCH line decides, not its prose. GO with NOT DONE becomes CHANGE naming the place it gave; GO with DONE
    /// stays GO whatever stands above it; GO with no such line stands, and one line says it was left out (until 30 Dec prose with no section marks failed closed).
    /// COVERS: a GO whose reviewer says its search for existing work was not finished. DOES NOT COVER: whether that word is true, a building plan the reviewer
    /// takes for one that builds nothing (the prompt asks no finished search of that), or a CHANGE (left as it is).
    /// Same-class fault it would miss: a search that timed out, or skipped a repo, under a line that says DONE.</summary>
    public static string Settle(string output)
    {
        if (LastVerdict(output) != "GO") return output;
        if (SearchLine.Matches(output) is not { Count: > 0 } lines)
            return output.TrimEnd() + "\n\nSEARCH LINE LEFT OUT by the reviewer; its verdict stands.\n";
        if (!lines[^1].Groups["not"].Success) return output;
        var place = lines[^1].Groups["place"].Value.Trim(' ', '\t', '*');
        if (place.Length == 0) place = "the place was not named";
        return output.TrimEnd() + $"\n\nSETTLED BY THE GUARD: the answer says 'SEARCH: NOT DONE - {place}' about its own search, so absence of existing " +
               $"work is unproven.\nVERDICT: CHANGE - finish the search for existing work ({place}), then " +
               "kor plan-review accept <path> --because \"<what was changed, in at least 8 words>\"\n";
    }

    public static string? LastVerdict(string output) =>
        Board.BoardReview.Verdict.Matches(output) is { Count: > 0 } m ? m[^1].Groups[1].Value.ToUpperInvariant() : null;

    /// <summary>The claude to start: npm's claude.exe under %APPDATA% (never claude.cmd: cmd.exe cuts a multi-line argument),
    /// else claude on PATH.</summary>
    public static string ClaudeExe()
    {
        var exe = Environment.ExpandEnvironmentVariables(@"%APPDATA%\npm\node_modules\@anthropic-ai\claude-code\bin\claude.exe");
        if (File.Exists(exe)) return exe;
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
            foreach (var n in new[] { "claude.exe", "claude" })
                if (dir.Length > 0 && File.Exists(Path.Combine(dir, n))) return Path.Combine(dir, n);
        return "claude";
    }

    public static readonly string[] ReviewerArgs = { "-p", "--disallowedTools", "Bash,Edit,Write,Agent,WebFetch,WebSearch,NotebookEdit",
        "--allowedTools", "Read", "Grep", "Glob", "--add-dir", SearchRoot, "--permission-mode", "dontAsk", "--max-turns", "16" };

    /// <summary>review(): exit 0 GO, 3 CHANGE, 2 no verdict.</summary>
    public static int Review(string path, string module, TextWriter output, string korExe, RunProcess? run = null, Func<string, string>? prior = null)
    {
        run ??= Run;
        var text = Py.ReadText(path);
        string recall;
        try { recall = run(korExe, new[] { "recall", "--module", module, Py.Head(Py.Collapse(text), 400), "--budget", "2500" }, null, null, TimeSpan.FromSeconds(120)).Out ?? ""; }
        catch (Exception e) when (e is not OutOfMemoryException) { recall = $"(recall failed: {e.Message})"; }
        string outText;
        try
        {
            string priorText;
            try { priorText = (prior ?? (t => PriorArt(t, run: run)))(text); }
            catch (Exception e) when (e is not OutOfMemoryException) { priorText = $"(the guard's search failed: {e.Message} - search by folder yourself)"; }
            var r = run(ClaudeExe(), ReviewerArgs, FormatPrompt(Py.Head(recall, 12000), Py.Head(priorText, 6000), text), ReviewStore.Directory_(), TimeSpan.FromSeconds(600));
            outText = string.IsNullOrEmpty(r.Out) ? $"(reviewer gave no output; exit {r.Code}; stderr: {Tail(r.Err ?? "", 800)})" : r.Out;
        }
        catch (Exception e) when (e is not OutOfMemoryException) { outText = $"(reviewer failed: {e.Message})"; }
        outText = Settle(outText);
        var verdict = LastVerdict(outText);
        var reviewFile = ReviewStore.ReviewFile(text);
        output.WriteLine(outText);
        if (verdict is null && ReviewStore.StoredVerdict(text) is { } held)   // a review that did not finish takes no verdict away
        {
            output.WriteLine($"\nno verdict this time; the stored {held} stands: {reviewFile}");
            return 2;
        }
        File.WriteAllText(reviewFile, outText, new UTF8Encoding(false));
        output.WriteLine($"\nreview stored: {reviewFile}");
        if (verdict is null) return 2;
        ReviewStore.CompletedReview(path, new JsonObject { ["review_file"] = reviewFile, ["verdict"] = verdict });
        if (verdict == "CHANGE")
            output.WriteLine($"Next: apply the changes, then {ReviewStore.AcceptStep(path)}.");
        return verdict == "GO" ? 0 : 3;
    }

    private static string Tail(string s, int n) => s.Length <= n ? s : s[^n..];

    /// <summary>accept(): 0 accepted, 2 refused (no completed review of this text or target, or a reason under 8 words).
    /// The Python's guard_log.record call here wrote nothing (its payload {} has no hook_event_name), so none is made.</summary>
    public static int Accept(string path, string? because, TextWriter output)
    {
        var text = Py.ReadText(path);
        var reviewFile = ReviewStore.ReviewFile(text);
        var reviewed = File.Exists(reviewFile) && Board.BoardReview.Verdict.IsMatch(Py.ReadText(reviewFile));
        var earlier = reviewed ? null : ReviewStore.CompletedReview(path);
        if (!reviewed && earlier is null)
        {
            output.WriteLine("refused: no completed review of this exact text or this target in this session - run `review` first");
            return 2;
        }
        if (Py.Split(because).Length < 8)
        {
            output.WriteLine("refused: --because needs the reason in at least 8 words");
            return 2;
        }
        var add = new StringBuilder();
        if (earlier is not null)
            add.Append($"\n\nACCEPTED EDITED TEXT AT THE SAME TARGET IN THIS SESSION. Earlier {earlier["verdict"]} review: {earlier["review_file"]}\n");
        add.Append($"\n\nACCEPTED OVER THE REMAINING POINTS BY THE SESSION: {because}\nVERDICT: GO\n");
        File.AppendAllText(reviewFile, add.ToString(), new UTF8Encoding(false));
        output.WriteLine("accepted; the reason is in " + reviewFile);
        return 0;
    }
}
