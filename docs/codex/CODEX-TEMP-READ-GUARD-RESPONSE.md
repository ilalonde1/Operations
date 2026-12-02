# CODEX-TEMP-READ-GUARD — response (row 2092 job 6)

Implemented in `temp-guard`, confined to `C:\VIsual Studio Projects\Operations-temp-guard`.

- Commit A: `1280a173` — runnable detector/static cases with an empty allowlist. Includes a test-only scan probe and the existing Git runner's `FilesAt` extension so the red is actual findings, not a compile failure.
- Commit B: `90939bf4` — promotes the probe into `Kor.Operations.Framework/Proof/EphemeralReadScan.cs`, fills the classified allowlist, adds the CLI and integration/error cases.
- Commit C: this response, committed last. A was not amended. Commits used plain `git commit`; no hooks were bypassed.

Your direct instruction overrides the brief's full-suite steps: **only the three touched EphemeralRead test classes were run, by filter, in Debug**. The worker owns the full baseline at `09f31815`, the final full suite, and their comparison. Their full-suite totals were not supplied to this session; no full-suite result is claimed here.

## Rule as built

FORBIDDEN in tracked source (C#, Python, PowerShell; not docs/, not tests, not work/, not .claude/worktrees, not obj/bin):

1. a path into a Claude session scratchpad: `\claude\<16 hex>\<uuid>\scratchpad` (either slash, any case) or the text
   `scratchpad` joined into a path with TEMP/GetTempPath;
2. Ian's prompt record: `claude-asked`;
3. Claude transcripts: `.claude/projects` / `.claude\projects` / `".claude", "projects"` (any form that builds that
   folder), and reading a file named by a hook's `transcript_path`.

TEST EXCLUSION: any path segment ending `.Tests` or `Tests` (a test project), a `tests/` or `test/` folder,
files named `test_*.py`, `*_test.py`, `*Tests.cs`, `*.Tests.ps1`; plus `docs/`, `work/`, `.claude/`, `obj/`, `bin/`.
Extensions are `.cs`, `.py`, `.ps1`, `.psm1`; extension/path filtering is case-insensitive, at every directory depth.

This is a **lexical guard**, not a data-flow analyzer. A comment still counts. Every occurrence of the hook key counts, including declarations and metadata references, whether or not that line itself opens a file. A line contributes at most one hit per rule. TEMP/scratchpad co-occurrence is deliberately conservative and also catches three non-reader prose/vocabulary entries, explicitly classified below. Added matching lines in an allowed file fail the exact count; removing matching lines fails the stale-allowance check.

Rule 1 recognizes the literal session path or TEMP/GetTempPath/gettempdir together with scratchpad, including ordinary indented continuations (up to three following lines for the TEMP-first form). Rule 3 recognizes literal separators, quoted Path.Combine/os.path.join components, slash operators, concatenated separators, and the named separator constants in the pattern below. These are recognizable textual constructions, not every possible way to construct the folder.

NOT covered: ordinary temp files a process writes and reads back itself (`GetTempPath`, `tempfile.mkstemp`, `%TEMP%\kor-drawings` caches, staging folders) — they are scratch, not state; a path built from pieces the regex cannot see (e.g. read from config); a run path that reads state from any OTHER ephemeral place (a Desktop file, a share scratch folder).

Rule 11 same-class miss: `File.ReadAllText(Path.Combine(desktop, "approval.txt"))` deciding whether to publish. Another miss: adding a second read through an existing `projectsDir` variable without adding a matching source line. Exchanging one matching read for another while keeping the count also requires review. The guard does not prove that a run path is safe.

KNOWN MISSES, found by the second reader on 2 Dec (kor-drafter-a8's held-back cases, 19 of 21 caught) and left as stated misses, not fixed:
1. `$env:TMP` (PowerShell) with session parts held in variables - held-back case `$p = "$env:TMP\claude\$h\$sid\scratchpad\x"`: rule 1's TEMP token is `\bTEMP\b|GetTempPath()|gettempdir()`, so `TMP` does not match, and `$h\$sid` are not the literal hex session path.
2. `gettempdir()` held in a variable - held-back case `base = tempfile.gettempdir()` then, on the next unindented line, `p = os.path.join(base, ..., 'scratchpad', ...)`: the multiline form only follows indented continuation lines, so the TEMP token and the scratchpad word are never in one matched span.

Both scanner and static-test headers state coverage, exclusions and the miss. The scanner's XML documentation uses character entities for its own forbidden spellings, and pattern definitions compose some literals; a test proves the scanner does not need a self-exemption when it lands.

## Git scope and census

Each repo resolves its required main-line ref to a commit SHA once. Both the one `git grep` and the one `git ls-files` then use that SHA, so a moving ref cannot mix two snapshots. No fetch is performed.

`Git.Exec` remains the only process runner. `Git.TopLevelFast` and `Git.ModuleOf` identify checkouts/worktrees. `Git.FilesAt` runs `git ls-files -z --with-tree=<sha>` with a unique, nonexistent child-process-only `GIT_INDEX_FILE`. This gives an empty index overlaid by exactly that tree: the current checkout's index contributes no extra files, and Git creates no temporary index file. Ordinary `--with-tree` alone would union in current-index paths and would give a wrong count. An independent local check gave 2,573 paths with both this technique and `ls-tree`; integration tests prove independence from modified, deleted, staged and untracked files.

The grep is `git grep -n -I -i --null --full-name --no-color -C 3 -E <candidate-pattern> <sha> -- <source-pathspecs> <exclusions>`. Three context lines permit ordinary multiline joins. Gaps between excerpts become barriers, not fabricated whitespace. The .NET detector classifies the returned source text into rules 1/2/3. `-I` skips binary contents; counts below are eligible tracked source paths, not a claim that binary payloads were inspected.

X/Y means X eligible source paths after exclusions, out of Y tracked paths with the four source extensions before exclusions. It does not count documentation of other extensions.

| Repo | Ref | Resolved SHA | X / Y files | Rule 1 hits | Rule 2 hits | Rule 3 hits |
|---|---|---|---:|---:|---:|---:|
| Operations | `origin/develop` | `a118b700cf01c067417fcb4e4185ecc218c70014` | 1924 / 2573 | 2 | 8 | 31 |
| Framework | `fs01/main` | `713af5cf67ab46f1cdd911a632d864ce80280d06` | 28 / 68 | 2 | 0 | 23 |
| KOR.Drafter | `fs01/standard-details-rendered-image-store` | `86655b1d48d97d735ecac39ca9a8c66c60fb9b60` | 836 / 1816 | 1 | 0 | 4 |

Total: **71 matching line/rule pairs**, classified by **40 file/rule allowances**: **21 support**, **19 owed**. These represent 31 support hits and 40 owed hits. No unallowlisted hit remains at the recorded refs.

The original base was also scanned read-only through the same scanner with an empty allowance argument:
`09f318157e3812987b1772c923437d47180e85de`: **1,920 / 2,566** Operations source files; rules **2 / 8 / 31**; **41 unallowlisted hits**. Thus the guard is red on the pre-fix source too. This was a source scan, not a full-suite run or a checkout change.

## CLI behavior

`kor ephemeral-reads [--repo DIR]... [--owed]` defaults to this Operations checkout plus its Framework and KOR.Drafter siblings. Explicit repositories use their own required main-line ref, not HEAD. Worktree identity comes from the existing Git helper.

- Prints the ref, SHA, X/Y and rule counts for each scanned repo.
- Prints every unallowlisted hit as `<repo>:<path>:<line> rule <n>: <text>`, clipped to 240 characters.
- Exact allowance-count mismatches expose the affected group. Stale allowances also print a removal/reduction diagnostic.
- Exit 0: no new hits or stale allowances. `--owed` additionally prints existing debt and does not itself fail.
- Exit 1: new/count-mismatched hits or stale allowances.
- Exit 2: unreadable/unknown repository, missing ref, Git timeout/failure/malformed answer, or invalid arguments. `--hook` cannot turn a scan error into a pass.

The actual Debug CLI was run with `ephemeral-reads --owed`: exit 0, all three refs printed, 19 owed entries printed. It was not installed.

## Allowlist

One entry per file/rule, with its exact expected count. An owed entry is retired only when that repo's main-line scan loses its hits. A neighboring worker's uncommitted fix cannot change this scan.

| Repo | Path | Rule | Count | Kind | Reason | Owning job/row |
|---|---|---:|---:|---|---|---|
| Operations | `Kor.Operations.Framework.Cli/Program.Context.cs` | 3 | 1 | owed | Context meter also gates PreToolUse; the meter exemption does not clearly cover those decisions. | row 2092 (context meter gating PreToolUse), no job open |
| Operations | `Kor.Operations.Framework.Cli/Program.Enforce.cs` | 3 | 1 | owed | Role enforcement falls back to the local transcript for the session origin. | row 2092 (session origin from a transcript), no job open |
| Operations | `Kor.Operations.Framework.Cli/Program.Recall.cs` | 3 | 1 | support | Stop guard reads its own session to check repeated proposals and claims. | Stop guard |
| Operations | `Kor.Operations.Framework.Cli/Program.Role.cs` | 3 | 1 | owed | Role assignment searches local project transcripts for the session origin. | row 2092 (session origin from a transcript), no job open |
| Operations | `Kor.Operations.Framework.Cli/Program.Stall.cs` | 3 | 1 | support | Stall detection reads the current session's progress and tool results. | stall check |
| Operations | `Kor.Operations.Framework.Cli/Program.Start.cs` | 3 | 1 | support | Session start recovers its own latest compact summary before capture finishes. | compact summary |
| Operations | `Kor.Operations.Framework.Cli/Program.Whole.cs` | 3 | 1 | support | Stop guard checks the ending session's evidence against its own transcript. | Stop guard |
| Operations | `Kor.Operations.Framework/Capture/ApprovalStore.cs` | 3 | 1 | support | Ingests the calling session's own transcript into brain.Event before the approval query. | capture/ingest |
| Operations | `Kor.Operations.Framework/Capture/ClaudeCapture.cs` | 3 | 2 | support | Hook payload parsing supplies the transcript to database capture. | capture/ingest |
| Operations | `Kor.Operations.Framework/Capture/SessionCapture.cs` | 3 | 2 | support | Session capture ingests the ending turn into durable records. | capture/ingest |
| Operations | `Kor.Operations.Framework/Capture/TurnCapture.cs` | 3 | 1 | support | Turn capture ingests the current session's ending assistant turn. | capture/ingest |
| Operations | `Kor.Operations.Framework/Context/ContextGuard.cs` | 1 | 1 | support | Comment describes path recognition; this hit does not read scratch state. | lexical false positive |
| Operations | `Kor.Operations.Framework/Enforce/CoordinatorRoleGuard.cs` | 3 | 1 | support | Examines hook path metadata for subagent identity without opening that file. | metadata only |
| Operations | `Kor.Operations.Framework/Enforce/DrafterPythonGuard.cs` | 2 | 1 | owed | Python permission reads the machine-local prompt record. | row 2092 item 5 (typed approvals), no job open |
| Operations | `Kor.Operations.Framework/Recall/BrainRecall.cs` | 1 | 1 | support | Search stop-word vocabulary contains both tokens; no file is read. | lexical false positive |
| Operations | `Kor.Operations.Framework/Spend/SpendMeter.cs` | 3 | 2 | support | Spend meter sums transcript usage and documents its local scope. | spend meter |
| Operations | `Kor.Operations.Framework/Stall/StallTranscript.cs` | 3 | 1 | support | Stall check resolves its own session or subagent transcript. | stall check |
| Operations | `Kor.Operations.Framework/Start/ModuleState.cs` | 3 | 3 | support | Recognizes imported memory citations and reads the session's compact summary. | capture/compact summary |
| Operations | `tools/claude_absence_guard.py` | 3 | 2 | support | Stop guard checks absence claims in its own session transcript. | Stop guard |
| Operations | `tools/claude_api_guard.py` | 2 | 1 | owed | API permission reads approval from the local prompt recorder. | row 2092 item 5 (typed approvals), no job open |
| Operations | `tools/claude_asked_guard.py` | 2 | 1 | owed | Remote-action permission reads the local prompt recorder. | row 2092 item 5 (typed approvals), no job open |
| Operations | `tools/claude_instrument_guard.py` | 3 | 2 | support | Stop guard reads its own session to check instrumentation evidence. | Stop guard |
| Operations | `tools/claude_look_guard.py` | 3 | 2 | support | Stop guard checks its own session's evidence that output was viewed. | Stop guard |
| Operations | `tools/claude_prompt_recorder.py` | 2 | 1 | owed | Maintains the local prompt state consumed by permission guards. | row 2092 item 5 (typed approvals), no job open |
| Operations | `tools/claude_run_sample_guard.py` | 3 | 5 | owed | PreToolUse lifts execution restrictions from typed approval in a local transcript. | row 2092 job 1b HandoffGate/virtual_drafter/run_sample_guard |
| Framework | `tools/board_time_guard.py` | 3 | 7 | owed | PreToolUse permits messages based on identifiers present in a local transcript. | row 2092 (board_time_guard message gate), no job open |
| Framework | `tools/claude_board_guard.py` | 3 | 2 | support | Stop guard reads its own session for board evidence. | Stop guard |
| Framework | `tools/claude_promise_guard.py` | 3 | 2 | support | Stop guard checks promises in the current session's transcript. | Stop guard |
| Framework | `tools/commit_scope_guard.py` | 3 | 8 | owed | PreToolUse gates commits and attributes dirty files using local session transcripts. | row 2092 (commit_scope_guard attribution), no job open |
| Framework | `tools/kor_brain_import.py` | 3 | 1 | support | Documents the memory source ingested into durable brain records. | capture/ingest |
| Framework | `tools/kor_handover.py` | 1 | 1 | support | Historical provenance prose; the hit does not construct or read a scratch path. | lexical false positive |
| Framework | `tools/kor_review.py` | 3 | 2 | owed | Reparse creates review verdicts from local transcripts; a capture-only exemption is uncertain. | row 2092 (kor_review reparse), no job open |
| Framework | `tools/scorecard.py` | 3 | 1 | support | Process scorecard meters local transcript spend and session statistics. | spend meter |
| KOR.Drafter | `Kor.Operations.EngineeringTools.Core/Review/HandoffGate.cs` | 3 | 1 | owed | Handoff approval searches local transcripts for Ian's typed authorization. | row 2092 job 1b HandoffGate/virtual_drafter/run_sample_guard |
| KOR.Drafter | `Kor.Operations.EngineeringTools.TakeoffCli/Verbs/HandoffGateVerb.cs` | 3 | 1 | owed | Builds the local transcript root passed to the handoff approval gate. | row 2092 job 1b HandoffGate/virtual_drafter/run_sample_guard |
| KOR.Drafter | `tools/catalogue/runs/2026-10-27-scratchpad-archive/cadtest/run-c2r.ps1` | 1 | 1 | owed | Archived runner stages bridge inputs in a fixed session path; retirement is not established. | row 2092 (archived runner retirement), no job open |
| KOR.Drafter | `tools/virtual_drafter.py` | 3 | 2 | owed | Run and ship approvals are found by searching machine-local transcripts. | row 2092 job 1b HandoffGate/virtual_drafter/run_sample_guard |

Uncertain exemptions were kept **owed**:

- `Operations/.../Program.Context.cs`: it meters the current context, but also uses it to gate PreToolUse. The stated spend/meter exception does not clearly authorize all those decisions.
- `Framework/tools/kor_review.py`: reparse ingests transcript output, but creates review verdicts that can permit work. Treating it as capture-only support is uncertain.
- `KOR.Drafter/.../cadtest/run-c2r.ps1`: it writes and submits its own bridge inputs, but the path is fixed to a particular old session. Its archive name is not proof it can never run; retain debt until it is retired or relocated.

FIX ROUND, 2 Dec (Framework worker, after kor-drafter-a8's second read parked round 1): approvals from DB shipped (Operations develop 818c30f1) and Framework moved, so four allowances went stale and were removed - `BudgetApproval.cs` rules 2 and 3, `CoordinatorApproval.cs` rule 2, Framework `tools/lane_row.py` rule 1 - and `ApprovalStore.cs` rule 3 (the calling session's own transcript, ingested into brain.Event) was added as support. The table above is the allowlist after this round: 37 file/rule allowances, 22 support and 15 owed; the census table above is round 1's, at its recorded refs. Owner labels now name only open work: every owed entry names row 2092 (open), with job 1b where kor-drafter-a8's LaneState assigns it; "no job open" says no job exists yet. Round 1's "job 1" labels named a job that has shipped, and its "job 6 ... follow-up" labels named jobs that were never opened.

The row 2092 labels assign this debt to row 2092 for triage; they do not claim separate board jobs were created. `board_time_guard.py` and `commit_scope_guard.py` are clearly PreToolUse decision paths, not the stated Stop-only exception. `Program.Enforce.cs` and `Program.Role.cs` use transcript-derived session origin in role decisions. The local prompt recorder is owed with its consumers because it maintains their permission state rather than ingesting into the DB.

Three rule-1 textual false positives remain visible as support: `ContextGuard.cs`'s path-recognition comment, `BrainRecall.cs`'s stop-word list, and `kor_handover.py`'s historical provenance sentence. Metadata-only `CoordinatorRoleGuard.cs` is also support: it checks the supplied path for subagent identity without opening it.

## Cases and evidence

| Run | Passed | Failed | Skipped | Total |
|---|---:|---:|---:|---:|
| Commit A, empty allowlist | 42 | 3 | 0 | 45 |
| Final touched classes | 66 | 0 | 0 | 66 |

The three red tests are the Operations, Framework and KOR.Drafter `NoRunPathReadsAScratchpadApprovalsFileOrTranscript` guards. All detector/count cases passed. Green adds 21 cases without losing a base case.

Final command, run in this worktree:

```powershell
dotnet test 'Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj' -c Debug --no-restore --filter 'FullyQualifiedName~EphemeralRead' --logger 'trx;LogFileName=temp-read-guard-green.trx' --results-directory 'TestResults/temp-read-guard' -nologo
```

The filter covers `EphemeralReadScanTests`, `EphemeralReadGuardTests`, and `EphemeralReadGitTests`. Final test execution reported 12 seconds (excluding build/discovery). Packages were restored from the local NuGet cache with audit disabled for that invocation, without changing project configuration. The final filtered run also used process-local invalid DB connection sentinels (`KORBRAIN_SQL=ephemeral-scan-offline`, `KOR_ENGINEERINGTOOLS_STANDARDSDB=budget-stop-offline`), restored afterward; the touched cases require no database.

Checks include both slashes/case, multiline and operator joins, Python and PowerShell, comment hits, ordinary temp negatives, exact per-file count growth/removal, source exclusions against real Git, pinned tree versus changed checkout/index, only one grep and one ls-files, Git errors/malformed answers, CLI repeated repos/owed/exit codes, and explicit sibling-absence skip messages. A regression case ensures a multiline match cannot swallow another reader on the next line. A local fixture typo was caught by compilation and corrected before the passing runs.

Artifacts, intentionally untracked: `TestResults/temp-read-guard/temp-read-guard-red.trx` and `temp-read-guard-green.trx` in the same directory.

Executed the built CLI's two-file comparison:

```powershell
dotnet 'Kor.Operations.Framework.Cli/bin/Debug/net8.0-windows/kor.dll' testdiff 'TestResults/temp-read-guard/temp-read-guard-red.trx' 'TestResults/temp-read-guard/temp-read-guard-green.trx'
```

Result: **NO NEW FAILURES** — 0/66 test names failing in new versus 3/45 in red; all 3 red names now pass; 21 new names, none failing; 0 base names missing. Hung cases were **NOT MEASURED** (no blame sequences). This compares the targeted red/green runs, **not** the worker's full-suite baseline/final runs.

Full-suite baseline totals: not supplied (worker ran at `09f31815`). Final full-suite totals and full-suite testdiff: worker-owned and not run here, per your instruction.

## Exact regex forms for the worker's Write/Edit check

These are the runtime .NET patterns; matching uses `IgnoreCase | CultureInvariant`. The worker can preserve case-insensitivity in its check. No `kor check-add` or database write was performed here.

Rule 2:

```regex
claude-asked
```

Rule 3:

```regex
[.]claude[\\/]+projects|[.]claude["']([\s,+/\\()]|["'][\\/]+["']|Path[.](Alt)?DirectorySeparatorChar|os[.](path[.])?sep)*["']projects|transcript_path
```

Candidate-selection Git ERE (case-insensitive; context lines are subsequently classified by the .NET patterns):

```regex
scratchpad|claude-asked|[.]claude|transcript_path
```

## Corrections and boundaries in the brief

- The checkout began clean at `c73bc5e7` (the brief commit), not at `09f31815`; `origin/develop` already resolved to `a118b700`. No scanned main-line refs were moved. Both the main-line and original-base counts are recorded above.
- The specified refs exist locally. No network verification/fetch was needed.
- The KOR-210 `send-set.ps1`/`fetch-set.ps1` examples are under `docs/` and therefore outside the explicitly requested scan. They are not silently marked fixed and cannot have a live allowance under these exclusions. Job 2 still owns that debt.
- `lane_row.py`'s offending path is split across lines 37–38; the context-aware scan catches it at line 37 whether the named file exists or not.
- HandoffGate's actual glob/read uses its `projectsDir` argument; its lexical hit is the contract comment, while `HandoffGateVerb.cs` constructs the default folder. The response does not claim regex/data-flow equivalence.
- Three harmless rule-1 text matches, metadata references, and uncertain exemptions are identified above rather than silently broadening exclusions.
- Repositories absent beside the checkout produce explicit skipped sibling facts. Repositories the CLI cannot scan return 2. Here both sibling repos were present and scanned; there were zero skipped touched tests.
- The requested commit order is preserved with runnable test-only plumbing in A and production promotion in B. The direct user instruction supersedes both full-suite commands in the brief.

Prior art searched: `tools/`, `docs/codex/` (including existing TEMP briefs), and `../KOR.Drafter/db/tools/` for ephemeral/scratchpad/git-grep work; the existing `Capture/Git.cs`, `Records/RepoLocator.cs`, Whole/Stall Git callers, and `ShellOpenGuardTests` supplied the process/discovery and static-guard patterns. No second process wrapper was introduced.

No push, kor installation, hook/settings edit, other-repo edit, check registration or direct database action was performed. Only the requested scanner/CLI, Git helper extension, touched test classes and this response are committed. Full-suite runs in this session: zero; delegated agents: zero; user approval interruptions: zero. Remaining debt is represented by the owed entries, not claimed resolved by this scanner.
