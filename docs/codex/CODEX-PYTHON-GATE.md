# CODEX-PYTHON-GATE - no new Python in any enrolled app repo

Worktree: `C:\VIsual Studio Projects\Operations-python-gate`, branch `python-gate` at Operations develop 267bfdba.
Work ONLY in this worktree. Commit there; do not push, do not install kor, do not change settings or hooks, do not
write any database (SELECT only; the tests' own rolled-back writes are allowed). About 30 minutes.
Ian's 15 issues, item 7 (issue 9: "I add rather than reuse or delete ... tools\ grew to 5xx Python files"). Coordinator
framework-c0, 30 Nov.

## Why
Ian 11 Nov (#133115): "No NEW .py anywhere in KOR.Drafter ... row 1935's guard only watches tools/; new checks/sweeps are
C#". Ian 5 Nov (#127890): "it MUST be C#/SQL based - no scripts". Read 30 Nov (`git log --since=2026-11-16 --diff-filter=A`
per repo): KOR.Drafter 259 new .py (257 under work/31097-01-heather-lands, 2 under work/01819-01-renfrew, 0 under tools/);
Operations 2 (tools/regroup_transcript.py, tools/transcribe_recordings.py); Framework 7. NOT CHECKED: how they were
created - many heather-lands files may have been written by a program a session ran, which this guard cannot see (its
DOES NOT COVER). Check a sample (git log on a few + their transcripts) and say in the response how many the new scope
would have caught; do not claim coverage you did not check.

## What exists - change it in place, build nothing parallel
`Kor.Operations.Framework/Enforce/DrafterPythonGuard.cs` (row 1935): refuses a call that CREATES a .py; runs inside `kor
enforce`, already wired as a PreToolUse hook in all 7 enrolled repos (KOR.Drafter, NetworkOps, Framework, Operations,
KOR.RevitTools, KOR Inspections Bookings, KOR Website) - so NO settings change. Its only scope rule is `InCheckoutTools`
(line ~62): `\A(?<repo>.*/KOR\.Drafter)/tools/.+\z`, plus the checkout test (~132). Called from
`Kor.Operations.Framework.Cli/Program.Enforce.cs:139-161` (`DrafterPythonRefusal`), which logs one oversight.GuardRefusal row.
Lift word `IAN-APPROVED-PYTHON` (:45). 14 refusals logged to date under `kor-drafter-python`.

## The change
1. Scope: a new .py ANYWHERE inside a git checkout of any of the 7 enrolled repos (resolve the checkout's top level and
   its module with the existing `Git.ModuleOf` / the enrolled-repo list kor enforce already uses - find it; do not add a
   second list - use `EnrollCheck.Repos`). Worktrees of those repos count as the repo. Require a real checkout
   (`RepositoryFiles`/`TopLevelFast` non-null) BEFORE `ModuleOf`, which returns `Leaf(dir)` for a non-repo (Git.cs:192), so a
   plain folder named "Operations" is not enrolled. Resolve from the NEAREST EXISTING ancestor of the new file (its folder
   may not exist yet). Keep the cheap `.py` suffix filter FIRST (as `NewTool:127` orders it) so no git lookup runs for other
   paths. Everything else the guard does stays: what it covers, what
   passes (an edit or Write of an EXISTING .py, a .pyc, the scratchpad, reads and runs), the lift word, FAILS OPEN.
2. Name: keep `GuardName` "kor-drafter-python" for KOR.Drafter paths (its 14 rows stay comparable) and log other repos
   under a second name, "kor-no-new-python", so the counts stay apart. `RuleName` and the refusal text say "no new Python
   in <repo> (Ian 11 Nov #133115: new checks are C#)".
3. The header: rewrite COVERS / PASSES / DOES NOT COVER for the wider scope (it still misses a .py written by a program the
   session runs - keep that first).

## Cases first (commit A), then the change (commit B), then the response (commit C)
Commit A alone, red at 267bfdba (say how many): a Write of a new `.../KOR.Drafter/work/31097-01-heather-lands/x.py` ->
refuse; `.../Operations/tools/new.py` -> refuse; `.../Framework/tools/new_guard.py` -> refuse; a new .py in an Operations
worktree folder (`.../Operations-python-gate/tools/n.py`) -> refuse; `.../KOR.Drafter/tools/x.py` -> refuse as today with the
old GuardName; an Edit of an EXISTING .py in each repo -> pass; a new .py in a folder that is not a git checkout -> pass;
a new .py in a personal repo NOT enrolled (e.g. a temp git repo named JoeBrain) -> pass; the lift word -> pass; the
scratchpad -> pass; a plain folder named "Operations" with no .git -> pass; a Write into a NOT-YET-EXISTING subfolder
(`.../KOR.Drafter/work/newjob/x.py`) -> refuse. Existing tests that assert a new non-tools .py passes must flip - list each
with the reason; all others stay green unchanged.

## Proof and hand-back
- Run ONLY the DrafterPython* and Enforce* test classes (filter on class names). Do NOT run the whole project or
  `kor testdiff`; the coordinator runs the full suite alone. Do not pipe a dotnet command.
- Built-exe probes, quoted: `kor enforce --hook` with a PreToolUse JSON for a Write of a new .py in each of Framework,
  Operations, KOR.Drafter/work -> refused; an Edit of `C:/VIsual Studio Projects/Framework/tools/guard_locks.py` -> allowed.
  With no board, Program.Enforce falls through to `BrainDb.Use3s(...)` and WRITES a live GuardRefusal row: do the probes
  through the test seam (the `board` parameter) or a test, never the live write, and say which.
- Time: the median of 20 `kor enforce` calls before and after on an ordinary Bash call; if it adds over 20 ms, say so.
- Hand back `docs/codex/CODEX-PYTHON-GATE-RESPONSE.md`: commits A/B/C; cases red-then-green; counts; probes; timing; and
  what this covers, what it does not, and one same-class fault it would still miss (office rule 11).
