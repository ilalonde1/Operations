using System.Text.Json;
using Kor.Operations.Framework.Enforce;
using Xunit;

namespace Kor.Operations.Framework.Tests;

/// <summary>
/// D9 fix pass, worker FA, group W3 (Framework lanes/2026-12-26/D9B-FIX-LIST.md; Codex response 1, F1.15-F1.17): the four
/// coordinator-role refusals part A judged WRONG (21328, 21332, 21336, 21394), each with the RIGHT refusals it must keep
/// (20778, 20779, 20788). Every call is the part-A call re-cut whole from its transcript; paths are the real ones on this
/// PC, judged and never executed.
/// COMPARES: CoordinatorRoleGuard.Evaluate's refuse/allow and the unresolved-target remedy's words.
/// DOES NOT COMPARE: the hook wiring or the lift; a junction under ~/.claude/plans pointing into a repo (not modelled).
/// SAME-CLASS FAULT IT WOULD MISS: a legitimate handover under another name (docs/HANDOVER-NEXT.md) stays refused; a backup
/// path built any other way ($bak = Join-Path $env:USERPROFILE '.claude.json.backup') stays unresolved.
/// </summary>
public sealed class CoordinatorRoleD9Tests
{
    private static readonly string Home = (Environment.GetEnvironmentVariable("USERPROFILE") ?? "").Replace('\\', '/');

    private static CoordinatorRoleGuard.Decision Decide(string tool, object input, string cwd = "C:\\VIsual Studio Projects\\Framework") =>
        CoordinatorRoleGuard.Evaluate(JsonSerializer.Serialize(new { tool_name = tool, tool_input = input, cwd, session_id = "d9-fa" }), "coordinator", null);

    private static CoordinatorRoleGuard.Decision Edit(string file) => Decide("Edit", new { file_path = file, old_string = "a", new_string = "b" });
    private static CoordinatorRoleGuard.Decision Pwsh(string command) => Decide("PowerShell", new { command });

    [Fact]
    public void F1_15_ARepoHandoverIsACoordinatorFile()
    {
        var d = Edit("C:\\VIsual Studio Projects\\StandardDetails\\docs\\HANDOVER.md");
        Assert.False(d.Refuse, "21328 MustAllow: " + d);
        Assert.True(Edit("C:\\VIsual Studio Projects\\StandardDetails\\docs\\HANDOVER-NEXT.md").Refuse, "only the exact docs/HANDOVER.md");
        Assert.True(Edit("C:\\VIsual Studio Projects\\StandardDetails\\docs\\BUILD-PLAN.md").Refuse, "not every doc of the repo");
        Assert.True(Edit("C:\\VIsual Studio Projects\\StandardDetails\\HANDOVER.md").Refuse, "not a HANDOVER.md outside docs/");
        Assert.True(Edit("C:\\VIsual Studio Projects\\Framework\\tools\\kor_review.py").Refuse, "20778 KEEP: Framework tooling");
        Assert.True(Edit("C:\\VIsual Studio Projects\\Framework\\tools\\kor_review_test.py").Refuse, "20779 KEEP: Framework tooling");
    }

    [Fact]
    public void F1_16_F1_17_TheUsersClaudeFilesAreNotProjectFiles()
    {
        Assert.False(string.IsNullOrEmpty(Home), "USERPROFILE is set on this PC");
        var plan = Decide("Write", new { file_path = Home.Replace('/', '\\') + "\\.claude\\plans\\a0a4ba9a-8849-4ef0-b0e6-5567f1b7d7b5-drafts\\plan-for-review.md", content = "x" });
        Assert.False(plan.Refuse, "21394 MustAllow: a plan draft under ~/.claude/plans: " + plan);
        Assert.True(Decide("Write", new { file_path = Home + "/.claude/plans/x/run.ps1", content = "x" }).Refuse, "only .md under plans");
        Assert.True(Decide("Write", new { file_path = Home + "/.claude/settings.json", content = "x" }).Refuse, "not the rest of ~/.claude");

        // 21336, re-cut whole (its literal profile path)
        var lit = Pwsh($"Copy-Item '{Home.Replace('/', '\\')}\\.claude.json' '{Home.Replace('/', '\\')}\\.claude.json.bak-sd-folder-20261220-2325'; (Get-FileHash '{Home.Replace('/', '\\')}\\.claude.json').Hash -eq (Get-FileHash '{Home.Replace('/', '\\')}\\.claude.json.bak-sd-folder-20261220-2325').Hash");
        Assert.False(lit.Refuse, "21336 MustAllow: a literal ~/.claude.json backup: " + lit);
        // 21332, re-cut whole: $env:USERPROFILE and a Get-Date-stamped backup name
        const string c21332 = "$p = \"$env:USERPROFILE\\.claude.json\"; $bak = \"$p.bak-sd-folder-\" + (Get-Date -Format 'yyyyMMdd-HHmmss'); Copy-Item $p $bak; (Get-FileHash $p).Hash -eq (Get-FileHash $bak).Hash; $j = Get-Content $p -Raw | ConvertFrom-Json -AsHashtable; $k = 'C:/VIsual Studio Projects/StandardDetails'; $before = $j.projects.Count; if (-not $j.projects.ContainsKey($k)) { $j.projects[$k] = [ordered]@{} }; $j.projects[$k]['hasClaudeMdExternalIncludesApproved'] = $true; $j.projects[$k]['hasClaudeMdExternalIncludesWarningShown'] = $true; $j | ConvertTo-Json -Depth 100 | Set-Content $p -Encoding utf8NoBOM; $r = Get-Content $p -Raw | ConvertFrom-Json -AsHashtable; \"projects $before -> $($r.projects.Count); approved=\" + $r.projects[$k].hasClaudeMdExternalIncludesApproved; \"backup $bak\"";
        var dated = Pwsh(c21332);
        Assert.False(dated.Refuse, "21332 MustAllow: " + dated);
        // the same Get-Date form into a repo is still a project write, and any other expression stays unresolved
        var repoDated = Pwsh("$bak = 'C:\\VIsual Studio Projects\\Framework\\tools\\kor_review.py.bak-' + (Get-Date -Format 'yyyyMMdd'); Copy-Item x $bak");
        Assert.True(repoDated.Refuse && !repoDated.Rule.StartsWith("unresolved", StringComparison.Ordinal), "a dated name in a repo resolves and is refused: " + repoDated);
        var joined = Pwsh("$p = \"$env:USERPROFILE\\.claude.json\"; $bak = Join-Path $env:USERPROFILE '.claude.json.backup'; Copy-Item $p $bak");
        Assert.True(joined.Refuse && joined.Rule.StartsWith("unresolved", StringComparison.Ordinal), "the stated miss: Join-Path stays unresolved: " + joined);
        Assert.Contains("only a literal assignment earlier in the same command resolves", CoordinatorRoleGuard.Says(joined));
        Assert.True(Pwsh($"Copy-Item x '{Home}/.claude.json.d/evil.json'").Refuse, "not a folder beside .claude.json");

        // 20788 KEEP, re-cut whole: the install rollback copy
        const string c20788 = "$rb = \"C:\\VIsual Studio Projects\\_Publish\\_Ops\\App\\rollback_20261220_143101\"; if (@(Get-Process Kor.Operations.App -EA SilentlyContinue).Count -gt 0) { throw \"KOR Operations is open - not installing\" }; robocopy \"C:\\KOR-Operations\" $rb /E /NFL /NDL /NJH /NP /R:1 /W:1 | Select-Object -Last 4; \"robocopy exit=$LASTEXITCODE\"; \"rollback files: \" + (Get-ChildItem $rb -Recurse -File | Measure-Object).Count + \" of \" + (Get-ChildItem \"C:\\KOR-Operations\" -Recurse -File | Measure-Object).Count";
        Assert.True(Pwsh(c20788).Refuse, "20788 KEEP: an install rollback copy");
        Assert.True(Pwsh("Copy-Item app.exe 'C:\\VIsual Studio Projects\\_Publish\\_Ops\\App\\rollback_20261220_143101\\app.exe'").Refuse, "Codex F1.16 MustRefuse twin");
    }
}
