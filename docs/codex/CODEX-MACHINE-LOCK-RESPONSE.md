# Machine lock response — row 2092 job 2

Implemented on `machine-lock`, only in `C:\VIsual Studio Projects\Operations-machine-lock`.

- Commit A: `ca73d426` — runnable red cases, no production changes. Never amended.
- Commit B: `036ea53d` — store, service, CLI and four supplemental cases.
- Commit C: this response, committed last.

Goal: database ownership through `kor machine take/free/show`, with each successful change and its event atomic.
Done for this session: implementation, red/green targeted proof, rollback verification and these three commits.
Budget/scope: one Codex session; this worktree and KorStandards, plus the brief's specifically requested reads of
the two KOR.Drafter scripts and migration 195. No full test suite run by Codex. No push, install, script change,
settings change or hook change. Every database mutation executed by the new cases used `BrainDb.OpenRolledBack()`.

## Verbs and exits

| Command | Result |
| --- | --- |
| `kor machine take --machine M --holder H --purpose P [--wait-seconds N]` | `TAKEN: M by H for P`, exit 0; held ownership and age, exit 4; unknown machine, exit 2 |
| `kor machine free --machine M --purpose P` | Exact purpose match: `FREED: M`, exit 0; mismatch/already free: `NOT FREED: ...`, exit 4 |
| `kor machine free --machine M --session S` | Same behavior, keyed by the recorded holder session |
| `kor machine free --machine M --force --because "20+ characters"` | Releases a held row and records the removed holder, purpose, session and reason; already free remains exit 4 without an event |
| `kor machine show [--machine M]` | Sorted lines with FREE or HELD, ownership, UTC HH:mm, age and Runs; exit 0 |

Missing, malformed, repeated or conflicting options return 2. Unknown explicitly selected machines also return 2
for free/show. Other database failures return 1 with an error, never a successful FREE verdict. Take lock timeout or
deadlock returns 4 with `NOT TAKEN ... database lock timeout or deadlock; no take committed`. `--hook` cannot turn a
machine refusal into success. Show buffers the complete result before printing.

Take performs one conditional `UPDATE ... WHERE Machine=@m AND Holder IS NULL`, using `OUTPUT ... INTO` followed by a
read of the output table. The mutation remains one statement; INTO follows the repository's trigger-safe convention.
`TakenAtUtc` comes from `SYSDATETIMEOFFSET()`, `TakenBy` from `Environment.UserName`, and `HolderSession` from
`BrainStore.CurrentSession()` or `terminal:<Environment.UserName>`. Empty identity values are refused.

Each successful mutation records one `brain.Event`: Kind `gate`, Outcome `machine-take` or `machine-free`, Ref
`machine M`, the acting Session, and JSON detail. Free captures the removed row with `DELETED`, so its event describes
the holder actually removed. `BrainStore.Insert(entry, Writer)` uses the exact same BrainDb. A savepoint also restores
the caller's still-usable transaction when recording fails. A doomed transaction must be disposed/rolled back.

Wait uses a monotonic clock and 15-second sleeps, shortening the last sleep to the remaining budget. It retries the
same conditional take and never calls free. The store finishes each atomic scope before sleeping; production opens
a fresh unit for each attempt. Host clock skew affects displayed age only. A holder is never expired automatically.
Ownership key comparisons use binary collation plus byte length, so case and trailing-space differences cannot free
another purpose/session under SQL's ordinary comparison rules.

`Kor.Operations.Framework/Machines` is beside `Proof`, using the same interface/SQL/service/test arrangement.
Machines are coordination state rather than test evidence, so they have their own namespace. There is no parallel
database, table, credential parser, event writer or transaction framework.

## Cases: observed red, then green

The production starting point was `b1e8caed`, whose only difference from `09f31815` was the supplied brief. The first
filtered run therefore exercised production code identical to `09f31815`, with the new tests added. Reflection keeps
the tests executable at that base; missing APIs are assertion failures rather than compiler errors.

| Run | Passed | Failed | Skipped | Artifact |
| --- | ---: | ---: | ---: | --- |
| Before implementation, commit A's cases | 0 | 37 | 0 | `obj/machine-lock/machine-red.trx` |
| First implementation run | 35 | 2 | 0 | `obj/machine-lock/machine-green.trx` |
| Final targeted run, including four supplemental cases | 41 | 0 | 0 | `obj/machine-lock/machine-green-2.trx` |

The intermediate failures were `AtomicEventFailureRestoresTheMachineWithinTheCallerTransaction` and
`TwoConnectionsCannotTakeTheSameRowAndBothRollBack`: casting SQL's smallint `XACT_STATE()` result directly to int
hid the original exception. `Convert.ToInt32` fixes both; the original exception and rollback now survive.

Every method below is in `Kor.Operations.Framework.Tests`. Counts include theory rows. All original 37 cases failed
before implementation and passed in the final run. The four supplemental cases were added in B and are green; they
are not claimed as separately observed red against the original production code.

| Class / method | A red cases | Final green cases |
| --- | ---: | ---: |
| MachineLockCases.TakeFreeIsTakenWithOneGateEvent | 1 | 1 |
| MachineLockCases.TakeHeldReportsOriginalHolderWithoutAnEventOrChange | 1 | 1 |
| MachineLockCases.MatchingPurposeOrSessionFreesAndRecordsRemovedHolder | 2 | 2 |
| MachineLockCases.WrongOwnershipKeyDoesNotFreeOrRecord | 2 | 2 |
| MachineLockCases.FreeWithoutAKeyIsUsageAndDoesNotTouchStore | 1 | 1 |
| MachineLockCases.ForceWithTenCharacterReasonIsRefused | 1 | 1 |
| MachineLockCases.ForceWithReasonNamesRemovedHolderAndReason | 1 | 1 |
| MachineLockCases.AlreadyFreeDoesNotCreateAFreeEventEvenWithForce | 1 | 1 |
| MachineLockCases.ShowDatabaseErrorIsExitOneAndNeverFree | 1 | 1 |
| MachineLockCases.ShowPrintsRunsAndHeldAgeWithoutExpiringTheHolder | 1 | 1 |
| MachineLockCases.WaitRetriesAtFifteenSecondsAndTakesAfterExternalFree | 1 | 1 |
| MachineLockCases.WaitStopsAtDeadlineWithoutOversleepOrFree | 1 | 1 |
| MachineLockCases.UnknownMachineIsUsageWithoutWaitingOrEvents | 1 | 1 |
| MachineLockCases.EventFailureRollsBackTakeAndFree | 1 | 1 |
| MachineLockCases.InvalidTakeDoesNotReachStore | 5 | 5 |
| MachineLockCliTests.HelpExplainsExitsNoExpiryAndCooperatingCallers | 1 | 1 |
| MachineLockCliTests.BadArgumentsStayExitTwoEvenWithHook | 10 | 12 |
| MachineLockLiveTests.TakeSecondTakeAndFreeShareTheCallerUnitAndLeaveNothing | 1 | 1 |
| MachineLockLiveTests.UnknownMachineIsExitTwoInsideRollbackOnlyUnit | 1 | 1 |
| MachineLockLiveTests.TwoConnectionsCannotTakeTheSameRowAndBothRollBack | 1 | 1 |
| MachineLockLiveTests.AtomicEventFailureRestoresTheMachineWithinTheCallerTransaction | 1 | 1 |
| MachineLockLiveTests.CliTakeUsesCurrentSessionOrTerminalAndFreeBySession | 1 | 1 |
| MachineLockLiveTests.ExactKeysAndForceKeepTheRemovedOwnershipInTheEvent | — | 2 |

The original CLI bad-argument rows cover no free key, short force reason, two ownership keys, an unused reason,
negative/nonnumeric/missing wait values, missing purpose, misspelled machine option, and force on take. The additional
two cover repeated machine options and an option token consumed as a purpose. The five invalid-take rows cover blank
holder, purpose, session and user, plus negative wait.

Executed final command (Debug; only the three touched classes):

```powershell
dotnet test Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj -c Debug --filter "FullyQualifiedName~MachineLockCases|FullyQualifiedName~MachineLockCliTests|FullyQualifiedName~MachineLockLiveTests" --logger "trx;LogFileName=machine-green-2.trx" --results-directory obj/machine-lock -nologo
```

The same filter produced the red and intermediate artifacts above. Exit codes were preserved when logs were
redirected. Final run reported 41/41 passing, duration 5 s; required projects compiled without a warning/error.
`git diff --check` also passed.

Executed two-file comparison:

```powershell
dotnet Kor.Operations.Framework.Cli/bin/Debug/net8.0-windows/kor.dll testdiff obj/machine-lock/machine-red.trx obj/machine-lock/machine-green-2.trx
```

Exit 0, `NO NEW FAILURES`: 34 failing names now passing, four names only in new, zero baseline names missing, zero
new failures. Artifact: `obj/machine-lock/testdiff-red-green.txt`. The 37 and 41 result counts collapse to 34 and 38
distinct display names because xUnit truncates several long CLI theory argument strings to the same name. The case
counts above retain all rows. No blame sequence was supplied, so testdiff explicitly says hung cases are not measured.

## Full suite belongs to the worker

The user's direct instruction overrides both full-suite steps in the brief. I did not run either full suite.
The supplied worker base `obj/base/base-09f31815.trx` has **2,472 executed: 2,468 passed, 4 failed, 0 skipped**.
Its failed names are:

- `Kor.Operations.Framework.Tests.StartSplitLiveTests.LiveTheSidePartsPrintSessionStartJsonWithinBudgetAndWriteNothing`
- `Kor.Operations.Framework.Tests.FileMemoryLiveTests.LiveEveryImportedMemoryIsOnTheMemoryPartOnceAndGoesStaleWhenItsFileChanges`
- `Kor.Operations.Framework.Tests.StartLiveTests.LiveFrameworksStartIsWithinTwiceItsStepZeroBudget`
- `Kor.Operations.Framework.Tests.BudgetLedgerTests.CheckAndShowUseOneLedgerAndRefusalLogThenRollbackEverything`

Final full-suite numbers and the base-versus-final full-suite `kor testdiff` are **pending the worker's run**. The
targeted comparison above does not claim a full-suite regression result. No existing failure was relabeled as caused
by this change.

## Database evidence

Read through the existing `tools/SqlQuery/oq.py` with `OQ_ENV=KORBRAIN_SQL`, using the existing process/user variable;
no credential was printed or written. Before any tests and again after all targeted runs:

| Machine | Holder | HolderSession | Purpose | TakenAtUtc | TakenBy |
| --- | --- | --- | --- | --- | --- |
| KOR-210 | NULL | NULL | NULL | NULL | NULL |
| KOR-302N | NULL | NULL | NULL | NULL | NULL |

Both reads returned exactly the two original rows. The count from
`SELECT COUNT(*) FROM brain.Event WHERE Kind='gate' AND Outcome LIKE 'machine-%'` was **0 before, 0 after**.
The final count additionally restricted to `Session LIKE 'machine-test-%'` was **0**. No test machine row or event
survived. The original rows and their Runs descriptions remain.

The live cases observe the wholly held row and its take event in the writer's unit while a separate snapshot observer
still sees the original free row and no event. A second take in that writer's unit returns 4 with ownership unchanged.
Free restores all five nullable fields and records the removed holder. Disposal then removes both events. An injected
invalid event after an UPDATE proves savepoint rollback restores the row even before disposing the caller's unit.

The race opens two rollback-only connections before taking. A holds KOR-302N; B has `SET LOCK_TIMEOUT 500`. B's direct
take throws **SQL 1222**. B's CLI take returns **4**, explicitly says **NOT TAKEN** and names the lock error. The case
asserts A's held interval is less than two seconds, then disposes both and reads back a free row with no test events.

Live metadata: SELECT/INSERT/UPDATE permissions each 1, DELETE 0; the three MachineLock CHECKs exist, are enabled and
trusted. Their definition text is hidden from this login, so I did not claim to read their SQL body from sys metadata.
I read migration `195_AMachineIsHeldInTheDb.sql`, including the exact column widths and whole-row constraint, from the
KOR.Drafter checkout and checked the named `86655b1d` revision in `//KOR-FS01/git/KOR.Drafter.git`.

Read-only CLI smoke check, executed successfully from this worktree's Debug binary:

```text
KOR-210 FREE - ETABS and SAFE runs (run-on-210: send-set / fetch-set)
KOR-302N FREE - Revit runs (RUN-ON-302N) - never Revit on two machines at once (#133125)
```

## Prior art, limits and corrections to the brief

Searched `tools/`, `docs/codex/`, Framework and CLI sources for MachineLock/run-on-210, SQL helpers, transaction/event
writers and existing baseline verbs. Found and followed `ITestBaselineStore`, `SqlTestBaselineStore`,
`TestBaselineService`, `Program.TestBaseline`, the reflection/in-memory baseline cases, rollback-only live cases,
`BrainDb`, `BrainStore` and `tools/SqlQuery/oq.py`.

Read `send-set.ps1` and `fetch-set.ps1` without editing them. Send refuses reuse of a local and remote set directory
keyed by Tag; fetch identifies that same Tag. Exact purpose `ETABS/SAFE run-on-210 set <Tag>` is appropriate here;
there is no better existing shared key in these scripts. A session-only key would be weaker if one session launches
multiple sets. If future code allows Tag reuse, a unique run identifier would be needed to distinguish generations.

The scripts run on **KOR-1001 (Ian's PC)** and will call the installed **`C:/KOR-Operations/kor/kor.exe` there**.
Changing the scripts and installing this version are later steps owned by the worker/Ian, not performed here.

Rule 11 coverage/limits/same-class misses are in every new class/interface header, including the test helpers:

- Service: "Does not stop a run started by hand or a script that bypasses take (same-class miss)."
- Service: "A dead holder keeps the machine until a --force free: no expiry by design."
- Service: "DB time stamps the take; skew between hosts affects only printed minutes, never ownership or the monotonic wait."
- SQL adapter: "a direct SQL writer can update the row without this adapter's event."
- Result: "a process killed after commit but before printing has taken the machine without a line."
- Memory/live/CLI test headers distinguish SQL isolation, manual bypasses and a stale installed executable from what
  their assertions actually cover. The fake-clock header identifies scheduling latency it does not model.

Brief corrections/clarifications: starting HEAD was the brief-only commit `b1e8caed`, not `09f31815`; full-suite work
was explicitly reassigned to the worker by the user; OUTPUT uses INTO for the existing trigger-safe rule. The brief's
half-row consistency and event-transaction claims matched the source and live observations. Unknown selected
machines on free/show return 2, and an already-free forced free returns 4 without manufacturing an event.

Scorecard: one session, zero full-suite reruns, three targeted runs (red, intermediate, final); the intermediate
rollback bug was caught by two tests and fixed once. No install, push, real machine take, persistent test database write,
or change to an external script was performed.

## Second reader (Framework Worker 2, 1 Dec 22:1x-22:3x)
- Live on KOR-302N with the Debug build: two takes started at once gave exactly one TAKEN and one HELD (exit 4); a wrong-purpose
  free exit 4; unknown machine and a short --force reason exit 2; gate events #85762 (take) and #85763 (free) correct; both
  machines free afterwards.
- 13efd9c0: a HELD line's "since" time was printed in UTC (05:16 at 22:16 BCDT); it is now the reader's local time
  (TimeProvider.LocalTimeZone; the test clock pins UTC). New case red on the old line, green after.
- Review 4435 minors fixed in the next commit: after the final sleep the loop now tries one more take (a machine freed in the
  last gap was refused - new case AMachineFreedDuringTheFinalSleepIsStillTaken red on the old loop, green after); help says
  local time; the help test checks "4 held/not freed" and "local time". Kept as is: --force/--purpose are global options
  of the shared parser (no other kor verb uses them).
- Full suite alone at 13efd9c0: 2511 of 2514 passed; kor testdiff vs base 09f31815 = NO NEW FAILURES (3 base failures).
  MachineLock tests at the final commit: 43 of 43.
