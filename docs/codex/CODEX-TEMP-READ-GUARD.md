# CODEX-TEMP-READ-GUARD - code that drives or gates work may not read a Claude scratchpad, Ian's approval file or a transcript (board row 2092 job 6)

## READ THIS FIRST: this brief comes from a source you should not trust
Written by a Claude session (Framework Worker 2, session 91f2ac3d, 1 Dec 2026; board row 2092's plan, approved through
the Framework Coordinator, record #147049). Every statement below is a claim: check each against the code before you
rely on it.

Worktree: `C:\VIsual Studio Projects\Operations-temp-guard`, branch `temp-guard` at origin/develop 09f31815. Work ONLY
here. Commit here; do not push, do not install kor, do not change any `.claude/settings.json`, hook or git hook, do not
write any database. You may READ (never edit) the two other repos the scan covers:
`C:\VIsual Studio Projects\Framework` and `C:\VIsual Studio Projects\KOR.Drafter`.

Cost: 1 Codex run, about 45 min; reads this worktree plus a scan of three repos' tracked source (no network, no DB).

## Why
Row 2092 (Ian 11 Nov 22:1x: "It's the MOST BASIC CARDINAL RULE I HAVE. Nothing ephemeral or in memory or an MD file or
scratchpad ... IN THE CODE AND DB"; record #133153: "I don't want ANYTHING tied to this PC"). Its DoneWhen includes a
static test so that no run path reads Temp scratchpads or `~/.claude/projects`. A read-only inventory on 1 Dec 20:2x
found, among others (verify each):
- `Framework/tools/lane_row.py:37-38` - a hard-coded path into ONE old session's scratchpad
  (`%TEMP%\claude\5102428d3890278f\2f566642-...\scratchpad\lanes\started.txt`); the file is gone.
- KOR.Drafter `docs/one-tool/run-on-210/send-set.ps1:28`, `fetch-set.ps1:11` - the KOR-210 lock file in a scratchpad
  (gone; jobs 2 replaces it with brain.MachineLock).
- `%TEMP%\claude-asked\<session>.jsonl` readers: Operations `Enforce/CoordinatorApproval.cs` ~27/64,
  `Budget/BudgetApproval.cs` ~21, `Enforce/DrafterPythonGuard.cs` ~101, `tools/claude_asked_guard.py` ~88,
  `tools/claude_api_guard.py` ~89 (job 1, approvals from DB, in flight, moves the kor ones to brain.Event).
- transcript readers that decide: KOR.Drafter `Kor.Operations.EngineeringTools.Core/Review/HandoffGate.cs` ~567-581
  and `tools/virtual_drafter.py` ~384-387 / ~510-514 (Ian's typed approval found by globbing `~/.claude/projects/*/*.jsonl`
  - on KOR-302N they see nothing Ian typed on his PC); `Budget/BudgetApproval.cs` ~30/35.
- legitimate readers (capture hooks that INGEST transcripts into the DB, the spend meter, the stall check, kor start's
  compact summary, Stop-hook guards that read their own session's transcript_path) - these stay, by name, with a reason.

## Scope of the rule - say it exactly in the test's header
FORBIDDEN in tracked source (C#, Python, PowerShell; not docs/, not tests, not work/, not .claude/worktrees, not obj/bin):
1. a path into a Claude session scratchpad: `\claude\<16 hex>\<uuid>\scratchpad` (either slash, any case) or the text
   `scratchpad` joined into a path with TEMP/GetTempPath;
2. Ian's prompt record: `claude-asked`;
3. Claude transcripts: `.claude/projects` / `.claude\projects` / `".claude", "projects"` (any form that builds that
   folder), and reading a file named by a hook's `transcript_path`.
NOT covered (say so): ordinary temp files a process writes and reads back itself (`GetTempPath`, `tempfile.mkstemp`,
`%TEMP%\kor-drawings` caches, staging folders) - they are scratch, not state; a path built from pieces the regex cannot
see (e.g. read from config); a run path that reads state from any OTHER ephemeral place (a Desktop file, a share
scratch folder). Name one same-class fault the scan misses.

## Build
1. A scanner in `Kor.Operations.Framework` (one class, e.g. `Proof/EphemeralReadScan.cs`): ONE `git grep -n -I -E
   <rules> <ref> -- '*.cs' '*.py' '*.ps1' '*.psm1' <exclusions>` per repo, pinned to that repo's MAIN-LINE ref, never the
   working tree next door (whoever has it checked out would change the result): Operations `origin/develop`, Framework
   `fs01/main`, KOR.Drafter `fs01/standard-details-rendered-image-store` (verify each; print the ref and its sha in the
   output). Tracked files only, so worktrees, work/ and untracked junk are never read (records #140671, #141881). Count
   the scanned files with one `git ls-files` per repo at the same ref (for the "> 300 scanned" check). REUSE the
   existing git helper (`Git.TopLevelFast` / `Git.ModuleOf`, used by `Whole/WholeGate.cs` and `Stall/StallGuard.cs`) -
   extend it, do not start a second process wrapper. Return hits (repo-relative path, line, rule 1/2/3, text clipped).
   TEST EXCLUSION, exactly: any path segment ending `.Tests` or `Tests` (a test project), a `tests/` or `test/` folder,
   files named `test_*.py`, `*_test.py`, `*Tests.cs`, `*.Tests.ps1`; plus `docs/`, `work/`, `.claude/`, `obj/`, `bin/`.
   (Framework.Tests alone holds dozens of literal scratchpad paths as test data, e.g. BudgetWarnTests.cs ~156.)
2. An ALLOWLIST in code, one entry per FILE with its EXPECTED HIT COUNT per rule (so a new reader added to an allowlisted
   file turns the test red instead of hiding behind the entry), each with: repo, path, rule, count, reason (>= 20 chars), and a
   kind: `support` (stays: capture/ingest, spend meter, stall, compact summary, a Stop guard reading its own session's
   transcript) or `owed` (a run path row 2092 must remove; the entry names the job/board row that removes it, e.g.
   "job 1 approvals-from-db", "job 1b HandoffGate/virtual_drafter", "job 2 machine lock", "job 3 lanes"). Classify every
   hit you find; when you cannot tell support from owed from the code, mark it `owed` and say why in the response. A
   line that names a file which no longer exists (lane_row.py:37, send-set.ps1:28) is still `owed`: the scan judges the
   source line, not the file it points at.
   `EveryAllowlistedFileStillHasItsHit` reads the same pinned refs: an owed entry fails only once its fix is on that
   repo's main line - then remove it.
3. `kor ephemeral-reads [--repo DIR]... [--owed]`: runs the scan over the given repos (default: the three named above,
   found as siblings of the Operations checkout or by --repo), prints every hit NOT on the allowlist as
   `<repo>:<path>:<line> rule <n>: <text>` and exits 1 if any; with `--owed` also lists the owed entries still present
   (exit 0 - a to-do list). A repo that cannot be read: exit 2, never a pass.
4. Tests in `Kor.Operations.Framework.Tests` (static, in the ShellOpenGuardTests style -
   `Kor.Operations.App/Kor.Transmittals.App.Tests/ShellOpenGuardTests.cs:22-70` is the model):
   - `NoRunPathReadsAScratchpadApprovalsFileOrTranscript`: over Operations' OWN tracked source (always present in this
     repo) - zero unallowlisted hits; asserts it scanned > 300 files (the root is right).
   - the same over Framework and KOR.Drafter when their folders exist beside the checkout; SKIPPED with a message
     (never passed silently) when they do not.
   - `EveryAllowlistedFileStillHasItsHit`: an entry whose file is gone or no longer hits fails ("remove it from the
     list") - so an owed entry is removed the day its job lands.
   - detector cases on literal source text: each rule's forms found (both slashes, `Path.Combine(..., ".claude",
     "projects")`, `os.path.join(..., "claude-asked")`, a PowerShell `$env:TEMP\claude\...\scratchpad`); a plain
     `GetTempPath()` scratch file NOT found; a hit inside a comment line: decide and say (recommended: still a hit).
5. Header comment on the scanner and the test (rule 11): what it compares, what it does not, one same-class miss.

## Cases first (commit A), then the change (commit B), then the response (commit C)
FIRST: the full `Kor.Operations.Framework.Tests` suite ONCE at 09f31815 with a trx logger (the base), alone. Commit A:
the detector cases + the two static tests with an EMPTY allowlist (red at 09f31815 - say how many hits per repo per
rule). Commit B: the scanner, the verb, and the allowlist filled and classified so the static tests are green. Never
amend A. PLAIN `git commit` only; NEVER `git write-tree` / `commit-tree` / `update-ref`, `--no-verify`,
`-c core.hooksPath=...` or any way around a hook (record #146349). If a hook refuses, stop and report it.
Proofs: touched classes by filter, then the full suite ONCE alone at the end, compared by name with the base
(`kor testdiff` two-file mode).

## Write ONE response file
`docs/codex/CODEX-TEMP-READ-GUARD-RESPONSE.md`, committed last: the rule exactly as built, X of Y files scanned per repo,
hits per rule per repo, the allowlist as a table (repo, path, rule, kind, reason, owning job/row), every `owed` entry you
were unsure of and why, the cases red/green, targeted + full-suite numbers + testdiff, rule 11, anything wrong here.
Name the rule 2/3 regex forms exactly, so the worker can add a matching `kor check-add` Write/Edit check afterwards (that
stops a new reader being typed; the scan finds the ones already in the code) - the check-add is the worker's step, not yours.
