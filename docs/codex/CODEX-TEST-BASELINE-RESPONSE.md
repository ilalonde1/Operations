# CODEX test baseline response

Implemented on branch `test-baseline`, in this worktree only.

Cases commit: `c56e7d56` — `test baseline A: cases (codex)`.
Implementation commit: `1d4add69` — `test baseline B: record runs and compare reviewed allowances (codex)`.
This response is committed last. All commits use plain `git commit`; no hook bypass, push or installation.

The initial HEAD was `9f74cc3f`, not `98513e35`: the only intervening change was the brief.
Before any edit, I temporarily checked out `98513e35`, ran the full Framework suite once, then returned to this branch.
Production code was still identical to `98513e35` when the cases ran red.
Commit A's cases were not amended or changed during B.

**Prior work and verification.** Searched `docs/`, `Kor.Operations.Framework*` and `tools/` for
`test.?baseline|reviewed baseline|TestBaseline`; no pre-existing feature was found.
Read and reused `TestDiff.ReadTrx`, `Run`, `ReadUnfinished`, the existing verb, `BrainDb`,
`BrainStore` session/SHA helpers, `Git.Exec`/`TestRunner`, and the file SHA-256 expression in `Freshness`.
The latter is now the shared `Freshness.FileSha256` method.
Read `ToolClassifier`, capture-tool, `TestRunIssues`, and WholeGate's exact-output parser; no parallel capture path was added.

Read migration 193, including its whole header, with:
`git -C "C:\VIsual Studio Projects\KOR.Drafter" show test-baseline-193:db/193_ATestFailsOnlyByAReviewedBaseline.sql`.
The branch resolves to `27165cd62968074aed1cad9c784ab7eba18114a7`.

A read-only query as korbrain_app confirmed `OBJECT_ID` is NULL for all three new tables.
Events 82750 and 83019 both have NULL Repo/Commit, as the brief claims.
Read brain.Memory 146335, 146336, 146339 and 146349; their descriptions support the stated motivation and ordinary-commit requirement.
The role's sys.tables visibility does not independently establish what other schemas contain.
The shared post-commit hook invokes installed kor's capture-git; commit A was confirmed in brain.Event 83328.
Commit B was confirmed in brain.Event 83366.

**Commands and data flow.**

| Command | Reads | Writes |
|---|---|---|
| `testrun record <file.trx> --repo R --sha S --project P [--filter F] [--sequence blame.xml]` | Existing TRX/sequence reader; source and copied file SHA-256 | A non-overwriting copy at `<KOR_TEST_STORE>\R\S\P-yyyyMMddTHHmmssZ.trx`; one TestRun; per-name TestResult upserts |
| `baseline add --repo R --line L --project P --test NAME --row N --reason TEXT` | Supplied ownership/reason/session | One unreviewed TestBaseline |
| `baseline review <id>` | Live baseline row and adding session | ReviewedSession and ReviewedAtUtc; same-session refusal names CK_TestBaseline_Fresh |
| `baseline retire <id> --because TEXT` | Live baseline row | RetiredAtUtc, RetiredBy, RetiredBecause; never deletes |
| `baseline list --repo R --line L` | All live baseline rows | Nothing; prints ID, project/test, board row, review state and reason |
| `testdiff --line R:L <new.trx> [--project P] [--new-sequence blame.xml]` | TRX/sequence, vw_TestBaselineNow, unreviewed rows | Nothing |
| `testdiff --line R:L --sha S --project P` | Newest TestRun with Filter IS NULL, current results belonging to that run, reviewed/unreviewed baseline | Nothing |
| `testrun landed --repo R --line L [--dir local-repo]` | fs01's exact branch tip, unlanded runs, merge-base --is-ancestor | LandedAtUtc only for ancestors; prints count |

`KOR_TEST_STORE` unset or outside a share on KOR-FS01 refuses with exit 1 and one plain line before a connection,
copy or store write. Source/copy SHA-256 mismatch refuses before DB writes.
A timestamp collision refuses instead of overwriting an artifact.
DB writes use one caller-owned BrainDb transaction as korbrain_app.
A transaction-owned application lock serializes recordings of the same repo/SHA/project; upserts preserve old RunIds for absent names.
Raw TRX outcomes are normalized to Passed/Failed/NotRun/Other after Run.Outcomes chooses the worst result per name.
A filtered run records its filter and updates only its reported names.

Add/review/record take `--session ID` or the existing Claude session environment, falling back to CODEX_THREAD_ID.
Retirement records that identity in RetiredBy. Reasons/explanations require 20–800 characters.
File comparison infers project from the existing reader's test assembly metadata only when unambiguous; otherwise --project is required.
Landed uses Git.Exec's exit 0/1 distinction; other exits/timeouts refuse before any rows are marked. It does not fetch.

**Attestation.** Original two-file output remains unchanged: the complete Compare method was checked byte-identical
after normalizing line endings. All original comparison/gate cases remain unchanged and pass.
The added WholeGateTests cases exercise real output: two-file mode attests, `--line` deliberately does NOT attest.
WholeGate itself was not edited. The line verdict uses the existing verdict words, with different summary grammar and
an explicit statement that there is no base TRX. Every reviewed test now passing names its retire command;
every unreviewed row in that project is listed as not counted until reviewed.

**Cases and proof.** All test commands targeted only Kor.Operations.Framework.Tests.csproj, Debug, one invocation at a time.
No full solution build/test. No new warning suppression or UseSharedCompilation setting.

| Gate | Passed | Failed | Skipped | Total |
|---|---:|---:|---:|---:|
| Full baseline at 98513e35, before edits | 2416 | 5 | 0 | 2421 |
| Cases first, unchanged base production, filter FullyQualifiedName~TestBaseline | 1 | 32 | 3 | 36 |
| Same cases after B | 33 | 0 | 3 | 36 |
| TestDiffTests + WholeGateTests after B | 172 | 0 | 0 | 172 |
| FreshnessTests + StartHookFailureTests name filter after B | 81 | 0 | 0 | 81 |
| Full final at 1d4add69 | 2449 | 5 | 3 | 2457 |

The red run executed: missing new API/help yielded 32 failures, not a compilation failure.
Its one passing case was existing two-file attestation behavior. Reflection is confined to the test adapter so A can execute before B exists.
The shared-code filter also includes ResumeFreshnessTests because its name contains FreshnessTests.
The original nine TestDiffTests and 161 WholeGateTests stayed green; the latter gained exactly two cases.
Cases include reviewed/unreviewed/retired allowances, new failures, retirement prompts only for Passed,
abort/blame/counter gaps, duplicate-name worst outcome, invalid stores, copy integrity, repeated/full/filtered upserts,
old RunId retention, filtered-only refusal, newer filtered runs, lost full-run results, review freshness, retirement, and ancestry 0/1/error.

All three live cases skipped with the exact reason:
`brain.TestBaseline does not exist (migration 193 not applied)`.
They cover real review/view/retirement behavior, the DB freshness constraint itself, and full/filtered result upserts.
When available, they use BrainDb.OpenRolledBack, then check their unique repo prefix left no rows.
No new test wrote a baseline/run/result row in KorStandards; those tables are absent. No rows left by these cases.
Normal git hook commit events are the explicitly required record, not test fixture rows.
SQL behavior and permissions remain unverified live until 193 is applied.

The baseline full run took 10m01s. All this task's test invocations were sequential.
Another testhost started outside this task during the baseline; I did not stop or modify another session.
This limits any claim of machine-wide isolation and makes timing comparisons particularly weak.

Proof files (ignored local test artifacts, not claimed to be archived on FS01):
`TestResults/test-baseline/base-98513e35.trx`, `cases-red.trx`, `cases-green.trx`,
`legacy-targeted.trx`, `shared-targeted.trx`, `final-1d4add69.trx`.

The final full run at 1d4add69 took 8m23s. Both full-suite commands exited 1 because of the same five failing names:

- BoardWaitLiveTests.FrameworkRow2471IsProseOnTheLiveRead
- StatusLineTests.AReadingIsStoredAtMostOncePerFiveMinutes
- FileMemoryLiveTests.LiveEveryImportedMemoryIsOnTheMemoryPartOnceAndGoesStaleWhenItsFileChanges
- StartSplitLiveTests.LiveTheSidePartsPrintSessionStartJsonWithinBudgetAndWriteNothing
- StartLiveTests.LiveFrameworksStartIsWithinTwiceItsStepZeroBudget

Each name has the prefix `Kor.Operations.Framework.Tests.`.
The StatusLine assertion failed at a different point (base expected two stored readings, final expected the first);
the name comparison does not claim identical failure causes.
The timing assertion reported medians 6.53s in base and 6.48s in final.

Commands used the common prefix:
```text
dotnet test Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj -c Debug -nologo
```
Full runs had no filter, with `--logger 'trx;LogFileName=<name>.trx' --results-directory TestResults/test-baseline`.
Targeted filters, in order: `FullyQualifiedName~TestBaseline` (red, then green),
`FullyQualifiedName~TestDiffTests|FullyQualifiedName~WholeGateTests`,
`FullyQualifiedName~FreshnessTests|FullyQualifiedName~StartHookFailureTests`.
Redirected runs retained the native exit code; no pipeline hid a failure.

Final comparison, using the local Debug CLI rather than installed kor (exit 0):
```text
dotnet Kor.Operations.Framework.Cli/bin/Debug/net8.0-windows/kor.dll testdiff TestResults/test-baseline/base-98513e35.trx TestResults/test-baseline/final-1d4add69.trx
```

```text
base: TestResults/test-baseline/base-98513e35.trx
  2421 results for 2421 defined tests (a theory's data rows each give a result): 2416 passed, 5 failed, 0 skipped/not run, 0 other outcome
  by name: 2415 distinct names, 3 with more than one result (a name fails if any of its results failed)
  started-but-unfinished: NOT MEASURED (no blame sequence given; a hung case is invisible to the trx counts)
new : TestResults/test-baseline/final-1d4add69.trx
  2457 results for 2457 defined tests (a theory's data rows each give a result): 2449 passed, 5 failed, 3 skipped/not run, 0 other outcome
  by name: 2451 distinct names, 3 with more than one result (a name fails if any of its results failed)
  started-but-unfinished: NOT MEASURED (no blame sequence given; a hung case is invisible to the trx counts)
failures in both: 5; only in new: 0; failing in base, passing in new: 0
tests only in new: 36 (0 of them failing); base tests missing from new: 0
VERDICT: NO NEW FAILURES - 5 of 2451 test names failing in new, every one also failing in base (5 of 2415); hung cases NOT MEASURED (no blame sequence on both sides)
```


**Brief/schema corrections and limits.**

- Migration 193's latest-per-name model cannot reconstruct the original full-run result after a filtered rerun overwrites it.
  Commit mode never borrows filtered outcomes. If current full-run rows may have been displaced, it returns INCOMPLETE
  and asks for a fresh full run. It ignores an unrelated newer filtered run when the full run's rows are intact.
  Because 193 stores result counts but no distinct-name count, duplicate display names plus later filtered results can
  conservatively trigger INCOMPLETE. No schema was invented or changed.
- The original Run.Outcomes values are raw TRX outcomes, not already the four DB values; recording normalizes them.
- The file-mode syntax omitted how P is obtained; assembly inference plus an explicit --project fallback resolves that.
- Source inspection: CK_TestBaseline_Retired's nullable LEN expressions can yield SQL UNKNOWN for partial retirement metadata.
  CHECK can accept UNKNOWN. The client always writes all three retirement fields. This observation was not probed live.
- The migration header says landed runs are hidden by views, but its only new view is vw_TestBaselineNow.
  The implementation explicitly filters unlanded runs for landed; stored commit comparison remains available after landing.

**Rule 11.** Covers the class “unreviewed, stale or unrelated failure evidence is treated as permission to fail”:
review state and identity, scoped allowlists, copied-file integrity, completeness, per-name updates, and fs01 ancestry.
Does not prove test assertions, project coverage absent from the supplied TRX, source-tree/SHA correspondence,
the truth of the supplied filter/session, future immutability of the share copy, or an independent review's quality.
Same-class miss: a caller records a filtered TRX without --filter; its own counters can agree while omitted tests remain invisible.
A failed DB transaction can leave its copied artifact unreferenced; SQL rolls back, and the tool does not delete evidence.

Out of scope and not performed: applying migration 193 (Ian/Framework lead as sa), selecting or provisioning the writable FS01
share, reviewing the nine seed rows, capture-tool wiring, and pasting rows into kor_review's gate.
The archive-cleanup$ share on KOR-FS01 was not used. No push, install, deployment, guard/settings/git-hook changes,
edits in KOR.Drafter, or remote execution.

## Round 2

Goal: make vstest assembly inference and reviewed-baseline scope matching agree on project identity.
Done when: cases fail against the original implementation, the requested changes pass the same filtered gate,
and the real TRX's eight reviewed allowances count. Scope/budget: one fix round, two filtered Debug test runs,
local source/TRX reads and read-only database verification; no full suite.

**Commits and starting state.**

- A: `69b2b1c5` — `test baseline 2 A: cases (codex)` (tests and their in-memory store only).
- B: `f4c82b58` — `test baseline 2 B: infer codeBase first and match baseline scope ignoring case (codex)`.
- C: this appended response, committed as `test baseline 2 C: response and filtered red-green evidence (codex)`.

The worktree was clean on branch `test-baseline` at `cf9715d5`, whose only change from the requested
`09f4d157` was the Round 2 brief. `git diff 09f4d157 HEAD -- Kor.Operations.Framework
Kor.Operations.Framework.Tests Kor.Operations.Framework.Cli` was empty before edits. The red run therefore used
production code identical to `09f4d157`. A was committed alone before B started; its cases were not amended or
edited during B. Every commit used plain `git commit`; no hook bypass.

**Verification and implementation.** Searched `docs/codex/`, `Kor.Operations.Framework*` and `tools/` for
TestBaseline/TestDiff and existing SQL helpers. Reused `BaselineFixture.Trx`, its in-memory store, `TestDiff.ReadTrx`,
`CompareBaseline`, and `tools/SqlQuery/oq.py`. The test store's `ListBaselines` now models case-insensitive
repo/line/project lookup so it does not discard rows before the production comparison receives them.

Read migration 193 from `KOR.Drafter` branch `test-baseline-193`; its eight Core seed names use Project
`Kor.Operations.EngineeringTools.Core.Tests`. The seeds are initially UNREVIEWED, not live reviewed allowances.
A read-only query confirmed KorStandards collation `SQL_Latin1_General_CP1_CI_AS` and NULL `OBJECT_ID` for
`brain.TestBaseline`, `brain.TestRun` and `brain.TestResult`.

Read the actual `C:\kor-suite\chunk0\m4-a85aaca9\Kor.Operations.EngineeringTools.Core.Tests.trx`:
2,981 of 2,981 definitions have the lowercase storage path described in the brief, and all 2,981 codeBase paths
retain `Kor.Operations.EngineeringTools.Core.Tests.dll`. There are 2,985 results: 2,977 passed and 8 failed.

B changes only `Proof/TestDiff.cs`: each UnitTest chooses `TestMethod.codeBase ?? storage` before the existing
case-insensitive distinct/exactly-one inference. Repo, Line and Project use `StringComparison.OrdinalIgnoreCase`
in `CompareBaseline`; test names remain ordinal. The header states that distinction. The output grammar is unchanged,
including printing project spelling as supplied/inferred. The entire two-file `Compare` method was checked identical
to `09f4d157` after line-ending normalization and remains ordinal.

**Filtered proof.** Both commands targeted only `Kor.Operations.Framework.Tests.csproj`, Debug, sequentially:

```text
dotnet test Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj -c Debug -nologo --filter "FullyQualifiedName~TestBaseline|FullyQualifiedName~TestDiffTests|FullyQualifiedName~WholeGateTests" --logger "trx;LogFileName=round2-cases-red.trx" --results-directory TestResults/test-baseline
dotnet test Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj -c Debug -nologo --filter "FullyQualifiedName~TestBaseline|FullyQualifiedName~TestDiffTests|FullyQualifiedName~WholeGateTests" --logger "trx;LogFileName=round2-cases-green.trx" --results-directory TestResults/test-baseline
```

| Gate | Passed | Failed | Skipped | Total | Exit |
|---|---:|---:|---:|---:|---:|
| A cases, before production fix (identical to 09f4d157) | 210 | 8 | 3 | 221 | 1 |
| Same cases with B implementation | 218 | 0 | 3 | 221 | 0 |

No pipeline masked either exit. Both builds succeeded. All eight failures were assertions in the new cases,
not compilation failures. The three live tests skipped in both runs with:
`brain.TestBaseline does not exist (migration 193 not applied)`.

All names below are in `Kor.Operations.Framework.Tests.TestBaselineProjectCases`:

| Case | Before | After |
|---|---|---|
| `ReadTrxPrefersMixedCaseCodeBaseOverLowercaseStorage` | Fail | Pass |
| `CompareFileWithoutProjectCountsReviewedFailuresFromVstestMetadata` | Fail | Pass |
| `CompareBaselineCountsScopeThatDiffersOnlyInCase("r", "main", "P")` | Fail | Pass |
| `CompareBaselineCountsScopeThatDiffersOnlyInCase("R", "MAIN", "P")` | Fail | Pass |
| `CompareBaselineCountsScopeThatDiffersOnlyInCase("R", "main", "p")` | Fail | Pass |
| `ExplicitProjectInAnotherCaseCountsRowsAndKeepsItsSpelling` | Fail | Pass |
| `MixedCodeBaseAndStorageOnlyTestsInferOneProjectIgnoringCase` | Fail | Pass |
| `CodeBaseTakesPrecedenceEvenWhenStorageNamesAnotherAssembly` | Fail | Pass |
| `FailingTestNameThatDiffersOnlyInCaseIsStillNew` | Pass | Pass |
| `CompareBaselineDoesNotBorrowFromAnotherScope("Other", "main", "P")` | Pass | Pass |
| `CompareBaselineDoesNotBorrowFromAnotherScope("R", "other", "P")` | Pass | Pass |
| `CompareBaselineDoesNotBorrowFromAnotherScope("R", "main", "Other")` | Pass | Pass |
| `StorageOnlyTestInAnotherAssemblyMakesMixedMetadataAmbiguous` | Pass | Pass |
| `AbsentAssemblyMetadataLeavesProjectNull` | Pass | Pass |
| `StorageOnlyMetadataStillInfersProject` | Pass | Pass |

The seven passing-before cases are preservation guards, not claimed as red gates. All other selected tests kept
their passing/skipped outcomes. In particular, the failing test-name case still reports `NEW FAILURE: known`
against reviewed `Known`, and WholeGate's two-file/baseline attestation cases pass.

**Real-file replay.** Loaded the local Debug Framework assembly in PowerShell, read the real TRX with `ReadTrx`,
and supplied its inferred project to `CompareBaseline`. The eight Core names were extracted from migration 193
and marked reviewed only in memory. No database rows were created or reviewed. Before B the replay returned
exit 1, lowercase project, 8 failing / 0 allowances and eight NEW FAILURE lines. After B it returned exit 0:

```text
reviewed baseline: KOR.Drafter:standard-details-rendered-image-store / Kor.Operations.EngineeringTools.Core.Tests
  2985 distinct test names; 8 failing; 8 reviewed allowances
VERDICT: NO NEW FAILURES - 8 of 2985 test names failing; all are in the reviewed baseline
```

This replay exercises the reader/comparator directly; `CompareFile` without a project is covered by the automated
vstest-shaped fixture. It is not a live SQL-backed CLI replay. Local ignored evidence is in
`TestResults/test-baseline/round2-cases-red.trx`, `round2-cases-green.trx`, `round2-real-before.txt`, and
`round2-real-after.txt` (the latter three in the same directory); these artifacts are not archived on FS01.

**Covers / does not / same-class miss.** Covers per-test codeBase preference and storage fallback, mixed metadata,
absent/ambiguous projects, case-only repo/line/project differences, preserved display spelling, ordinal test names,
and refusal to borrow allowances from unrelated scopes. Does not establish SQL writes/permissions, real reviews,
coverage absent from a TRX, test assertion quality, or non-case collation equivalence. A DLL filename differing
from the csproj or baseline Project spelling beyond case still does not match; an explicit project override is
needed. The two-file Compare is unchanged and ordinal.

No full suite, migration application, live test-fixture writes, push, install, deployment, hook change or source edit
outside this worktree. The existing post-commit `capture-git` hook ran normally for commit-event recording.

