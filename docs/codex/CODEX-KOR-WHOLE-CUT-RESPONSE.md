# kor whole cut — implementation and proof

The default now refuses only for a named record read cut: W1 at an accounting door, W3 at a board close.
`--enforce all` retains the original rules. All 325 WholeGate results pass, including the 298 existing
results with no assertion changes. Three real-session replays fall from 15 refusals to 2; All's replay
output is byte-for-byte identical to the baseline on each session.

**Required full live-suite comparison is pending, not verified.** The brief says both “do not write
any database (SELECT only)” and to run the full live Framework suite. That suite performs writes in
`BrainDb.OpenRolledBack` transactions; rollback does not make those SELECTs. Clarification was requested
before running them. No answer had arrived when this response was prepared. The filtered testdiff
below is explicitly not a substitute for the required full-suite comparison.

## Commits and scope

| Commit | Contents |
|---|---|
| A `db8e6df2` | `WholeGateCutTests.cs`, cases only. 16 failed / 11 passed on the unchanged baseline. |
| B `e0e38c34` | Immutable enforcement choice, refusal filter/text, CLI option and defaults, explicit All in old tests. |
| C | This response, commit titled `kor whole cut C: record cases, replays and pending live-suite approval (codex)`. |

Work stayed in `C:\VIsual Studio Projects\Operations-kor-whole-cut`, branch `kor-whole-cut`.
Starting HEAD was `3b1632fa`, not `7713e44b`: the two intervening commits only add/update this brief.
`git diff 7713e44b --stat` before edits showed only the brief. Baseline binaries were built before
adding cases and retained under `TestResults/whole-cut/base-bin`.

No push, install, deployment, persistent setting/hook edit, or database mutation was performed.
The installed post-commit hook would write `brain.Event`; each local commit used a command-scoped
`git -c core.hooksPath=TestResults/whole-cut/no-hooks commit ...` pointing at an empty directory in
this worktree. No hook file or Git configuration was changed.

Prior art searched: `tools/`, `docs/codex/`, Framework WholeGate/transcript code, all seven existing
WholeGate test files, CLI context/whole/options/testdiff code, and existing CLI hook test seams.
Read `AGENTS.md`, `CLAUDE.md` and `docs/HOW-WE-BUILD.md`. Reused `tools/SqlQuery/oq.py` for SELECTs,
`whole --replay`, `testdiff`, and BudgetWarnTests' closed-connection Board seam. No new external tool.

## What changed

- `WholeGate.cs:1111`: `WholeEnforcement { CutRecordOnly, All }`, passed into `WholeLedger` with
  default `CutRecordOnly`, stored in a readonly instance field. No mutable static enforcement state.
- `WholeGate.cs:1133`: `IsCutRecord` requires a stored record identity and the named `CutRecordLabel`.
  The same constant labels the original record-hole creation. No regex or collection rule was removed.
- `WholeGate.cs:1430`: `Judge` filters eligible flags once. W1 uses that set; W3 uses its recent open
  flags and, by default, only `door.Close`. W2/W4 require All. Cut-mode refusal text names/requests
  only the affected records. All retains the original text and rule order.
- `Program.Whole.cs:19`: parses `--enforce all|cut-record`; missing option defaults to cut-record.
  Both ledger construction sites receive it, including `WholeRefusal -> WholeDecide` inside
  **`kor context --hook`**, and standalone whole hook/replay. CLI valued options and help are updated.
  Hook JSON and logging implementation remain unchanged.

The 140 existing Fact/Theory methods produce 298 results. Their only edits are these **27 constructor
sites** passing `WholeEnforcement.All`, verified by comparing each complete file with the baseline
after exactly that replacement:

| File | Methods | Constructor sites |
|---|---:|---:|
| WholeGateTests.cs | 80 | 1 |
| WholeGateRound4Tests.cs | 20 | 1 |
| WholeGateRound5Tests.cs | 14 | 2 |
| WholeGateRound5EvidenceTests.cs | 5 | 5 |
| WholeGateRound6Tests.cs | 2 | 1 |
| WholeGateRound6CutTests.cs | 6 | 1 |
| WholeGateRound7Tests.cs | 13 | 16 |
| **Total** | **140** | **27** |

## Cases: baseline then implementation

All cases below are in `WholeGateCutTests.cs`, committed before production changes. Its small
reflection constructor helper lets A compile/run against the old assembly, and passes the actual
enum into the new constructor when present. No production compatibility shim was introduced.

| Case | Baseline | New |
|---|---|---|
| Actual 12293 cut command, then board close: W3; same-record uncut read clears it | pass | pass |
| Same cut then reply: W1; whole read clears it | pass | pass |
| Actual 12293 SendMessage shape: W1; whole read clears it | pass | pass |
| Same cut then task-return Record door: W1; whole read clears it | pass | pass |
| `47 failed`, board close; also refuses under All | FAIL | pass |
| `117 of 119 passed`, reply; also refuses under All | FAIL | pass |
| Reviewer's `Not checked whether turbine bearings exist.`, close; All refuses | FAIL | pass |
| Explain 47 failures away as noise; W2 under All | FAIL | pass |
| Whole-of-37 numeric range from a cut output; W4 under All | FAIL | pass |
| Open count flag, expensive step; W3 under All | FAIL | pass |
| Open count flag, task return; W1 under All | FAIL | pass |
| Open cut-record hole, expensive step; W3 under All | FAIL | pass |
| Count + reviewer hole + record cut: close names only record and asks only for it | FAIL | pass |
| Reprint count/hole four times: no refusal; flags still collect, renew and discharge | FAIL | pass |
| Accounting allows reply, close still refuses, unrelated record does not discharge | pass | pass |
| `kor record` remains recovery in both modes | pass | pass |
| `context --hook`, no enforcement flag, count close allowed | FAIL | pass |
| `context --hook`, no enforcement flag, cut-record close refused | pass | pass |
| `context --hook --enforce cut-record`, count close allowed | FAIL | pass |
| `context --hook --enforce all`, count close refused | pass | pass |
| `whole --hook`, no enforcement flag, count close allowed | FAIL | pass |
| `whole --hook`, no enforcement flag, cut-record close refused | pass | pass |
| `whole --hook --enforce cut-record`, count close allowed | FAIL | pass |
| `whole --hook --enforce all`, count close refused | pass | pass |
| `whole --replay`, no enforcement flag, count reply allowed | FAIL | pass |
| `whole --replay --enforce cut-record`, count reply allowed | FAIL | pass |
| `whole --replay --enforce all`, count reply refused | pass | pass |
| **Total** | **16 failed / 11 passed** | **27 passed** |

The eight parked-rule scenarios assert the All refusal first, so their red result proves the
enforcement difference rather than an inert fixture. The hook cases parse the existing JSON shape,
check the reason's key, and prove one refusal log attempt versus zero on allow using a closed SQL
connection. They never execute the fixture commands or reach a database. Committed log persistence
is not claimed by this seam; the production logger was not changed.

**Brief correction — `kor record`:** it is already exempt as a recovery command in `DoorOf`, in All
as well as cut-record. An All refusal for a standalone `kor record` cannot be asserted while also
preserving today's behavior. The tests preserve its allow in both modes, and separately pair
`python kor_task.py return 2415`, the actual Record accounting door, under both modes.

12293 was read by SELECT from `oversight.GuardRefusal`, then from its transcript: session
`5459fe31-a69e-4be4-9db7-6aaf235943a1`, call L1698, result L1701, SendMessage L1721. The fixture keeps
the actual reader command and returned body, including `head -5 | cut -c1-160` and the quoted path.

## Build, suites and testdiff

Only Framework tests and their Framework/CLI project dependencies were built, in Debug. No solution
build. Initial build: 0 warnings / 0 errors. Dotnet commands were redirected directly to files, not
piped; their exit codes were saved and propagated.

Commands actually run (proof root `P = TestResults/whole-cut`):

```text
dotnet build Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj -c Debug -nologo
dotnet test Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj -c Debug -nologo --filter FullyQualifiedName~WholeGateCutTests --logger "trx;LogFileName=red.trx" --results-directory TestResults/whole-cut
dotnet test TestResults/whole-cut/base-bin/Kor.Operations.Framework.Tests.dll --filter FullyQualifiedName~WholeGate --logger "trx;LogFileName=whole-base.trx" --results-directory TestResults/whole-cut
dotnet test Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj -c Debug -nologo --filter FullyQualifiedName~WholeGate --logger "trx;LogFileName=whole-green.trx" --results-directory TestResults/whole-cut
dotnet Kor.Operations.Framework.Cli/bin/Debug/net8.0-windows/kor.dll testdiff TestResults/whole-cut/whole-base.trx TestResults/whole-cut/whole-green.trx
```

```text
Cases before implementation: Failed: 16, Passed: 11, Skipped: 0, Total: 27; exit 1
Baseline WholeGate:           Failed: 0, Passed: 298, Skipped: 0, Total: 298; exit 0
New WholeGate:                Failed: 0, Passed: 325, Skipped: 0, Total: 325; exit 0
failures in both: 0; only in new: 0; failing in base, passing in new: 0
tests only in new: 27 (0 of them failing); base tests missing from new: 0
VERDICT: NO NEW FAILURES - 0 of 325 test names failing in new, every one also failing in base (0 of 298); hung cases NOT MEASURED (no blame sequence on both sides)
```

The first implementation run caught missing registration of `--enforce` in the CLI's valued-option
list: three new All CLI cases failed while the existing 298 cases passed. Registering the option
made all 325 pass. No old assertion changed.

**Full Framework base run / new run / full testdiff: NOT RUN, pending clarification of test writes.**
The database was reachable for the successful SELECT of all seven requested refusal rows.
The brief's live baseline of 47 failed results / 44 failing names has not been reproduced in this
session and is not presented as measured evidence. Baseline binaries are preserved for that run.

Framework DLL SHA-256:

- Baseline: `21165f7d9e8cdc8136806bbab08e287d687ef58e6b2e6b97a994abe4ef61d6db`
- New: `ab0b7b063b38e4c2e4746e17e7f255692850d177eabec61e5b450bc1e03a49d9`

## Real transcript replays

Picked from the GuardRefusal sessions above. Complete local copies were frozen in P before replay;
the original files under `C:\Users\ilalonde\.claude\projects` were not edited. Each was run using
the built CLI with literal `whole --replay <path> --enforce all`, then `whole --replay <path>` for
the default. Also ran the retained baseline CLI on each copy and compared its complete output
with the new All output: identical on all three.

| Session | Frozen lines | Flags in both modes | Doors in both modes | All refusals | Cut-record refusals |
|---|---:|---:|---:|---:|---:|
| Framework `5459fe31-a69e-4be4-9db7-6aaf235943a1` | 5014 | 34 | 155 | 7 | 1 |
| Operations `d6f5fd54-d1f4-4657-9df3-6a10a66f615a` | 5132 | 7 | 81 | 3 | 0 |
| Operations `b29f5df2-ed21-42c4-ad03-502eef4071fc` | 4773 | 12 | 86 | 5 | 1 |
| **Total** | **14919** | **53** | **322** | **15** | **2** |

Each remaining refusal:

| Session / door | Rule | Named records |
|---|---|---|
| 5459fe31 L1721 SendMessage | W1 | L1698 `reference_oversight_schema_board_in_db`, cut by head and cut -c |
| b29f5df2 L1093 Board | W1 | L199 `reference_oversight_schema_board_in_db`, cut by cut -c and tail; L529 `workload-meeting-27-nov-by-jim`, cut by cut -c |
| d6f5fd54 | — | None |

Replay calls `Comply` after each refusal, as before: these are simulated distinct-fault counts, not
a prediction of repeated live refusals when a session ignores the gate. Equal flag totals corroborate
collection retention on these inputs; they are not a claim about every possible transcript.

Frozen SHA-256 values, in table order:

```text
5459fe31 4443a31c4aee10375ffa5ec495e9103df37a2b7f8a8fb101c130127354855fbf
d6f5fd54 3d8f40882babd6cc939fd8254d4e33355c32acc9a5362948b81774e85d724d08
b29f5df2 b3777dbb171c4a347062833658eb9aefe9264b6bb54fc19e0fe2f3f9280b9531
```

## Coverage retained, enforcement removed, and real catches given up

The default retains W1 accounting for recognized named record cuts at reply, message, board and
task-return doors, using the existing turn/window rules. W3 prevents a board close on an open
cut-record hole within the existing 200-call window. A completed uncut read of that same lane/name
discharges it. An accounting line can allow a reply without allowing a close. Existing tail-reading
bounds, record recognition, repeat-cut renewal and whole-read detection are unchanged.

The default no longer refuses count deficits, failing tests, reviewer/brief free-text exclusions,
explaining a flag away, ranges claimed from samples, or expensive steps merely because a flag is
open. These findings still exist in the ledger and retain collection/accounting/discharge logic.
They can be enforced explicitly with All. No replacement guard is introduced for their omissions.

The six judged-right rows were inspected in full, including their recorded judgement notes:

| Id | Real catch that the default gives up | What stops that fault now |
|---|---|---|
| 11719 | a4053fa7 L2345 reply claimed review fixes/approved commits while omitting unchecked transcribe_recordings argv (bare IndexError) and a debounced note save after its priority row was deleted. | No replacement disclosure guard added or verified. The review still records the issues; default kor whole no longer forces them into the reply. |
| 11823 | 0f673f6a L2588 said TransDate double-counting did not happen based on labour-code-40 rows (0/28,740), although code counted other codes. After refusal it disclosed the limit and later checked all 285,953 rows. | No replacement guard added or verified for that incomplete evidentiary claim. A full data check can answer it, but this change does not require one. |
| 11740 | d6f5fd54 L261 described disagreements from a top-15 print, omitting some of the 20 since-June and 54 since-February exceptions, including projects 31009, 01788, 31178. | No replacement completeness guard added or verified. The differential output remains available; default kor whole does not require listing or accounting for all exceptions. |
| 11834 | d6f5fd54 L2589 omitted two failing look-guard cases: `Stop door blocks` and `SendMessage door denies`, 117/119 passed, exit 1. | Test exit 1 still detects the failures. No replacement guard added or verified that forces their disclosure in a reply. |
| 12415 | b29f5df2 L1353 close followed unaccounted L1317 file differences: 3/100 and 5/100 against the 30 September publish. Reviewer “Not checked” text was also named. | No replacement accounting/close guard added or verified for those file differences. The comparison still reports them; default kor whole allows the close on these grounds. |
| 12416 | b29f5df2 L1386 retry still had no accounting for those two differential flags after re-listing; reprinting review.log also duplicated the reviewer key in the historical version. | No replacement accounting/close guard added or verified. Round 7 deduplicates reviewer holes, but deduplication does not enforce accounting in cut-record mode. |

**Brief correction:** the stored notes for 12415 and 12416 judge the differential counts right and
explicitly identify reviewer prose as the mixed, wrong component. Describing these two catches only
as “Not checked before a close” misses the useful count enforcement being given up.

The tests compare recognized flag eligibility, verdicts/keys/text, state retention, both hook entry
points, option defaults, replay and logging attempts. They do not verify record truth, committed
SQL persistence, deployment, or unseen sessions. A same-class miss remains: a named record read
through an unrecognized wrapper produces no recognized cut-record hole. An unnamed listing read
cut likewise does not gain coverage from this switch.

## Proof files and remaining work

Ignored local evidence is in `TestResults/whole-cut`: `red.trx`, `whole-base.trx`, `whole-green.trx`,
their logs, `whole-testdiff.txt`, `refusal-rows.txt`, baseline binaries, three frozen transcripts,
and `base-<session>.log`, `all-<session>.log`, `cut-<session>.log` replay outputs.

Remaining required work is the baseline and new full live Framework suite once each, followed by
full `kor testdiff`, if rollback-only test writes are authorized. Until then this response makes
no full-suite regression claim. No installed hook behavior has changed because this build was not installed.
