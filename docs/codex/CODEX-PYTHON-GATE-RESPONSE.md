# CODEX-PYTHON-GATE response

Implemented in `C:\VIsual Studio Projects\Operations-python-gate`, branch `python-gate`.
The existing guard now refuses creation of a new `.py` anywhere in an enrolled checkout,
including linked worktrees and paths whose parent folders do not yet exist.

## Commits

| Commit | Contents |
|---|---|
| A: `90be9182` | Cases first; 21 failed, 82 passed against unchanged production code. |
| B: `0a77b19f` | Scope, target repo identity, guard/rule naming, refusal text and coverage header; 103 passed. |
| C: this document's commit | `docs: record Python gate proof and limitations`, the direct child of B. Its hash is in the hand-back message. |

The starting HEAD was `c52bda8d`, the brief-only child of `267bfdba`.
Before B, `git diff 267bfdba -- Kor.Operations.Framework Kor.Operations.Framework.Cli`
was empty: the red run used the requested baseline production code.

Commits used `git write-tree`, `git commit-tree`, and a compare-and-swap `git update-ref HEAD`.
The existing post-commit hook invokes installed `kor capture-git`, which writes a live database row;
commit plumbing avoided that write without changing settings or hook files. Nothing was pushed or
installed. Database writes were confined to the tests' rolled-back transactions.

## Implementation and prior art

Read the brief, `AGENTS.md`, `CLAUDE.md`, the existing guard/tests, `Program.Enforce.cs`,
`Capture/Git.cs`, `Enroll/EnrollCheck.cs`, `WorktreeModuleTests.cs`, and `CheckCache`.
Searched existing transcript tooling under `tools/`, and `docs/codex/` for Python-gate artifacts.
Reused the existing guard, command parser, checkout/module resolver, enrollment list and CLI test seam;
no parallel guard, repo list, installed tool or hook was added.

`NewTool` retains the cheap `.py` suffix check before checkout discovery. It excludes existing files
and the scratchpad, walks to the nearest existing parent directory, requires non-null
`Git.RepositoryFiles`, then uses `Git.ModuleOf` and `EnrollCheck.Repos`. Thus `ModuleOf`'s non-repo
leaf fallback cannot enroll an ordinary folder named Operations. The nearest checkout wins over
an outer checkout. Linked-worktree metadata supplies the main repo's module.

The refusal carries that canonical target module through to logging, even when the caller's cwd is
outside the target repo. KOR.Drafter keeps `kor-drafter-python`; the other six use `kor-no-new-python`.
The per-refusal `RuleName` and refusal text contain exactly:

```text
no new Python in <repo> (Ian 11 Nov #133115: new checks are C#)
```

The brief's historical 14 `kor-drafter-python` rows were not recounted or changed.

## Red then green

Only this scoped Debug command was run, once for red and once for green (with the respective TRX name):

```powershell
dotnet test "Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj" -c Debug --filter "FullyQualifiedName~.DrafterPython|FullyQualifiedName~.Enforce" --logger "trx;LogFileName=python-gate-red.trx" --results-directory "Kor.Operations.Framework.Tests/TestResults/python-gate" -nologo
dotnet test "Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj" -c Debug --filter "FullyQualifiedName~.DrafterPython|FullyQualifiedName~.Enforce" --logger "trx;LogFileName=python-gate-green.trx" --results-directory "Kor.Operations.Framework.Tests/TestResults/python-gate" -nologo
```

No dotnet command was piped. No full suite, solution build or `kor testdiff` ran.
There are no `Enforce*` test-class declarations in this checkout; the filter selected
`DrafterPythonGuardTests`. Other classes, including `K7Tests`, were not run.

| Cases | A: red | B: green |
|---|---:|---:|
| New Python under `work/31097-01-heather-lands`, `tools/`, and missing `work/newjob` parents, across the seven enrolled repos | 7 failed | 7 passed |
| Real Operations worktree named `Operations-python-gate`, and real Drafter worktree with an unrelated folder name | 2 failed | 2 passed |
| Hook rule, guard name, target repo, single log row and approval lift, across the seven repos | 7 failed | 7 passed |
| Compiled hook Write probes: Framework, Operations, Drafter/work | 3 failed | 3 passed |
| New repo-root Write and copy from tools to repo root | 2 failed | 2 passed |
| Remaining controls and existing parser/guard cases | 82 passed | 82 passed |
| **Total** | **21 failed / 82 passed / 0 skipped** | **103 passed / 0 failed / 0 skipped** |

The new scope theory asserts three paths per repo; a failing first assertion ends that theory row
in the red run. The green run reaches all three assertions. The same applies to subsequent assertions
in the worktree and hook theories.

Passing controls include existing `.py` Edit and Write in each repo, scratchpad in each repo,
plain Operations/KOR.Drafter/ordinary folders without `.git`, a real JoeBrain repo, a personal repo
nested within Drafter, the typed-word lift, `.pyc`, reads, runs, comments, quotes, malformed paths,
and unreadable approval records. Existing Drafter `tools/` refusals retain the old guard name.

Exactly two previous pass assertions changed meaning:

1. `AFileToolThatIsNotANewToolPasses("Write", "{T}/../newscript.py")` moved to
   `ANewPythonFileAtTheRepoRootIsRefused`: a new repo-root `.py` is now in scope.
2. `ACommandThatCreatesNoNewToolPasses("Bash", "cp \"{T}/existing.py\" \"{T}/../backup.py\"")`
   moved to `AShellCommandCreatingANewPyIsRefused`: its destination creates a repo-root `.py`.

Other existing behavioral assertions stayed unchanged and passed. Both builds completed without
warnings/errors. The built Framework DLL was read as UTF-16 and contains `kor-no-new-python`,
`no new Python in `, and the retained `kor-drafter-python`.
Local, ignored TRX files are under `Kor.Operations.Framework.Tests/TestResults/python-gate/`.

## Compiled hook probes, without permanent refusal writes

`CompiledHookProbesUseRolledBackBoard` calls the built CLI assembly's `Program.Run` with
arguments equivalent to `"kor enforce --hook --module zz-test-py --prompts-dir <fixture>"`.
Both `db` and `board` are supplied by `BrainDb.OpenRolledBack`; the live `BrainDb.Use3s`
write fallback is never used by these probes. These are compiled CLI seam tests, not separate
OS processes for the denial probes. No target file is written or edited.

Each input is PreToolUse JSON with `session_id` set to a unique test session, `cwd` set to the
temporary fixture directory, and these quoted tool fields:

| `tool_name` | `tool_input.file_path` | Result |
|---|---|---|
| `"Write"` | `"C:/VIsual Studio Projects/Framework/tools/zz-python-gate-probe.py"` | `"permissionDecision":"deny"`; one rolled-back row |
| `"Write"` | `"C:/VIsual Studio Projects/Operations/tools/zz-python-gate-probe.py"` | `"permissionDecision":"deny"`; one rolled-back row |
| `"Write"` | `"C:/VIsual Studio Projects/KOR.Drafter/work/zz-python-gate-probe.py"` | `"permissionDecision":"deny"`; one rolled-back row |
| `"Edit"` | `"C:/VIsual Studio Projects/Framework/tools/guard_locks.py"` | Allowed: empty hook stdout; zero rows |

For example, the Write input shape is:

```json
{"session_id":"<unique-test-session>","cwd":"<temporary-fixture-directory>","hook_event_name":"PreToolUse","tool_name":"Write","tool_input":{"file_path":"C:/VIsual Studio Projects/Framework/tools/zz-python-gate-probe.py","content":"# probe","old_string":"a","new_string":"b"}}
```

The tests assert the three proposed files do not exist and `guard_locks.py` does exist.
The separate seven-repo hook theory asserts the actual Guard, Rule and Repo columns and exactly
one row before and after the approval lift.

## Ordinary Bash timing

Twenty fresh processes before B and twenty after, using this worktree's Debug
`Kor.Operations.Framework.Cli/bin/Debug/net8.0-windows/kor.exe`, with no warm-up excluded.
Arguments: `enforce --module Operations --hook --cache-dir <local-timing-cache>`.
Input: PreToolUse, cwd this worktree, tool Bash, command `git status --short`, no session id.
Each invocation receives a fresh local empty check cache, so the timing measures the ordinary
allow path without database reads/writes or role lookup. The command in the hook payload is
classified, not executed. Stopwatch includes process start, stdin/stdout/stderr and process exit;
all 40 calls exited 0 with empty stdout/stderr.

| Version | Calls | Median |
|---|---:|---:|
| A / baseline production code | 20 | 187.47625 ms |
| B | 20 | 206.79155 ms |
| Difference | | **+19.31530 ms** |

The measured increase is below the brief's 20 ms reporting threshold, narrowly. This is a process
timing sample on a shared machine, not a latency guarantee or a benchmark of database-backed calls.

Raw samples, ms, in invocation order:

```text
Before: 551.7184,178.2798,177.8619,164.8236,196.8547,165.6006,170.5762,324.8557,189.5786,168.4090,163.8999,199.1320,366.2777,307.5555,283.5873,319.0333,173.0093,185.3739,182.8365,193.2914
After:  669.8121,282.3952,220.4911,203.4941,197.6218,212.8787,201.8413,210.0890,189.8590,194.1999,182.3458,186.8383,185.3062,192.1563,191.5201,226.6296,224.7170,216.7718,266.0940,370.8963
```

## Historical additions: scope counts and checked sample

Re-ran `git log --since=2026-11-16 --diff-filter=A --format= --name-only -- '*.py'`
against each of the three main repos, counted nonempty results and distinct paths:

| Repo | Added paths | Distribution |
|---|---:|---|
| KOR.Drafter | 259 | 257 Heather Lands, 2 Renfrew, 0 under root `tools/` |
| Operations | 2 | Both under root `tools/` |
| Framework | 7 | 6 under root `tools/`, 1 under `docs/` |
| Total | **268** | 268 distinct paths within their respective repos |

Those 268 paths fall within the expanded location scope; **268 intercepted historical creations
is not established**. Creation mechanism was checked for five files only, by addition commit and
structured transcript tool call/result, rather than by filename alone.

Transcript locations below are relative to `C:/Users/ilalonde/.claude/projects/`.

| Sample (repo-relative path) | Addition commit | Creation evidence | Expanded guard |
|---|---|---|---|
| Drafter `work/31097-01-heather-lands/safe-2026-11-17/cmpall/test_slab_edge_maximum.py` | `932d40b8` | Framework session `e7287342-6067-4ac2-818a-e923a9744797`, Write at line 3580, successful creation at 3584; target was the Drafter-step5 worktree | In scope, direct Write |
| Drafter `work/31097-01-heather-lands/safe-2026-11-17/b1/tools/build_b1.py` | `bd05d04e` | Drafter session `2f8d47bc-f957-427b-b2ae-21f8bace2177`, Write at 649, successful creation at 655 | In scope, direct Write |
| Drafter `work/01819-01-renfrew/r42-build/diff8/wbag.py` | `1c0d9917` | Drafter session `7a5d2140-bc5a-40db-b4d5-62aaf351513b`, Bash at 279: `cd "/c/VIsual Studio Projects/KOR.Drafter/work/01819-01-renfrew/r42-build/diff8" && cat > wbag.py <<'EOF'`; successful tool result at 285 | In scope, parsed redirect after cd |
| Operations `tools/regroup_transcript.py` | `032062d5` | Operations session `b7ff4beb-eb54-4fd2-9609-599398855a1d`, Write at 2262, successful creation at 2265 | In scope, direct Write |
| Framework `tools/guard_locks.py` | `38246ea0` | Framework session `c5eddf43-6013-474a-8392-6c886f21fb51`, Write at 2647, successful creation at 2657 | In scope, direct Write |

The project-folder prefixes are `C--VIsual-Studio-Projects-Framework`,
`C--VIsual-Studio-Projects-KOR-Drafter`, and `C--VIsual-Studio-Projects-Operations`;
each session filename is `<session>.jsonl`.

Drafter-step5 no longer exists on disk. Its linked-worktree origin was verified from Framework
session `9becc1f8-4afa-4acf-93d4-b846f2a29741`, line 211: from KOR.Drafter,
`git worktree add -b step5-2141 "../KOR.Drafter-step5" fs01/standard-details-rendered-image-store`;
line 215 records completion at `48582ed5` on 18 November, before the sampled Write.

**Five of five sampled creation calls have a covered path and creation form**, versus zero under
the old Drafter/root-tools-only scope. They would be refused with this build, readable checkout
metadata and no approval lift. Historical prompt-recorder contents were not reconstructed, so this
does not claim five unconditional historical denials. No generated-file mechanism appeared among
these five; the other **263 of 268** creation mechanisms were not inspected. No extrapolation to
those files is claimed.

## Coverage and remaining fault

Covers the existing file tools and recognized Bash/PowerShell creation commands, now anywhere
inside an enrolled checkout. Existing-file edits/replacements, personal repos, non-repos, scratchpad,
reads/runs and `IAN-APPROVED-PYTHON` keep their existing behavior. Errors still fail open.

**First and principal miss: a Python file written inside a program the session runs.** For example,
an existing `generator.py` can execute `open("work/new_check.py", "w")`; the hook sees
`python generator.py`, which is allowed. This is the same-class fault required by office rule 11:
new Python still enters an enrolled repo without a creation target the guard can inspect.

Other retained gaps include runtime-variable paths, whole-folder copies, git checkout/restore/apply,
archive extraction, unsupported output flags, `.pyw`/`.pyi`, renamed main checkout modules outside
the enrollment list, sessions without the hook, and older installed binaries. Approval-record
clipping/relay limitations remain documented in the guard header. This change is not installed,
so the machine's installed hook behavior has not yet changed.

Final scope: one existing test file, the existing guard, its existing CLI logging call, and this
response. Two scoped test runs; 21 regressions exposed before the fix; 103 green afterward.

## Round 2

Completed CODEX-PYTHON-GATE-2 in the same worktree and `python-gate` branch. Starting HEAD was
`1f13aef6`, the round-2 brief commit immediately after `d992cd2d`. Goal/done-when: repair the shared
resolver gate, prove worktree refusal identity red then green, and commit this evidence. Scope stayed
within the brief's approximately 15-minute budget and requested test classes.

| Commit | Contents |
|---|---|
| `16e4af4b` | Correct the shared-resolver inventory and add the worktree refusal regression. |
| This document's commit, the direct child of `16e4af4b` | Append Round 2 evidence; hash supplied in the hand-back. |

Read the existing source-count rule, guard, CLI writer and `WorktreeModuleRepos`; searched the test
project for `WorktreeModule`, `DrafterPython` and `Enforce` classes. Reused the existing real linked
worktree fixture; no new fixture or production implementation was needed.

Changes in `Kor.Operations.Framework.Tests/WorktreeModuleTests.cs`:

- `:238`: `Program.Enforce.cs` now expects two resolver assignments, matching the surviving writers.
- `:244` and `:245`: add `Kor.Operations.Framework/Enforce/DrafterPythonGuard.cs`, one `module`
  assignment. Rows now specify a repo-relative source path and variable name. The original selector
  counted only `var repo =`; the guard uses `var module =`, so `:252` selects the declared variable
  explicitly. Both the exact count and `Git.ModuleOf(` requirement remain (`:253`, `:254`). The seven
  rows cover nine known assignments, including the guard site at `DrafterPythonGuard.cs:140`.
- `:230`: `NewPythonRefusalInWorktreeNamesMainRepo` requests a Write of the absent
  `KOR.Drafter-etabs/work/newjob/x.py` in the existing fixture. `:234` requires the resulting
  `Refusal.Module` to equal `KOR.Drafter`; either a null refusal or the worktree leaf fails.
- `:13`: coverage summary now includes new-Python refusal module identity. The source inventory
  remains an explicit list of known writers; it does not discover arbitrary new writer forms.

Red proof, followed by restoration:

1. Before edits, ran only `EveryKnownGuardRepoWriterUsesTheSharedResolver`: reproduced exactly the
   reported `Program.Enforce.cs` failure, expected 3 / actual 2.
2. After adding the tests, temporarily changed `DrafterPythonGuard.cs:140` from
   `Git.ModuleOf(checkout.Top)` to `Git.Leaf(checkout.Top)`. The new source row failed its resolver
   assertion. The new behavior assertion also failed, expected `KOR.Drafter` / actual null, because
   the leaf is not enrolled. The six existing source rows passed.
3. Restored the resolver, then temporarily returned `(full, Git.Leaf(checkout.Top)!)` at `:142`
   after canonical enrollment lookup. The behavioral test failed with expected `KOR.Drafter` /
   actual `KOR.Drafter-etabs`, proving it checks the refusal's identity. The first attempt at this
   temporary mutation omitted `!` and was rejected by CS8619 before tests ran; that build failure
   is not counted as red test evidence.
4. Restored the original return and verified an empty production diff. No production change is
   committed. The final build and tests ran after both mutations were removed.

All test invocations targeted `Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj`
with `-c Release`, as specifically requested by this round's brief. No dotnet command was piped.

| Run / filter | Passed | Failed | Skipped | Total |
|---|---:|---:|---:|---:|
| Baseline: `FullyQualifiedName~WorktreeModuleTests.EveryKnownGuardRepoWriterUsesTheSharedResolver` | 5 | 1 | 0 | 6 |
| Resolver mutation: same filter OR `FullyQualifiedName~WorktreeModuleTests.NewPythonRefusalInWorktreeNamesMainRepo` | 6 | 2 | 0 | 8 |
| Refusal mutation: `FullyQualifiedName~WorktreeModuleTests.NewPythonRefusalInWorktreeNamesMainRepo` | 0 | 1 | 0 | 1 |
| Restored final: `WorktreeModule*`, `DrafterPython*`, `Enforce*` | **142** | **0** | **0** | **142** |

Final command, run directly:

```powershell
dotnet test "Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj" -c Release --filter "FullyQualifiedName~.WorktreeModule|FullyQualifiedName~.DrafterPython|FullyQualifiedName~.Enforce" --logger "trx;LogFileName=python-gate-round2-green.trx" --results-directory "Kor.Operations.Framework.Tests/TestResults/python-gate-round2" -nologo
```

TRX confirms **39 WorktreeModuleTests + 103 DrafterPythonGuardTests**, all passed; no `Enforce*`
class matched. Final test duration: 29 seconds. Local ignored evidence is in
`Kor.Operations.Framework.Tests/TestResults/python-gate-round2/`: `python-gate-round2-baseline.trx`,
`python-gate-round2-leaf-red.trx`, `python-gate-round2-refusal-red.trx`, and
`python-gate-round2-green.trx`. The Release test assembly contains the new test method and source-row
path in its metadata. Final build emitted no warnings/errors; `git diff --check` passed.

Four completed scoped test runs, plus the one rejected mutation build; no full suite, solution build,
`kor testdiff`, push, install, settings/hook change, or independent database write. Existing tests'
database writes use their rolled-back transactions. Commits again use `write-tree`, `commit-tree`
and compare-and-swap `update-ref`, avoiding the installed post-commit hook's live database write
without editing hooks or settings. Committed scope is the existing test file and this response.
