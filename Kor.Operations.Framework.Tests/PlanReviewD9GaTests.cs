using System.Text;
using System.Text.Json;
using Kor.Operations.Framework.Board;
using Kor.Operations.Framework.Capture;
using Kor.Operations.Framework.PlanReview;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// A prompt that hands over a brief: 'your brief is &lt;file&gt;' passes on that one file's GO (<see cref="ReviewStore.DesignatedBrief"/>; D9 F1.1
/// and GA item 1, 26-27 Dec). COMPARES: allow/deny of PlanReviewGate.Decide with a temporary review store, and which file is the brief.
/// DOES NOT COMPARE: the hook's logging. ACCEPTED GAP (31 Dec, #168665): a prompt that names a passed brief may add work of its own.
/// SAME-CLASS FAULT IT WOULD MISS: a brief pointer whose file is on the next line designates none (refused, not wrongly allowed).
/// Runs in the LiveDb collection because it sets PLAN_REVIEW_DIR (process-wide).
/// </summary>
[Collection(LiveDb.Name)]
public sealed class PlanReviewD9GaTests : IDisposable
{
    private readonly string _store;
    private readonly string _dir;
    private readonly string? _oldStore = Environment.GetEnvironmentVariable("PLAN_REVIEW_DIR");
    private readonly string? _oldSession = Environment.GetEnvironmentVariable("CLAUDE_CODE_SESSION_ID");

    public PlanReviewD9GaTests()
    {
        _store = Path.Combine(Path.GetTempPath(), "plan-review-d9ga-" + Guid.NewGuid().ToString("N"));
        _dir = Path.Combine(_store, "lane");
        Directory.CreateDirectory(_dir);
        Environment.SetEnvironmentVariable("PLAN_REVIEW_DIR", _store);
        Environment.SetEnvironmentVariable("CLAUDE_CODE_SESSION_ID", null);
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("PLAN_REVIEW_DIR", _oldStore);
        Environment.SetEnvironmentVariable("CLAUDE_CODE_SESSION_ID", _oldSession);
        try { Directory.Delete(_store, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static JsonElement J(object o) => JsonSerializer.SerializeToElement(o);
    private void Verdict(string text, string v) => File.WriteAllText(Path.Combine(_store, BoardReview.TextSha(text) + ".txt"), $"(1) ...\nVERDICT: {v}\n", new UTF8Encoding(false));
    private void Go(string text) => Verdict(text, "GO");

    private string Brief(string name, string text, string? verdict = "GO")
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllText(path, text, new UTF8Encoding(false));
        if (verdict is not null) Verdict(Py.ReadText(path), verdict);
        return path;
    }

    private string? Why(string prompt) =>
        PlanReviewGate.Decide(J(new { tool_name = "Agent", tool_input = new { description = "ga", prompt, subagent_type = "general-purpose" }, cwd = _dir }));

    private const string Bounds = "Cost: 1) 90 minutes at most (an estimate, not measured); 2) 0 Revit runs; 3) 1 kor_review (about $0.3-0.6).\n" +
                                  "Scope, counted: 3 items.\nProgress: one line per item (item, X of 3, minutes to done) in PROGRESS-X.md.\n";

    [Fact]
    public void Item1_TheGoIsTheOneFileThePromptCallsItsBrief()
    {
        var old = Brief("GO-OLD.md", "# BRIEF - old\nServes: IAN'S PLAN item 6 (row 9657).\n" + Bounds);
        var fresh = Brief("NEW.md", "# BRIEF - new\nServes: IAN'S PLAN item 6 (row 9657).\n" + Bounds + "Also the new part.\n", verdict: null);
        // review 7143's case: the brief named is unreviewed, another GO'd file is named as background
        Assert.NotNull(Why($"Your brief is {fresh} (not reviewed yet); background: {old}."));
        Assert.NotNull(Why($"Background: {old}. Your brief is {fresh}."));
        Assert.Equal(fresh, ReviewStore.DesignatedBrief($"Your brief is {fresh}; background: {old}.", _dir)!.Path);
        Assert.Equal(old, ReviewStore.DesignatedBrief($"Read {old} whole and carry it out. It is your full brief.", _dir)!.Path);
        // a pointer whose file does not exist designates none (another GO'd file named later lends nothing)
        Assert.Null(ReviewStore.DesignatedBrief($"Your brief is {Path.Combine(_dir, "MISSING.md")}; background: {old}.", _dir));
        Assert.NotNull(Why($"Your brief is {Path.Combine(_dir, "MISSING.md")}; background: {old}."));
        // MustAllow: once the named brief holds a GO, it passes on that GO (and the old file stays background)
        Go(Py.ReadText(fresh));
        Assert.Null(Why($"Your brief is {fresh} (plan review GO); background: {old}."));
        Assert.Null(Why($"Your brief is {old}."));
    }

    /// <summary>D9 F1.1's real launches (part A 22650, 22203, 22646), re-cut: the brief's file with / or \\, named before or after the pointer, or relative.</summary>
    [Fact]
    public void F1_1_ALaunchThatHandsOverAGoBriefRidesOnItsGo()
    {
        var fx = Brief("GO-FX.txt", "# BRIEF - FX\n" + Bounds).Replace('\\', '/');
        var launch = $"Your brief, accepted by plan review, is {fx}. Read it whole and carry it out exactly.\nGoal: branch fin-r17-fx holds origin/develop 9500eb41.\nBudget: 120 minutes.";
        Assert.Null(Why(launch));
        Assert.Null(Why("You are a temporary fix worker. Your whole brief, already plan-reviewed GO, is the file GO-FX.txt; its reviewer's notes, also binding, are NOTES-A.md in the same folder."));
        Assert.Null(Why($"Read {fx} whole, and carry it out exactly. It is your full brief."));
        Assert.NotNull(Why(launch.Replace("Your brief, accepted by plan review, is", "See")));   // named without 'your brief': lends no GO
        File.AppendAllText(fx, "Edited after its GO.\n");
        var why = Why(launch);
        Assert.Contains("GO-FX.txt has not been reviewed by a fresh second reader", why);
        Assert.Contains("kor plan-review review \"", why);
        var change = Brief("GO-CH.txt", "# BRIEF - CH\n" + Bounds, verdict: "CHANGE");
        why = Why($"Your brief is {change}.");
        Assert.Contains($"said CHANGE on {change}", why);
        Assert.Contains($"kor plan-review accept \"{change}\" --because", why);
    }
}

/// <summary>
/// A lead's own change needs Ian's ok to the session's list (<see cref="PlanReviewGate.DecideLead"/>; Ian, 1 Jan, #171943). COMPARES: refused or allowed, for each
/// writing form, free path and commit, on stand-in facts; then the hook itself with a transcript and a review store of its own.
/// DOES NOT COMPARE: the wording of the refusal; the time a call takes. SAME-CLASS FAULT IT WOULD MISS: a writing form not named here.
/// Every free or allowed case stands beside one that is refused, so none passes with the rule taken out.
/// </summary>
[Collection(LiveDb.Name)]
public sealed class PlanReviewLeadTests : IDisposable
{
    private const string Repo = @"C:\VIsual Studio Projects\Operations";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "plan-review-lead-" + Guid.NewGuid().ToString("N"));
    private readonly string? _oldStore = Environment.GetEnvironmentVariable("PLAN_REVIEW_DIR");

    public PlanReviewLeadTests()
    {
        Directory.CreateDirectory(_dir);
        Environment.SetEnvironmentVariable("PLAN_REVIEW_DIR", _dir);
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("PLAN_REVIEW_DIR", _oldStore);
        try { Directory.Delete(_dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static bool Refused(string tool, string what, string said = "fix it", bool ok = false, string? agent = null,
                                string[]? staged = null, string cwd = Repo, string? ignored = null)
    {
        var facts = new PlanReviewGate.Facts(p => (p + "\\").StartsWith(Repo + "\\", StringComparison.OrdinalIgnoreCase) ? Repo : null,
            (_, rels) => rels.Where(r => r == ignored).ToHashSet(),
            _ => new JobList.Standing(said, true, ok), _ => staged);
        var input = tool is "Bash" or "PowerShell" ? (object)new { command = what } : tool == "NotebookEdit" ? new { notebook_path = what } : new { file_path = what };
        return PlanReviewGate.DecideLead(JsonSerializer.SerializeToElement(new { session_id = "s", cwd, tool_name = tool, tool_input = input, agent_id = agent }), facts) is not null;
    }

    [Theory]
    [InlineData("Edit", "docs/a.md")]
    [InlineData("Write", @"C:\VIsual Studio Projects\Operations\docs\a.md")]
    [InlineData("MultiEdit", "docs/a.md")]
    [InlineData("NotebookEdit", "docs/a.ipynb")]
    [InlineData("Bash", "sed -i 's/a/b/' docs/a.md")]
    [InlineData("Bash", "sed -Ei -e 's/a/b/' docs/a.md")]
    [InlineData("Bash", "grep -rl x docs | xargs sed -i 's/a/b/'")]
    [InlineData("Bash", "sed -bi 's/a/b/' docs/a.md")]
    [InlineData("Bash", "perl -0pi -e 's/a/b/' docs/a.md")]
    [InlineData("Bash", "perl -gpi -e 's/a/b/' docs/a.md")]
    [InlineData("PowerShell", "Git commit -m x")]
    [InlineData("Bash", "cat > docs/a.md <<'EOF'\nx\nEOF")]
    [InlineData("Bash", "echo x >> \"docs/a.md\"")]
    [InlineData("Bash", "ls | tee -a docs/a.md")]
    [InlineData("Bash", "cp /c/x/a.md docs/a.md")]
    [InlineData("Bash", "mv docs/a.md /c/x/")]
    [InlineData("Bash", "git apply /c/x/p.patch")]
    [InlineData("Bash", "git -C . apply p.diff")]
    [InlineData("Bash", "sed -e 's/a/b/' -i docs/a.md")]
    [InlineData("Bash", "L=3; sed -i \"$((L-1))r /c/x/new.txt\" docs/a.md")]
    [InlineData("Bash", "n=$(cd docs && echo x > a.md; echo 1)")]
    [InlineData("Bash", "F=docs/a.md; cd /c/x && cd \"C:/VIsual Studio Projects/Operations\" && sed -i s/a/b/ $F")]
    [InlineData("Bash", "for f in docs/a.md docs/b.md; do sed -i s/a/b/ $f; done")]
    [InlineData("Bash", "bash -c \"echo x > docs/a.md\"")]
    [InlineData("Bash", "git commit -q -m x")]
    [InlineData("Bash", "git -C \"C:/VIsual Studio Projects/Operations\" commit -am x")]
    [InlineData("PowerShell", "'x' | Set-Content -Path docs\\a.md -Encoding utf8")]
    [InlineData("PowerShell", "Add-Content docs\\a.md 'x'")]
    [InlineData("PowerShell", "'x' | Out-File -FilePath docs\\a.md")]
    [InlineData("PowerShell", "Copy-Item C:\\x\\a.md -Destination docs\\a.md")]
    [InlineData("PowerShell", "Move-Item docs\\a.md C:\\x\\a.md")]
    [InlineData("PowerShell", "'x' > docs\\a.md")]
    [InlineData("Bash", "rm docs/HOW-WE-BUILD.md")]
    [InlineData("Bash", "sed -i s/a/b/ \"$(git ls-files '*.md' | head -1)\"")]
    [InlineData("Bash", "git ls-files '*.md' | while read -r f; do sed -i s/a/b/ \"$f\"; done")]
    [InlineData("Bash", "cat > /c/x/fix.sh <<'E'\necho x > docs/a.md\nE\nbash /c/x/fix.sh")]
    [InlineData("Bash", "git merge origin/main")]
    [InlineData("Bash", "git mv docs/a.md docs/b.md")]
    [InlineData("Bash", "dotnet format")]
    [InlineData("Bash", "black .")]
    [InlineData("Bash", "npm install x")]
    [InlineData("Bash", "curl -sSLO https://example.com/a.json")]
    [InlineData("Bash", "python -m black tools/x.py")]
    [InlineData("Bash", "cmd //c \"del docs\\a.md\"")]
    [InlineData("PowerShell", "Get-ChildItem docs -Filter *.md | Remove-Item")]
    [InlineData("PowerShell", "Set-Content -Path (Join-Path $PWD 'docs/a.md') -Value x")]
    [InlineData("Bash", "touch docs/new.md; mkdir -p docs/x")]
    [InlineData("Bash", "git checkout -- docs/a.md")]
    [InlineData("Bash", "python -c \"open('docs/a.md','w').write('x')\"")]
    [InlineData("Bash", "python -I - <<'E'\nimport re\np='docs/a.md'; s=open(p,encoding='utf-8').read()\nopen(p,'w',encoding='utf-8').write(s.replace('a','b'))\nE")]
    [InlineData("Bash", "python - <<'E'\ndef ed(p,x):\n    s=open(p).read(); open(p,'w').write(s+x)\ned('docs/a.md','y')\nE")]
    [InlineData("Bash", "python - <<'E'\nfrom pathlib import Path\nPath('docs/a.md').write_text('x')\nE")]
    [InlineData("Bash", "cat > /c/x/fix.py <<'E'\nopen('docs/a.md','w').write('x')\nE\npython /c/x/fix.py")]
    [InlineData("Bash", "node -e \"require('fs').writeFileSync('docs/a.md','x')\"")]
    [InlineData("Bash", "e(){ sed -i s/a/b/ \"$1\"; }; e docs/a.md")]
    [InlineData("Bash", "find docs -name '*.md' -delete")]
    [InlineData("PowerShell", "[IO.File]::WriteAllText('docs\\a.md', 'x')")]
    [InlineData("PowerShell", "$p = 'docs\\a.md'; [System.IO.File]::WriteAllText($p, 'x')")]
    [InlineData("PowerShell", "Remove-Item docs\\a.md")]
    public void EveryWritingFormIsRefusedBeforeHisOk(string tool, string what)
    {
        Assert.True(Refused(tool, what));
        Assert.False(Refused(tool, what, ok: true));
    }

    [Theory]
    [InlineData("grep -n 'a > b' docs/a.md; echo \"sed -i s/a/b/ docs/a.md\"")]
    [InlineData("dotnet build > /c/x/build.log 2>&1; cat docs/a.md 2>/dev/null")]
    [InlineData("cat > /c/x/b.md <<'EOF'\nsed -i s/a/b/ docs/a.md\necho x > docs/a.md\nEOF")]
    [InlineData("ls docs   # > docs/a.md")]
    [InlineData("echo \"$(date) a > docs/a.md\"")]
    [InlineData("cd /c/x; (cd \"C:/VIsual Studio Projects/Operations\" && git log) > out.txt")]
    [InlineData("sed -n 1,5p docs/a.md; perl -ne 'print if /x/' docs/a.md; git apply --check /c/x/p.patch")]
    [InlineData("S=/c/x; sed -i \"1s/^[^,]*,/$(date '+%d %b'),/\" \"$S/state.md\"")]
    [InlineData("cp docs/a.md \"$(cygpath -u \"$TEMP\")/a.md\"; x=$(git log --format='%h > %s' | head -1)")]
    [InlineData("D=/c/x; cat > $D/b.js <<'E'\nconst D=process.argv[2]\nE\nnode -e 'var D=3'; cat $D/b.js > $D/../run.sh")]
    [InlineData("sed -n '/=> Foo/p' docs/a.cs; perl -ne 'print if $. > 10' docs/a.md; sed -n '/Set-Content/p' docs/a.md")]
    [InlineData("git -c core.quotepath=off add docs/a.md; git -c x=y log")]
    [InlineData("sed -n 's/-i/x/p' docs/a.md; sed 's/a/b/' docs/a.md; perl -pe 's/a/i/' docs/a.md")]
    [InlineData("cp docs/a.md /c/x/")]
    [InlineData("python - <<'E'\nimport json\nprint(json.load(open('docs/a.json'))['x'])\nE")]
    [InlineData("python - <<'E'\ns=open('docs/a.md').read(); open('C:/x/out.txt','w').write(s)\nE")]
    [InlineData("python tools/SqlQuery/oq.py -q \"SELECT 1\"; Q=\"python -I tools/SqlQuery/oq.py\"; $Q \"SELECT 2\"")]
    [InlineData("dotnet build Kor.Operations.Framework -v q; dotnet test Kor.Operations.Framework.Tests")]
    [InlineData("K=C:/KOR-Operations/kor/kor.exe; $K plan-review list lanes/x/BRIEF-A.md; $K recall docs/a.md; git status; git fetch origin")]
    [InlineData("find . -path ./node_modules -prune -o -name '*.md' -print; awk 'NR>1{print $4}' docs/a.csv")]
    [InlineData("rm -rf /c/x/y; mkdir -p C:/x/z; pdftotext docs/a.pdf C:/x/a.txt")]
    public void WhatWritesNothingInARepoIsNotRefused(string reads)
    {
        Assert.False(Refused("Bash", reads));
        Assert.True(Refused("Bash", reads + "\ncd \"C:/VIsual Studio Projects/Operations\"; echo x > docs/z.md"));
    }

    [Fact]
    public void ACdInsideParenthesesEndsWithThem()
    {
        Assert.True(Refused("Bash", "(cd /c/x && ls) > out.txt"));
        Assert.False(Refused("Bash", "(cd \"C:/VIsual Studio Projects/Operations\" && ls) > out.txt", cwd: @"C:\x"));
    }

    [Theory]
    [InlineData("lanes/2026-12-31/BRIEF-X.md", "lanes/2026-12-31/BRIEF-X.sql")]
    [InlineData("docs/codex/CODEX-X.md", "docs/CODEX-X.md")]
    [InlineData("lanes/2026-12-31/PROGRESS.txt", "lanes/2026-12-31/HANDOVER-X.md")]
    [InlineData("lanes/notes.md", "lanes/2026-12-31/STATE-X.md")]
    public void PlansAndNotesAreFree(string free, string not)
    {
        Assert.False(Refused("Write", free));
        Assert.True(Refused("Write", not));
    }

    [Fact]
    public void AHandoverIsFreeOnlyWhenHeAskedForOne()
    {
        Assert.True(Refused("Edit", "docs/HANDOVER.md", said: "Shouldn't you be looking at the framework???"));
        Assert.False(Refused("Edit", "docs/HANDOVER.md", said: "we need to hand over"));
        Assert.True(Refused("Edit", "docs/a.md", said: "we need to hand over"));
    }

    [Fact]
    public void OutsideTheReposAndWhatGitIgnoresAreFree()
    {
        Assert.False(Refused("Write", @"C:\x\a.md"));
        Assert.False(Refused("Bash", "echo x > out/a.txt", ignored: "out/a.txt"));
        Assert.True(Refused("Bash", "echo x > out/a.txt; echo x > docs/a.md", ignored: "out/a.txt"));
    }

    [Fact]
    public void AHelpersCallIsNotJudgedHere()
    {
        Assert.False(Refused("Edit", "docs/a.md", agent: "a107e8802d600b344"));
        Assert.True(Refused("Edit", "docs/a.md"));
    }

    [Fact]
    public void ANoteWrittenByAProgramIsFreeToo()
    {
        Assert.False(Refused("PowerShell", @"$f=""C:\VIsual Studio Projects\Operations\lanes\n.md""; $t=[IO.File]::ReadAllText($f); [IO.File]::WriteAllText($f, ""see docs/a.md "" + $t)"));
        Assert.True(Refused("PowerShell", @"$f=""C:\VIsual Studio Projects\Operations\docs\a.md""; $t=[IO.File]::ReadAllText($f); [IO.File]::WriteAllText($f, ""see lanes/n.md "" + $t)"));
        Assert.False(Refused("Bash", "python - <<'E'\nf='lanes/n.md'; s=open(f).read(); open(f,'w').write(s+'docs/a.md')\nE"));
    }

    [Fact]
    public void APreviewWritesNothing()
    {
        Assert.False(Refused("PowerShell", "Copy-Item docs/a.md docs/b.md -WhatIf"));
        Assert.True(Refused("PowerShell", "Copy-Item docs/a.md docs/b.md"));
    }

    [Fact]
    public void ACommitIsJudgedByWhatItHolds()
    {
        Assert.True(Refused("Bash", "git commit -m x", staged: ["docs/a.md"]));
        Assert.False(Refused("Bash", "git commit -m x", staged: ["lanes/n.md"]));
        Assert.False(Refused("Bash", "git add lanes/n.md && git commit -m x", staged: []));
        Assert.True(Refused("Bash", "git add docs/a.md && git commit -m x", staged: ["lanes/n.md"]));
        Assert.True(Refused("Bash", "git add -A && git commit -m x", staged: []));
        Assert.False(Refused("Bash", "git commit --amend -m x", staged: []));
        // Codex, 31 Dec: a commit that names its files takes them unstaged, and leaves what else is staged out
        Assert.True(Refused("Bash", "git commit -m 'Fix typo' -- docs/a.md", staged: []));
        Assert.True(Refused("Bash", "git commit -qm 'Fix typo' docs/a.md", staged: []));
        Assert.False(Refused("Bash", "git commit -m 'a note' -- lanes/n.md", staged: ["docs/a.md"]));
        Assert.True(Refused("Bash", "git commit -F /c/x/m.txt -- $P", staged: []));
        Assert.False(Refused("Bash", "git commit -F /c/x/m.txt", staged: []));
        Assert.True(Refused("Bash", "git commit -m \"$(cat <<'EOF'\na (b) note\nEOF\n)\" -- docs/a.md && git log -1", staged: []));
        Assert.False(Refused("Bash", "git commit -m \"$(cat <<'EOF'\na (b) note\nEOF\n)\" && git log -1", staged: []));
        Assert.True(Refused("Bash", "P='lanes/n.md docs/a.md'; git commit -m x -- $P", staged: []));
        Assert.False(Refused("Bash", "P='lanes/n.md lanes/m.txt'; git commit -m x -- $P", staged: []));
        Assert.False(Refused("Bash", "git -c user.name=x add lanes/n.md && git -c user.name=x commit -m x", staged: []));
        Assert.True(Refused("Bash", "git -C \"C:/VIsual Studio Projects/Operations\" -c user.name=x commit -m x", staged: ["docs/a.md"], cwd: @"C:\x"));
        // a redirect and a heredoc's tag are no file names
        Assert.False(Refused("Bash", "git add lanes/n.md && git commit -q -F - <<'E' 2>/dev/null\nnote\nE", staged: []));
        Assert.True(Refused("Bash", "git add -u && git commit -q -F - <<'E'\nnote\nE", staged: []));
        Assert.True(Refused("Bash", "git add docs/a.md; git commit -q -F \"$(cygpath -w \"$D/m.txt\")\" 2>/dev/null", staged: []));
        Assert.False(Refused("Bash", "git add lanes/n.md; git commit -q -F \"$(cygpath -w \"$D/m.txt\")\" 2>/dev/null", staged: []));
        // what the same command stages before it
        Assert.True(Refused("Bash", "git rm -q docs/a.md && git commit -m x", staged: []));
        Assert.True(Refused("Bash", "git ls-files -m | xargs git add && git commit -m x", staged: []));
        Assert.True(Refused("Bash", "git reset --soft HEAD~2; git commit -m x", staged: []));
        Assert.False(Refused("Bash", "git add \"\" lanes/n.md && git commit -m x", staged: []));
        Assert.False(Refused("Bash", "git commit -m x", staged: ["docs/a.md"], ok: true));
        Assert.False(Refused("Bash", "echo 'git commit -m x'; git log --grep commit; git commit --dry-run"));
    }

    // ---- the hook itself, in this checkout -------------------------------------------------------------------------------------------

    private static string Here()
    {
        var d = AppContext.BaseDirectory.TrimEnd('\\');
        while (!Path.Exists(Path.Combine(d, ".git"))) d = Path.GetDirectoryName(d)!;
        return d;
    }

    private string Hook(string transcript, string what, string tool = "Edit", params string[] more)
    {
        var o = new StringWriter();
        var payload = JsonSerializer.Serialize(new { hook_event_name = "PreToolUse", session_id = "lead", transcript_path = transcript, cwd = Here(), tool_name = tool, tool_input = tool == "Edit" ? (object)new { file_path = what } : new { command = what } });
        Assert.Equal(0, Cli.Program.Run(["plan-review", "--hook", "--no-log", "--cache-dir", _dir, .. more], () => payload, o, new StringWriter(), Path.Combine(_dir, "errors.log")));
        return o.ToString();
    }

    private const string List = "- A page that shows the hours\n- A button that prints it\n- The old page is gone";
    private DateTimeOffset _at = DateTimeOffset.UtcNow.AddHours(-1);

    private string Line(string who, string text, string entry = "cli") => JsonSerializer.Serialize(new { type = who, uuid = Guid.NewGuid().ToString(), promptSource = entry == "cli" ? "typed" : "sdk", entrypoint = entry, sessionId = "lead", timestamp = _at = _at.AddSeconds(1),
        message = new { role = who, content = who == "user" ? (object)text : new[] { new { type = "text", text } } } }) + "\n";

    private string Transcript(int paddingMb = 0, params string[] lines)
    {
        var path = Path.Combine(_dir, $"t{paddingMb}.jsonl");
        using var w = new StreamWriter(path);
        w.Write(Line("user", "fix it"));
        foreach (var l in lines) w.Write(l);
        var line = JsonSerializer.Serialize(new { type = "assistant", entrypoint = "cli", text = new string('x', 1 << 20) }) + "\n";
        for (var i = 0; i < paddingMb; i++) w.Write(line);
        return path;
    }

    private void Keep(string list)
    {
        var (file, was) = (Path.Combine(_dir, "BRIEF-A.md"), Environment.GetEnvironmentVariable("CLAUDE_CODE_SESSION_ID"));
        File.WriteAllText(file, list);
        Environment.SetEnvironmentVariable("CLAUDE_CODE_SESSION_ID", "lead");
        try { Assert.Equal(0, Cli.Program.Run(["plan-review", "list", file], () => null, new StringWriter(), new StringWriter(), Path.Combine(_dir, "errors.log"))); }
        finally { Environment.SetEnvironmentVariable("CLAUDE_CODE_SESSION_ID", was); }
    }

    private bool Locked(string transcript, params string[] more) => Hook(transcript, "docs/a.md", "Edit", more).Contains("\"deny\"");

    [Fact]
    public void TheHookRefusesUntilHeTypedOkToTheListHeWasShown()
    {
        if (PlanReviewGate.Checkout(Path.Combine(Here(), "docs", "a.md")) is null) return;   // a copy of the code outside the eight repos
        Assert.True(Locked(Transcript()));
        Assert.Equal("", Hook(Transcript(), "Kor.Operations.Framework/obj/a.txt"));   // git ignores it
        Keep(List);
        var shown = Line("assistant", "Here is what you get:\n\n1. **A page that shows the hours**\n2. A button that prints it\n3. The old page is gone\n\nok?");
        Assert.True(Locked(Transcript(0, shown)));
        Assert.True(Locked(Transcript(0, shown, Line("user", "ok but drop the button"))));
        Assert.True(Locked(Transcript(0, Line("assistant", "I will fix the page."), Line("user", "ok"))));   // the list was not in it
        Assert.True(Locked(Transcript(0, shown, Line("user", "what button?"), Line("assistant", "The one on top."), Line("user", "ok"))));
        Assert.False(Locked(Transcript(0, shown, Line("user", "ok"))));
        Assert.False(Locked(Transcript(0, shown, Line("user", "what button?"), shown, Line("user", "ok go"))));
        // what he types after it locks nothing; another list does, and the first one taken up again too
        var open = new[] { shown, Line("user", "ok"), Line("assistant", "Working."), Line("user", "why so slow??? no!!") };
        Assert.False(Locked(Transcript(0, open)));
        Keep(List + "\n- A fourth thing");
        Assert.True(Locked(Transcript(0, open)));
        Keep(List);
        Assert.True(Locked(Transcript(0, open)));
        Keep(List[..List.LastIndexOf('\n')] + "\n- The old page is");   // a part of what he said ok to
        Assert.True(Locked(Transcript(0, open)));
    }

    /// <summary>The sandbox's switch: a headless session's ok counts only behind it, and there only the folders under it are judged.</summary>
    [Fact]
    public void AHeadlessOkCountsOnlyBehindTheSandboxSwitch()
    {
        if (PlanReviewGate.Checkout(Path.Combine(Here(), "docs", "a.md")) is null) return;
        Keep(List);
        var shown = Line("assistant", List);
        Assert.True(Locked(Transcript(0, shown, Line("user", "ok", "sdk-cli"))));
        Assert.False(Locked(Transcript(0, shown, Line("user", "ok", "sdk-cli")), "--sandbox", Here()));
        Assert.True(Locked(Transcript(0, shown, Line("user", "hm", "sdk-cli")), "--sandbox", Here()));
        Assert.False(Locked(Transcript(0, shown, Line("user", "hm")), "--sandbox", @"C:\x"));
    }

    [Fact]
    public void WhenGitFailsTheCallIsAllowedAndSaidToBeNotChecked()
    {
        if (PlanReviewGate.Checkout(Path.Combine(Here(), "docs", "a.md")) is null) return;
        var t = Transcript();
        Assert.Contains("\"deny\"", Hook(t, "docs/a.md"));
        foreach (var (verb, tool, what) in new[] { ("check-ignore", "Edit", "docs/a.md"), ("diff", "Bash", "git commit -m x") })
        {
            var asked = false;
            Git.TestRunner.Value = (_, _, args) => args.Contains(verb) && (asked = true) ? new Git.Result(128, "", false) : null;
            try
            {
                var said = Hook(t, what, tool);
                Assert.True(asked, verb);
                Assert.DoesNotContain("\"deny\"", said);
                Assert.Contains("NOT checked", said);
            }
            finally { Git.TestRunner.Value = null; }
        }
    }

    /// <summary>Past the 32 MB that are read: an ok that was seen holds, a list without one stays locked, and no transcript is allowed and said.</summary>
    [Fact]
    public void PastWhatIsReadAnOldOkHoldsAndAnOpenListStaysLocked()
    {
        if (PlanReviewGate.Checkout(Path.Combine(Here(), "docs", "a.md")) is null) return;
        Keep(List);
        var (shown, ok) = (Line("assistant", List), Line("user", "ok"));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Assert.True(Locked(Transcript(110, shown, ok)));   // never seen while it could be read
        Assert.False(Locked(Transcript(20, shown, ok)));
        Assert.False(Locked(Transcript(110, shown, ok)));
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(30));
        var said = Hook(Path.Combine(_dir, "none.jsonl"), "docs/a.md");
        Assert.DoesNotContain("\"deny\"", said);
        Assert.Contains("NOT checked", said);
    }

    [Theory]
    [InlineData("ok", true)]
    [InlineData("Yes, go!!", true)]
    [InlineData("lfg", true)]
    [InlineData("as recommended - LFG", true)]
    [InlineData("yes- please do the filter bar work", true)]
    [InlineData("go fuck yourself", false)]
    [InlineData("ok but change line 3", false)]
    [InlineData("yes, and why", false)]
    [InlineData("fine, no", false)]
    [InlineData("ok?", false)]
    [InlineData("ok 302 is back up", false)]
    [InlineData("yes, make it blue", false)]
    [InlineData("sure seems like there's a lot to fix", false)]
    [InlineData("no", false)]
    [InlineData("go ahead", true)]
    [InlineData("go for it!", true)]
    [InlineData("yes, go ahead", true)]
    [InlineData("go ahead but drop line 2", false)]
    [InlineData("go back", false)]
    [InlineData("yes to the first", false)]
    public void HisOkIsAYesAndNothingElse(string text, bool ok) => Assert.Equal(ok, JobList.IsOk(text, "I will do the filter bar work and the report. ok?"));

    [Theory]
    [InlineData("- one\n- two", "3 to 8 lines")]
    [InlineData("1\n2\n3\n4\n5\n6\n7\n8\n9", "3 to 8 lines")]
    [InlineData("- one\n- two\n- a b c d e f g h i j k l m n o p q r s t u", "at most 20 words")]
    [InlineData("1. one\n\n2. two\n3. three", null)]
    public void TheProgramCountsTheLinesAndWords(string list, string? fault)
    {
        if (fault is null) Assert.Null(JobList.Fault(list)); else Assert.Contains(fault, JobList.Fault(list));
    }
}
