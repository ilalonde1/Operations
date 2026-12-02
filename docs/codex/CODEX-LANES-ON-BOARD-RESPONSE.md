# Lane lifecycle on the board — response, 1 December 2026

Implemented and committed on `lanes-on-board` in `Operations-lanes`. Nothing pushed or installed. No migration,
external Framework edit, settings edit or hook edit. Live test writes were rolled back; no lane event or Evidence
change was retained.

Goal: make a lane's launch, committed brief and exit durable in the existing database. Done when the three verbs,
their rejection/error paths, event/Evidence atomicity and rollback have executable evidence. Budget/scope: one Codex
session, local worktree, the two named external Framework files read-only, and KorStandards reads/rolled-back tests.

## Commits and scope

- A: `a818f493` — contract cases first. The production sources were still identical to `09f31815`; verified with
  `git diff 09f31815 HEAD -- Kor.Operations.Framework Kor.Operations.Framework.Cli Kor.Operations.Framework.Tests`
  before committing A. The initial worktree HEAD was `42df040e`, which added the brief after `09f31815`.
- B: `8fefcfb6` — implementation, two additional edge cases and fixture corrections. A was not amended.
- C: this response, committed last.

Both commits used plain `git commit`. Neither hook refused. Source changes are confined to Framework, its CLI and
its tests. The only documentation addition is this response.

Prior-art searches covered `tools/`, `docs/codex/`, Framework capture/board/proof code, CLI dispatch, and the named
guard tests. Reused `Git`, `RecordStore.BlobAt`, `BrainStore.Insert`, `BrainStore.CurrentSession`, `BrainDb` and the
existing Board login. Read `launch.sh` and `lane_row.py` at the paths in the brief; their current producer/consumer
formats disagree as described. Did not repeat the claimed whole-Framework/KOR.Drafter search or verify the claimed
77-line historical log census: those are outside the two-file external read scope.

## Verbs and exits

```text
kor lane start --name L --row N --brief PATH --cwd DIR [--model M]
kor lane exit --name L --row N --rc RC [--json PATH]
kor lane show [--row N] [--running]
```

`start` validates a regular Git-tracked file against HEAD, its index entry and its working contents. It rejects
untracked/staged-new briefs, staged edits, staged deletion, modified working contents (including assume-unchanged),
symlinks, absent HEAD and closed/missing board rows. Git operational failures are errors, not claims that a brief
is absent. The brief detail records repository name, relative path, full commit SHA and blob SHA. `cwd` is absolute;
model, machine and the Windows parent-process PID are recorded. `Session` comes from `BrainStore.CurrentSession()`;
outside a session it is NULL and detail says `launched outside a session`.

`start` emits `LANE STARTED: <L> row <N> event #<id>`. It appends
`HH:mm lane <L> started from <repo>:<path>@<commit7> (event #<id>)`.

`exit` records the newest matching start ID, rc and optional output file path/byte size. With no start it still
records, says `no start recorded` in detail, and succeeds. Missing/unreadable output metadata does not discard an
exit; size is NULL with an explanation. An existing done/dropped row can receive exit Evidence without changing
State. If the row itself is missing, the exit event is retained, with an explicit missing-Evidence note and warning.
It emits `LANE EXITED: <L> row <N> event #<id>` and, when the row exists, appends
`HH:mm lane <L> exited rc=<RC> (event #<id>)`.

`show` reads only `brain.Event`; groups by case-sensitive lane name plus row; displays the newest start, brief,
machine, timestamps and exit rc, or `RUNNING age=<minutes>m`. An orphan exit displays `NO START RECORDED`.
`--running` excludes exited/orphan entries. Results are read/rendered before printing so a failed read does not
produce an empty successful list.

Exit codes: **0** recorded/displayed/help; **2** invalid arguments, an uncommitted/changed brief, or closed/missing
start row; **1** database, filesystem or operational Git failure. `--hook` cannot make a lane failure exit 0.

## Login, transaction and guards

Read-only permission query as `Login.Board` returned:

| Database user | INSERT brain.Event | SELECT brain.Event | UPDATE oversight.Commitment |
|---|---:|---:|---:|
| opportunities_app | 1 | 1 | 1 |

**One Board connection and one transaction write the event and Evidence. There is no two-unit gap.** The normal
CLI commits only after both writes succeed, then prints its acknowledgement. Tests supply `OpenRolledBack(Board)`;
neither command nor store commits that caller-owned unit. `SqlLaneStore.Record` also uses a savepoint so a failed
Evidence append removes the just-inserted event even within a caller-owned transaction. Row locks serialize the
row-state check and newest-start selection with lifecycle writes on the same row.

`BoardEvidenceStore.Append(BrainDb db, int row, string line)` is the public, shared CASE/NCHAR(10) append. It preserves
existing Evidence, checks exactly one updated row, updates `UpdatedAtUtc`, masks secret-shaped text and does not
change State. The caller supplies the timestamped line and applies its own row-state policy. Event insertion uses
the existing masking in `BrainStore.Insert`.

`LauncherVerbsAreNotRawSqlEvidenceOrBudgetWrites` checks both Bash and PowerShell forms of start/exit:
`WholeGate.DoorOf` returns `None`; `SqlWriteCutGuard.DecideBudget` returns null. The internal parameterized Evidence
UPDATE is not shell SQL inspected by those guards. No guard was loosened. These are in-process checks of those
guards, not a claim that the external launcher has already been rewired or run in an installed session.

## Targeted proof and worker-owned full suite

The user's explicit instruction supersedes the brief's full-suite commands. **No full suite was run here.** The
worker owns the base full run at `09f31815`, the final full run and their two-file `kor testdiff`. Their full-suite
counts/TRXs were not supplied in this worktree, so no full-suite numbers or verdict are invented here.

Executed, in Debug, against just the new test classes:

```powershell
dotnet test Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj -c Debug --filter 'FullyQualifiedName~LaneCases|FullyQualifiedName~LaneLiveTests' --logger 'trx;LogFileName=lane-red.trx' --results-directory TestResults/lanes -nologo
dotnet test Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj -c Debug --filter 'FullyQualifiedName~LaneCases|FullyQualifiedName~LaneLiveTests' --logger 'trx;LogFileName=lane-green.trx' --results-directory TestResults/lanes -nologo
dotnet Kor.Operations.Framework.Cli/bin/Debug/net8.0-windows/kor.dll testdiff TestResults/lanes/lane-red.trx TestResults/lanes/lane-green.trx
```

Base-source result: **29 failed, 0 passed, 0 skipped**. Missing new API assertions made these executable red cases
rather than compiler errors. `ShowClosedDatabaseReturnsOneEvenWithHook` also exposed the existing unknown-verb
fail-open behavior: expected 1, actual 0.

Green result: **31 passed, 0 failed, 0 skipped** (reported duration 1m11s). Two-file testdiff exited 0:
**NO NEW FAILURES**; 29 formerly failing names now pass; two new names pass; no base names missing. No blame
sequence was supplied, so the comparison does not measure started-but-unfinished cases.

Cases by name (prefix `Kor.Operations.Framework.Tests.`; variants grouped here, individually named in the TRXs):

| Class and method | Variants | A red -> green |
|---|---:|---|
| LaneCases.UncommittedBriefRefusesWithoutWrites | staged false/true | 2 -> 2 passed |
| LaneCases.ModifiedTrackedBriefRefusesEvenWhenAssumeUnchanged | false/true | 2 -> 2 passed |
| LaneCases.StagedChangeRefusesEvenWhenWorkingFileMatchesHead | 1 | 1 -> 1 passed |
| LaneCases.ClosedOrMissingRowRefusesWithoutWrites | done/dropped/null | 3 -> 3 passed |
| LaneCases.GoodStartRecordsBriefIdentityContextAndOneEvidenceLine | launch-session/null | 2 -> 2 passed |
| LaneCases.ExitWithoutStartIsRecordedWithNoStartNotice | 1 | 1 -> 1 passed |
| LaneCases.ExitRecordsOutputMetadataEvenWhenFileIsMissing | exists false/true | 2 -> 2 passed |
| LaneCases.ShowListsRunningAgeThenExitAndFiltersByRowAndRunning | 1 | 1 -> 1 passed |
| LaneCases.ReusedNamePairsExitWithNewestStartAndHidesOlderStart | 1 | 1 -> 1 passed |
| LaneCases.ExitStillRecordsWhenRowIsDone | 1 | 1 -> 1 passed |
| LaneCases.ShowDatabaseErrorReturnsOneWithoutPrintingAnEmptyList | 1 | 1 -> 1 passed |
| LaneCases.InvalidArgumentsReturnTwoWithoutWrites | zero row; invalid/missing rc; invalid/duplicate row; typo | 6 -> 6 passed |
| LaneCases.GitFailureIsAnErrorNotAClaimThatTheBriefIsUncommitted | 1 | 1 -> 1 passed |
| LaneCases.HelpAndDispatcherExposeTheVerbsAndCoverageLimits | 1 | 1 -> 1 passed |
| LaneCases.LauncherVerbsAreNotRawSqlEvidenceOrBudgetWrites | Bash/PowerShell | 2 -> 2 passed |
| LaneLiveTests.StartExitReadBackAsBoardInOneUnitAndRollbackLeavesNothing | 1 | 1 -> 1 passed |
| LaneLiveTests.ShowClosedDatabaseReturnsOneEvenWithHook | 1 | 1 -> 1 passed |
| LaneCases.MissingRowDoesNotLoseAnExitEvent | 1 | added in B, passed |
| LaneLiveTests.EvidenceFailureRollsBackTheEventWithinTheCallersUnit | 1 | added in B, passed |

After that green run, final inspection found that `--hook` before `start` could prevent the parent-PID lookup.
The dispatcher now removes the flag before identifying the action; the live start case exercises that ordering and
asserts a positive PID distinct from the current process. Reran only the affected class:

```powershell
dotnet test Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj -c Debug --filter 'FullyQualifiedName~LaneLiveTests' --logger 'trx;LogFileName=lane-live-final.trx' --results-directory TestResults/lanes -nologo
```

Final live result: **3 passed, 0 failed, 0 skipped**, 4 seconds. No production changes followed this run.

Additional executed smoke checks: the local Debug DLL's `lane --help` lists all three verbs and limits;
`lane show --running` exits 0 with `no lanes running`. `git diff --check` passed. TRXs remain in the ignored local
`TestResults/lanes/` directory for the worker; they are not represented as full-suite artifacts.

Optional cleanup of the failed run's generated Git fixtures was rejected by automatic approval review with only
`blocked by policy` as its reason. No alternate deletion was attempted. Those ignored fixtures remain under
`obj/lane-tests/`; they are not tracked changes.

## Live read-back, before and after

Initial SELECT: row **2092**, Owner **Framework**, State **open**, Evidence length **1384**; zero gate events whose
Outcome matches `lane-%`. Measured length is SQL `LEN`, not bytes.

| Run | Before: events / Evidence length | Inside transaction | After rollback |
|---|---|---|---|
| 31-case green run | 0 / 1384 | events #86205 and #86206; 2 / 1597; exactly two appended lines | 0 / 1384; both event IDs absent |
| Final live-only run | 0 / 1384 | events #86209 and #86210; 2 / 1597; exactly two appended lines | 0 / 1384; both event IDs absent |

The tests read both event outcomes and JSON, check the exit's started-event ID, check the Evidence prefix is
unchanged, and read both event IDs again after rollback. The separate failed-append case verifies its event is
already gone while its outer transaction is still open. SQL identity values can advance despite rollback; no test
event row was retained.

## Exact later integration lines — worker-owned external edits

These are integration instructions, not claims that the installed `kor` already has these verbs. CLI argument
contracts were verified against the local Debug build; no real lane was launched. The Framework paths in the brief
exist, including `lanes/2026-11-19/launch-detached.ps1`.

In `launch.sh`, after preflight and `cd "$cwd"`, inside the model loop immediately before the Claude invocation:

```bash
kor lane start --name "$name" --row "$row" --brief "$brief" --cwd "$cwd" --model "$model" || exit $?
```

Immediately after the existing `rc=$?`, before fallback/break logic:

```bash
kor lane exit --name "$name" --row "$row" --rc "$rc" --json "$D/$name-$model.json" || exit $?
```

Use the stable lane name; model is a separate recorded field. A fallback launch under the same name gets a new start
and its exit pairs with that newest start. Every actual brief, including any generated continuation, must first be
committed. The existing continuation branch writes an uncommitted `*-opus-brief.txt`; enabling that branch without
changing its preparation would now correctly fail the start check. The current model loop contains only `opus`.

`launch-detached.ps1` continues to wrap `launch.sh` with the same four arguments; no additional `kor lane` call belongs
in the wrapper, since that would double-record the launch. Its child `launch.sh` executes the exact two lines above.

For `lane_row.py board`, replace the historical started.txt discovery path with the CLI result (and import subprocess):

```python
return subprocess.run(["kor", "lane", "show"], check=False).returncode
```

For a running-only caller:

```python
return subprocess.run(["kor", "lane", "show", "--running"], check=False).returncode
```

This removes dependence on the stale Temp path and incompatible launch regex. `lane show` is the lifecycle view; it
does not supply the old board State/UpdatedAtUtc/staleness report. A worker retaining that report must still join its
board reads; it must not parse started.txt as the launch authority.

`lane_row.py report` also updates State/BlockedOn/ClosedAtUtc, which is outside these three lifecycle verbs. No
unsupported `kor lane report`/`kor board evidence` command is advertised here. Its future C# command adapter should
retain those policies and use this exact append call in the same Board unit:

```csharp
BoardEvidenceStore.Append(db, row, line);
```

That is the reusable method requested by the brief; adding a general report CLI and replacing the Python report
writer remain the worker's later step.

## Coverage limits, corrections and process review

Headers/help state: hand-started lanes without `kor lane start` are invisible; a launcher killed before recording
exit remains RUNNING indefinitely; age is displayed with no reaping; a SHA identifies the brief but does not prove
it was read; name reuse on the same row hides an older unexited start and pairs exit with the newest start. Validation
does not lock the brief until Claude reads it, so changing it after validation remains a same-class miss. External
writers can also supply misleading events. No claim is made that these verbs prove a lane's work or identity.

Corrections to the brief: `Program.TestBaseline.cs` and `Program.Board.cs` are under `Kor.Operations.Framework.Cli`,
not the library; starting HEAD was the brief commit above the cited base; full-suite work was explicitly assigned to
the worker by the user's message. The Board login's event permission is verified, not assumed. The generic Python
report cannot yet be replaced by one of the three lifecycle verbs without losing its distinct state-update behavior.

Scorecard: one Codex session, no delegated sessions, no full-suite reruns, no permission/decision round trips, no
deployment or external messages. Token/dollar accounting is unavailable. Checks caught a nullable repository-name
build error and two fixture defects (read-only Git object cleanup and `LEN(nvarchar(max))` returning Int64). These
were fixed in B without changing A's assertions; the initial green attempt was 16 passed / 13 failed before fixture
correction. Self-review caught the hook-position PID case; the final live check covers it. No user-discovered fault.

Review: the red API fixture did not exercise its cleanup/SQL-length paths until implementation existed. The useful
process improvement is to reuse the existing Git fixture cleanup convention and preserve SQL length types from the
schema when constructing future red cases. The worker still owes the explicitly reserved full-suite comparison and
external launcher/report integration; the local implementation and targeted proof are complete.
