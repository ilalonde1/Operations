# Run owner round 2 response — 28 November 2026

Completed the four round-two items. Ordinary calls from a session without an owned record do not query processes.
An owner's warning query is limited to once per eligible run per 30 minutes. W8 uses successful process output even
when stderr contains a warning. Launches with no matchable target no longer create records. `literal_build_paths`
is unchanged, with an additional cross-tree refusal case.

## Commits and scope

- Cases: `daced58e` — `run owner round 2: cases (codex)`, tests alone, committed before implementation.
- Change: `d0fb1e34` — `run owner round 2: bound owner queries and preserve W8 (codex)`.
- This response is committed last, separately. The cases commit was not amended.

Work stayed in `C:\VIsual Studio Projects\Operations-run-owner`, branch `run-owner`.
Starting HEAD was `8c95d543`, the round-two brief immediately after `3c67ddb0`.
Before the red run, compared the guard source against `git show 3c67ddb0:tools/claude_bash_guard.py`:
identical after line-ending normalization. No reset or merge was needed.

Goal: remove ordinary-call process-query overhead without weakening W8 or creating unmatchable run records.
Done when: cases fail on round one, cases committed alone, fixes pass, real-CIM timing meets 20 ms, response committed.
Budget: the inherited brief leaves effort unbudgeted; scope remains these four items and their validation.

Read both preceding run-owner documents, AGENTS.md, CLAUDE.md and HOW-WE-BUILD.md. Searched `tools/`, `docs/codex/`,
the preserved `.run-owner-checks/`, and KOR.Drafter's `db/tools/` for ownership, busy-tree and validation helpers.
Reused the existing guard, harness, per-record locking and previous validation layout. The sibling search found no
additional matching helper. Read Framework's existing refusal logger to verify the fixture/no-database-write boundary.

No push, installation, settings/hook change, database write, or change to another session's process was made.
No C# changed; no .NET build/test, full solution or kor suite was run. `.run-owner-checks/` remains for the coordinator.

## Changes

`RunRecords.warning_due` checks session, known promise, strictly more than twice the promise, and cadence using
record metadata alone. `warnings` returns without a process query when no owned run is eligible.

The optional version-1 record field `last_checked_at_utc` records a claimed query window. Under the existing record
lock, the guard re-reads eligibility and persists that timestamp **before** querying. This prevents stale readers
from repeating the query and throttles unsuccessful, empty, unreadable or ambiguous snapshots too. Checking
`last_warned_at_utc` as well preserves round-one warning cadence. A storage failure quietly skips the warning check.

Eligible runs share one snapshot per invocation. W8's build/test/publish path still queries regardless of the warning
cooldown and shares its snapshot with warning handling. Warning text, refusal text and Matched owner logging are unchanged.

`processes()` now ignores stderr when the exit code is zero and stdout parses. Nonzero exit, timeout, exception or
malformed JSON still returns an unavailable snapshot. Successful empty stdout remains an empty snapshot.

`remember()` now skips writing when `run_targets()` returns no targets. This includes a pathless solution build at
the repo root and an explicit `.sln` argument. I chose **no record**, because attributing any later process in the
whole tree to that launch would widen ownership beyond the existing project-overlap evidence. W8 still checks and
refuses a busy tree. A pathless command in a project folder retains its matchable record and pruning behavior.

No edits to `literal_build_paths`; a source-segment comparison against `3c67ddb0` confirmed this. The new preservation
case assigns an absolute `$projectRoot`, runs from another tree, and requires W8 to refuse the target tree's busy process.

## Red then green

Final cases-only red run on the unchanged `3c67ddb0` guard: **15 of 35 passed, 20 failed**, exit 1.
The implementation then passed **35 of 35** new cases and **46 of 46** preceding ownership cases, exit 0.

| New checks | Round-one result | Fixed result |
|---|---:|---:|
| Query eligibility, cadence, stale readers, failed/ambiguous snapshots, per-run timing | 4/18 | 18/18 |
| Production reader: stderr, nonzero exit, malformed stdout, timeout, exception, empty output | 4/6 | 6/6 |
| Pathless/solution launches and W8 neighbors; implicit project attribution/pruning | 6/10 | 10/10 |
| Absolute variable targets another tree | 1/1 | 1/1 |
| Total | 15/35 | 35/35 |

The variable case is deliberately a preservation check, already green on round one. Four preceding ownership-case
timestamps were moved to the next eligible query windows in the cases commit; they continue to exercise pruning
and unreadable/failed snapshots rather than accidentally testing a skipped query.

Final complete bash suite: **345 of 345**, exit 0 (`python -B tools/claude_bash_guard_test.py`).
Then ran the remaining guard suites sequentially:

| Suite | Result |
|---|---:|
| absence | 30/30 |
| api | 14/14 |
| asked | 15/15 |
| bash sample | 28/28 |
| grep sample | 16/16 |
| logging failure isolation | 21/21 |
| instrument | 19/19 decisions, 5/5 detections |
| look | 119/119 |
| prior art | 55/55 |
| run sample | 63 checks, 0 failures |
| SQL schema | 8/8 |

TEMP/TMP/LOCALAPPDATA were isolated under this worktree. As in round one, the runner redirected the API/asked suites'
hard-coded GUARD/RECORDER assignments to worktree files without editing those suites. Absence/look used their
documented `KOR_GUARD_BLOCK=1` mode. No claim is made about their default advisory-mode expectations.
`git diff --check` passed. Logs are in `.run-owner-checks/round2/`.

## Real-CIM timings and process check

Five full guard subprocess invocations per cell, timed with `perf_counter`, using `git status --short` hook input
except the final build row. Real CIM was enabled throughout; no `KOR_GUARD_PROCS` override. Each condition used an
isolated LOCALAPPDATA directory. Both revisions saw the same owned, hidden copy of Windows `cmd.exe` named
`testhost.exe`, waiting on stdin in a scratch project. No build ran. Each no-record group had one untimed warm-up.

| Call/record state | `3c67ddb0` median ms | Fixed guard median ms |
|---|---:|---:|
| Ordinary call, no record | 91.426 | 87.446 |
| Ordinary call, another session's record | 1,598.507 | 91.200 |
| Owner, under twice its promise | 1,640.349 | 91.045 |
| Owner, overdue and eligible to query | 1,670.031 | 1,682.839 |
| Owner, inside warning cooldown | 1,596.311 | 91.351 |
| Build while the tree is busy | not measured | 1,610.749 |

Fixed foreign-record overhead: **3.754 ms**, below the required **20 ms**. These are this machine's samples, not
a replacement for the coordinator's 58/1,667 ms measurements. The expensive query still costs about 1.68 seconds
when an owner is eligible, and about 1.61 seconds on the measured build refusal path.

For the five independent due-owner samples, reset cadence/observation fields before each sample, retaining the actual
launch timestamp and promise. The cooldown samples reused the last warned record without resetting it. The under-2x
group used a two-hour promise. Raw samples and exact denial/warning text are retained in:

`.run-owner-checks/round2/real-cim-1795902489061540500/evidence.json`

Probe PID **34796**, CIM creation **2026-11-28T21:48:10.8387000Z**, recorded start **21:48:09.194245Z**.
W8's five build checks denied and named `round2-real-owner`. The owner received the overrun warning in each due
sample and no warning during cooldown. Sending `exit` to this owned child's stdin ended it normally, exit 0.
The next pathless build check pruned its observed record and wrote no replacement: **zero records** in that check's store.

The first timing attempt stopped on an assertion: its description used `1 second`, which the existing duration parser
does not recognize, so the promise was unknown. Corrected the fixture to supported `1 sec` and asserted the stored
promise before launching the probe. That first owned child also exited via stdin; the production parser was not changed.

## Coverage limits and scorecard

Covered: actual main() decisions, query counts, persisted cadence, stale-reader exclusion, per-run scheduling,
failed-snapshot throttling, stderr handling, no-target recording, the unchanged variable resolver, and real CIM
attribution/warning/pruning. Stale readers are simulated; simultaneous OS-process lock contention is not stress-tested.

Not covered: deployment, two live Claude sessions, real .NET output locks, successful production logging, large record
populations, arbitrary shell evaluation, or solution-to-project expansion. No-target launches intentionally have no
owner warning/attribution. Old targetless records from round one still expire at 24 hours; this change prevents new ones.
Pruning now waits for a build query, an eligible owner query, or age expiry; ordinary unrelated calls do not check liveness.
A failed eligible owner query delays retry until the next 30-minute window. There is no background monitor or atomic
reservation between launches. Existing process/project filters and multi-command single-root limits remain.

Same-class miss: a build launched outside the guarded tools has no owner metadata; W8 can still see its process but
reports owner unknown. Ownership remains correlation, including the pre-existing risk of matching a later unguarded
run of the same project to an old unobserved record.

Scorecard: one session, no sub-agents, two focused red executions while finalizing cases, one focused green run,
one complete bash run, one remaining-guard pass, two timing attempts (one fixture correction), zero real builds.
No user intervention was required. Token/dollar cost is not available. Review finding: warning-count tests alone
missed the round-one cost; the harness now asserts process-query counts as well as warning cadence.
