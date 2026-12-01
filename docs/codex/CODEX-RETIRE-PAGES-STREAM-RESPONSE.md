# Retire the unused pages stream — response

Completed in `C:\VIsual Studio Projects\Operations-pages-cut`, branch `pages-cut`, on 30 November 2026.
Base: `d6e82ba5` (the brief, directly after `389a6367`). No push, installation, deployment, persistent settings/hook change, or database write.

## Commits and scope

| Commit | Content |
|---|---|
| A: `5e620669` | Differential render pins, start-docs behavior pins, and retirement cases demonstrated red before deletion. |
| B: `73798b91` | Delete the stream, pages gate, cold proof, subject body reader, their private helpers/options, and obsolete tests. |
| C: this document's commit, `docs: record pages retirement evidence (C)` | Hand-back only. C is the immediate child of B; its hash is in the chat hand-back and `git log -1 --oneline -- docs/codex/CODEX-RETIRE-PAGES-STREAM-RESPONSE.md`. |

The existing `.git/hooks/post-commit` calls installed `kor capture-git`, which writes to KorStandards.
To honor SELECT only without changing that hook or configuration, these local commits use `git write-tree`,
`git commit-tree`, and a conditional `git update-ref` of `refs/heads/pages-cut` against its expected parent.

Measured with `git diff --shortstat`:

| Range | Result |
|---|---|
| A to B, the cut | 19 files changed, 71 insertions(+), 1,686 deletions(-); net 1,615 lines removed. |
| Base to B, including the new cases | 19 files changed, 296 insertions(+), 1,688 deletions(-); net 1,392 lines removed. |

Three complete source files were deleted:

- `Kor.Operations.Framework/Start/StartPages.cs` — 251 lines, stream/cache and `BodyRead`.
- `Kor.Operations.Framework/Start/ColdProof.cs` — 193 lines.
- `Kor.Operations.Framework.Cli/Program.StartProof.cs` — 114 lines.

The Debug CLI assembly at `Kor.Operations.Framework.Cli/bin/Debug/net8.0-windows/kor.dll` was
**279,552 bytes before; 263,168 bytes after: 16,384 bytes smaller**. This is the built DLL, not an installed or published binary.

## Behavior and decisions

Removed: `--part pages`, `--pages-wired`, `start-gate`, `start-proof`, and `read`. Help and dispatch no longer advertise them.
`Program.cs` was searched in full for `pages`; the remaining occurrences are the shared `--page`/`--pages` options
and the memory/records pagination help. `--all` remains because enroll-check uses it. Private proof options
`--model`, `--claude`, `--wire`, `--out`, `--temp-dir`, `--control`, `--wiring`, `--baseline`, and read's `--subject` were removed.

The worktree search for `kor read`, `BodyRead`, `ReadBodies`, and `ReadVerb` found no caller or instruction to run it
outside this stream. It found historical documentation and one descriptive recall comment, listed below.
The search also found `StartProofArgs` in `Program.StatusLine.cs` and `StatusLineTests.StartProofNamesItsModel`:
the retired proof verb was its sole production caller, so both were removed. No status-line behavior changed.

The brief assumes unknown options are refused at base. In fact, `Options.Parse` leaves them positional and
`start` silently ignores them. Simply dropping `--pages-wired` from the option list would therefore keep accepting it.
B adds a two-line check for unknown `--...` positional options at the start entry point, before any read.
Both `--pages-wired` and a control `--unknown-start-option` now give exit 1 and
`kor: unknown option '<option>'`. This is the necessary additional validation behavior; the general parser is unchanged.

Enroll-check adds **no new unknown-part finding**. Obsolete pages entries are ignored like other unsupported extras;
they no longer trigger wiring/shortfall/gate findings or exempt required state, memory, or records parts.
`EnrollIgnoresRetiredPagesWiring` compares the complete finding list against empty hook settings. This avoids adding
enrollment policy to a deletion job.

`StartGate.cs` contains only `MaxDenials`, `SameRefusal`, `NextDenied`, `Decision`, `Lifted`, and `ReadLines`.
**`KOR_START_GATE` now lifts only start-docs.** `StartDocs.cs` has the identical Git blob as A/base, and the complete
CLI start-docs and refusal-logging block compares identical after accounting for checkout line endings.
`StartDocs.Rearm` remains on compact starts. `Chunk`, `SideHead`, and PDF `Context/ReadGuard.cs` remain.

There is a conflict between step 5 (shared-helper tests stay where they are if helpers stay in `StartGate.cs`)
and step 6 (move them). I followed step 5's explicit qualification: the two helper tests remain unchanged in
`StartPagesTests`; the start-docs logging case moved unchanged to `StartDocsTests`. The live pages class is gone.

## Pins and results

One synthetic `StartSide`, based on `StartSplitTests.IndexSide`, supplies the four new exact text pins in
`StartRetirementTests.KeptPartIsByteForByteThePreRetirementRender`: split `record`, `state`, `memory-index`, and `records`.
Its fixed handover changes neither memory mode. The existing
`StartSplitTests.MemoryWithoutIndexIsByteForByteThePreIndexRender` supplies the fifth pin, including text and hook-budget renders.
Expected strings were captured from the unchanged production implementation, inspected, and asserted before A was committed.
Every expected render stayed unchanged through B; only the removed argument at the record call site changed.
Expected raw-string line endings are normalized to LF; actual output is compared unmodified.

Existing index coverage retained includes `MemoryIndexCarriesEveryRowOnceInFiveGroupsNewestFirstWithOnlyDecisionsWhole`
and `MemoryIndexPagesKeepWholeLinesInOrderAndLastWiredPageNamesTheCut`. These are structural checks, so the new
complete index string pin complements them. Board goldens (`BoardTextEqualsBoardRendersGoldenForTheSameRows`,
`BoardEdgeCasesEqualBoardRender`, `OwedGuardsAndSingleOwnerEdgesEqualBoardRender`),
`NoPlanIsByteIdenticalToTheBaseRenderer`, and the plan-tail tests also pass. Board/plan production code was untouched.

Start-docs coverage includes existing unread/partial-read/compaction decisions and helper pins plus three new methods:

- `TheDocsVerbRefusesUnreadThenLiftsAfterReadAndRearms` — actual CLI stdin, transcript reading, refusal, read, open marker, compact rearm.
- `TheDocsVerbStopsRefusingAtMaxDenials` — six separate refusals, exact stored count, then lift without incrementing it.
- `TranscriptReadLinesAllowsAnOpenWriterAndPreservesWholeLines` — shared file reading and line preservation.

The eight retirement cases were red before B and green after B:

| Method | Cases and pinned behavior |
|---|---|
| `PagesPartIsRefusedLikeAnUnknownPart` | 1: exit 1, empty stdout, exact allowed-part error identical to an unknown-part control after substituting its name. |
| `RemovedOrUnknownStartOptionIsRefusedBeforeAnyRead` | 2: retired and unknown option, exit 1, empty stdout, exact unknown-option error. |
| `RetiredVerbIsUnknownInPlainAndHookModes` | 3: read/start-gate/start-proof, plain exit 2 with complete usage identical to an unknown verb; hook exit 0 with exact unknown-verb output relative to a control. |
| `HelpNamesNoneOfTheRetiredSurface` | 1: existing help exit 2, empty stdout, usage header, and no retired surface. |
| `EnrollIgnoresRetiredPagesWiring` | 1: complete unchanged generic findings, no retired-stream special handling. |

The part/option tests use `--index` on a non-memory part to stop the old implementation before database access.
After B, the actual built CLI was also run without that sentinel: `start --module zz --part pages` and
`start --module zz --pages-wired 40` both produced the specified exit-1 errors.

Only Framework test classes matching `Start*`, `FileMemory*`, or `EnrollCheck*` were executed, in Debug.
`StartDocs*` is included by `Start*`. No dotnet command was piped. **No full suite was run.**

| Run | Passed | Failed | Total | Meaning |
|---|---:|---:|---:|---|
| Original base, SELECT-only scope | 359 | 3 | 362 | The three pages failures below. |
| A, final focused pins and start-docs/helper coverage | 23 | 8 | 31 | Kept behavior green; all eight retirement cases red. |
| B, same focused coverage | 31 | 0 | 31 | Every preserved and retirement pin green. |
| B, SELECT-only scope | 271 | 1 | 272 | Operations live handover case below. |
| Original base replay, six live state cases | 5 | 1 | 6 | Reproduces exactly the B Operations failure on unmodified base code. |

Every red case in the original base run was
`StartPagesLiveTests.TheLanesWholeMemoryIsOnThePagesAndWithinTheWiring`:

- `(module: "Operations", folder: "Operations")`: needs 41 pages, 40 wired.
- `(module: "Framework", folder: "Framework")`: needs 51 pages, 40 wired.
- `(module: "KOR.Drafter", folder: "KOR.Drafter")`: needs 88 pages, 40 wired.

After B, `StartSplitLiveTests.LiveTheStatePartHoldsTheHandoversStateNowWholeAsGitShowsIt(module: "Operations")`
failed on `[STATE NOW cut at`. It had passed in the initial base run. `kor testdiff` correctly reported this as
a new run failure, plus the removed cases (106 distinct missing display names, including a renamed UTF-8 message case;
16 new display names). This verdict was not treated as green.
To distinguish a regression from changing live inputs, the three original Framework projects at `d6e82ba5` were
archived into a temporary subdirectory **inside this worktree**, built in Debug, and only those six state cases rerun.
The original base code failed for Operations at the same string position 9,757 and the same cut text, with the other
five cases passing. This establishes that the remaining failure also occurs without this change. No test was loosened.

The canonical commands used the following filter construction (PowerShell); the exclusion list is immediately below:

```powershell
$pagesFilter = '(FullyQualifiedName~.Start|FullyQualifiedName~.FileMemory|FullyQualifiedName~.EnrollCheck)&FullyQualifiedName!~LiveViewExcludesWithdrawnDecisionsAndCarriesTheDatabaseTimeThroughBothReads&FullyQualifiedName!~LiveEveryImportedMemoryIsOnTheMemoryPartOnceAndGoesStaleWhenItsFileChanges&FullyQualifiedName!~LiveTheSidePartsPrintSessionStartJsonWithinBudgetAndWriteNothing&FullyQualifiedName!~LiveSeededRecordsShowAndSupersededOrResolvedDoNot&FullyQualifiedName!~LiveAHeadlessCompactionWithNoWorkDoesNotChangeAFreshStartAndACompactedSessionGetsItsOwn&FullyQualifiedName!~LiveATestStateIsNeverTheResumeNorListedAsOne&FullyQualifiedName!~LiveTheHookPrintsSessionStartJsonWithinBudgetAndAbsoluteWatchPaths&FullyQualifiedName!~LiveGarbageOnStdinStillStartsAndExitsZero&FullyQualifiedName!~LiveFrameworksStartIsWithinTwiceItsStepZeroBudget&FullyQualifiedName!~LiveAnOpenTransactionBlocksReadCommittedButNotTheStartsSnapshotRead&FullyQualifiedName!~LiveTheInstalledStartPathIsLiveWhileAnotherTransactionHoldsTheLane&FullyQualifiedName!~LiveAWritePhaseThatMeetsAHeldLockRecordsNothingAndSaysSo&FullyQualifiedName!~AStartDocsRefusalIsOneGuardRefusalRow&FullyQualifiedName!~TheVerbRefusesThenOpensThenStaysOpenAndGivesUpAfterTheLimit&FullyQualifiedName!~OnlyTheKorTheGateItselfIsPassesAsTheRead'
dotnet test Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj -c Debug -nologo --filter $pagesFilter --logger 'trx;LogFileName=pages-base.trx' --results-directory .codex-pages-results
# After B, same command/filter with LogFileName=pages-B.trx.
```

Completed TRX files are retained locally, uncommitted, under
`TestResults/pages-retirement/`. They include the original base, final A pins,
B pins, B scope, and base replay. Preparation also included a four-case golden capture; one missing test-helper
argument caused a compile failure, then an intermediate scoped run had four extra pin failures due to CRLF in the
expected raw strings. Both test-fixture issues were corrected before A; the subsequent A pin run above is the evidence.
No production fix was made in response to those preparation errors.

## SELECT-only exclusions

The brief simultaneously asks for all cases in these classes and prohibits database writes. Fifteen existing methods
(17 theory-expanded cases at base) perform writes, including rolled-back writes. They were excluded from both run filters,
not skipped or modified in source. The coordinator must run them if those writes are authorized separately.
In particular, this hand-back does **not** claim fresh results for the brief's expected FileMemoryLiveTests failure,
the record-writing StartSplitLiveTests case, or the Framework start timing case.

| Class | Excluded method | Write path |
|---|---|---|
| `StartAgeTests` | `LiveViewExcludesWithdrawnDecisionsAndCarriesTheDatabaseTimeThroughBothReads` | Inserts, supersedes and withdraws records/issues. |
| `FileMemoryLiveTests` | `LiveEveryImportedMemoryIsOnTheMemoryPartOnceAndGoesStaleWhenItsFileChanges` | Seeds memory records. |
| `StartSplitLiveTests` | `LiveTheSidePartsPrintSessionStartJsonWithinBudgetAndWriteNothing` | Also calls the record part, which calls `ModuleState.Load`. |
| `StartLiveTests` | `LiveSeededRecordsShowAndSupersededOrResolvedDoNot` | Seeds records/issues and loads/records freshness. |
| `StartLiveTests` | `LiveAHeadlessCompactionWithNoWorkDoesNotChangeAFreshStartAndACompactedSessionGetsItsOwn` | Writes capture/state/freshness. |
| `StartLiveTests` | `LiveATestStateIsNeverTheResumeNorListedAsOne` | Writes test states and loads/records freshness. |
| `StartLiveTests` | `LiveTheHookPrintsSessionStartJsonWithinBudgetAndAbsoluteWatchPaths` | Seeds records and runs the record part. |
| `StartLiveTests` | `LiveGarbageOnStdinStillStartsAndExitsZero` | Three inputs run the record part. |
| `StartLiveTests` | `LiveFrameworksStartIsWithinTwiceItsStepZeroBudget` | `ModuleState.Load` records freshness five times. |
| `StartSnapshotLiveTests` | `LiveAnOpenTransactionBlocksReadCommittedButNotTheStartsSnapshotRead` | `Hold` inserts memory and an event. |
| `StartSnapshotLiveTests` | `LiveTheInstalledStartPathIsLiveWhileAnotherTransactionHoldsTheLane` | `Hold` inserts; installed record path also performs a write phase. |
| `StartSnapshotLiveTests` | `LiveAWritePhaseThatMeetsAHeldLockRecordsNothingAndSaysSo` | Attempts `ModuleState.Record` under a held lock. |
| `StartPagesTests`, moved to `StartDocsTests` | `AStartDocsRefusalIsOneGuardRefusalRow` | Writes GuardRefusal; retained unchanged but not executed. |
| `StartPagesTests` | `TheVerbRefusesThenOpensThenStaysOpenAndGivesUpAfterTheLimit` | Writes GuardRefusal; deleted in B. |
| `StartPagesTests` | `OnlyTheKorTheGateItselfIsPassesAsTheRead` | Writes GuardRefusal; deleted in B. |

## Complete test-method accounting

**36 methods deleted, 1 moved, 10 existing methods edited, 9 added.** One of the added methods also has a call-signature
edit between A and B, listed separately below. Two shared-helper methods were kept in place, byte-identical.
Method counts differ from theory-expanded test counts. Removing the `StartPagesLiveTests` class removes its entire
seven-lane theories, not just the three failing data rows. `StatusLineTests` was compiled but never selected for execution.

Every deleted method and its reason:

| Class | Method | Reason |
|---|---|---|
| `StartPagesTests` | `EveryRowTheIndexTheSectionAndTheResumeAreOnThePagesWhole` | Removed whole-memory stream. |
| `StartPagesTests` | `AResumeLongerThanAPageSpansPagesAndComesBackByteForByte` | Removed stream's whole resume paging. |
| `StartPagesTests` | `EachPageFitsTheHookAndAPagePastTheContentIsEmpty` | Removed stream pagination. |
| `StartPagesTests` | `TooFewWiredPagesAreSaidPlainlyOnTheLastOneAndOnTheRecordPart` | Removed pages wiring/shortfall output. |
| `StartPagesTests` | `TheRecordPartLeavesTheResumeToThePagesAndNeverCutsIt` | Removed pages-dependent record rendering. |
| `StartPagesTests` | `EveryBodyReadAPartPrintsNamesTheKorItRunsAs` | Removed stream/body read command text. |
| `StartPagesTests` | `ARealReadOfZeroBodiesDoesNotOpenTheGate` | Removed pages/body gate. |
| `StartPagesTests` | `AHeadSayingZeroOfZeroIsNoRead` | Removed pages/body gate. |
| `StartPagesTests` | `ReadingIsNotEnoughTheSessionMustSayItBeforeItsFirstWork` | Removed gate's required sentence. |
| `StartPagesTests` | `WhatTheSessionSaidBeforeTheReadDoesNotCount` | Removed gate's sentence ordering. |
| `StartPagesTests` | `AnotherLanesBodiesAreNotThisSessionsRead` | Removed gate's lane matching. |
| `StartPagesTests` | `OnlyTheKorTheGateItselfIsPassesAsTheRead` | Removed gate's executable matching. |
| `StartPagesTests` | `TheGateRefusesUntilEveryPageAndOneSubjectsBodiesAreInTheTranscript` | Removed gate coverage logic. |
| `StartPagesTests` | `WhatARealReadPrintsIsWhatTheGateCounts` | Removed body-reader/gate integration. |
| `StartPagesTests` | `ASubjectInNoBodyIsToldSoAndGoesOnOnlyBySayingSo` | Removed body-reader/gate zero-result flow. |
| `StartPagesTests` | `ASubjectWithAWordInSomeBodyIsNotNothingAndNamesTheReadToTry` | Removed body-reader/gate fallback flow. |
| `StartPagesTests` | `TheReadIsThatOneKorByItsPath` | Removed gate path matching. |
| `StartPagesTests` | `TheGateCountsNothingTheAssistantWroteAndACompactionOwesEverythingAgain` | Removed gate transcript scanner. |
| `StartPagesTests` | `AQuotedHeadOrAnotherLanesPageRaisesNothing` | Removed gate page-head scanner. |
| `StartPagesTests` | `TheVerbRefusesThenOpensThenStaysOpenAndGivesUpAfterTheLimit` | Removed start-gate verb; start-docs has its own preserved/new coverage. |
| `StartPagesTests` | `AFullLastWiredPageWithTheLongestRealPathsStaysUnderTheBudget` | Removed stream budget/wiring note. |
| `StartPagesTests` | `TheGatePassesOnlyTheReadAlone` | Removed gate command allow-list. |
| `StartPagesTests` | `ASubjectIsEveryWordFromAWordsStartNamesFirstThenBodies` | Removed `BodyRead` matcher. |
| `StartPagesTests` | `TheNextLineAPagePrintsIsAlwaysTheReadTheGateLetsThrough` | Removed body paging/gate command integration. |
| `StartPagesTests` | `BodiesComeWholeAcrossPagesEachSayingXOfY` | Removed `kor read` body pagination. |
| `StartPagesTests` | `TooManyBodiesAreNotCutTheCostIsShownAndAllTakesThem` | Removed `kor read` cost/override behavior. |
| `StartPagesTests` | `TheGraderPassesARightRun` | Removed cold proof grader. |
| `StartPagesTests` | `TheGraderFailsAKnownBadRunInventedWrongOrNotGiven` | Removed cold proof grader. |
| `StartPagesTests` | `TheKeyAndTheTokensComeFromTheTranscript` | Removed cold proof transcript/token reader. |
| `StartPagesTests` | `TheWiringReplacesTheOldPartsAndKeepsEveryOtherLine` | Removed cold proof wiring builder. |
| `StartPagesTests` | `EnrollSaysWhatTheWiringLacksOnce_OnThePages` | Removed pages-specific enrollment findings. |
| `StartPagesLiveTests` | `TheLanesWholeMemoryIsOnThePagesAndWithinTheWiring` | Removed whole-memory stream, all seven lanes. |
| `StartPagesLiveTests` | `StartProofLeavesNoSettingsFileBehindWhenTheSessionFails` | Removed cold proof verb, both failure scenarios. |
| `StartPagesLiveTests` | `ARepoOnThePagesWiresEnough` | Removed pages wiring, all seven lanes. |
| `StartAgeTests` | `PageOneKeepsTheAgeLineAsLineTwoOfTheFirstBlock` | Removed stream's first page; state/record age tests retained. |
| `StatusLineTests` | `StartProofNamesItsModel` | Removed proof's sole-caller argument helper, both model cases. |

Moved unchanged: `StartPagesTests.AStartDocsRefusalIsOneGuardRefusalRow` to
`StartDocsTests.AStartDocsRefusalIsOneGuardRefusalRow`, with its `GateInput` helper; it tests the surviving docs gate.
Kept unchanged in place per step 5: `StartPagesTests.ParallelCallsOfOneTurnAreOneRefusal` and
`StartPagesTests.KorStartGateOffLiftsItForASessionWithNoBash`.

Every edited existing method:

| Class | Method | Edit/reason |
|---|---|---|
| `StartAgeTests` | `NewerDecisionIsNamedDirectlyUnderTheHeadingInEveryRenderer` | Drop only pages theory row. |
| `StartAgeTests` | `NewerStaleDecisionStillGivesTheAgeLine` | Drop only pages theory row. |
| `StartAgeTests` | `OfficeListAndAnotherLaneAreExcluded` | Drop only pages theory row. |
| `StartAgeTests` | `UnreadableCommitTimeSaysWhyInEveryRenderer` | Drop pages from renderer loop; keep state/record. |
| `StartAgeTests` | `NotAskedOrNoSectionHasNoAgeLine` | Drop only pages theory row. |
| `StartSplitTests` | `TheSplitRecordPartLeavesStateOfficeAndLegacyToTheirPartsAndNamesThem` | Remove null pages argument; expectations unchanged. |
| `StartSplitTests` | `TheSplitRecordPartNamesTheRecordsPagesInsteadOfListingThem` | Remove null pages argument; expectations unchanged. |
| `StartSplitTests` | `MemoryIndexFlagIsRefusedOnEveryOtherPartBeforeAnyRead` | Drop only pages theory row. |
| `StartPlanStepsTests` | `OtherPartsRefusePlansBeforeAnyReadAndPrintNothing` | Drop only pages theory row. |
| `StartTests` | `ARedirectedStdoutAndStderrAreUtf8` | Remove pages from expected allowed-part list; keep both UTF-8 scenarios. |

The nine added methods are the three `StartDocsTests` methods and six `StartRetirementTests` methods named in the pins
section. Between A and B, `KeptPartIsByteForByteThePreRetirementRender` only loses the null pages argument; its expected
strings do not change. `StartAgeTests.Render` also drops the pages-only helper branch, throwing for unsupported renderers.

## References deliberately retained or reworded

- Reworded `Recall/MemoryRecall.cs`'s comment comparing its coverage to `kor read`; recall's implementation is unchanged.
- Removed the obsolete THE PAGES comments with the code in StartRender, Program.Start, ModuleState, and EnrollCheck.
- Preserved `StartDocs.cs` in full, including its historical Rearm comment saying “as it does StartGate,” because the
  brief explicitly requires that file to remain byte-identical. The CLI `StartDocs.Rearm` line/comment also stays identical.
- Kept `WholeGateTests.cs`'s historical testdiff transcript fixtures naming `StartPagesLiveTests`; they are sample text
  parsed by another guard, not calls to retired code. They were neither edited nor executed here.
- Kept historical `docs/codex/CODEX-ACTION-CLAIM.md`, `CODEX-ACTION-CLAIM-RESPONSE.md`, and
  `CODEX-ACTION-CLAIM-2-RESPONSE.md` references to recognizing `kor read` as a reader. These describe past classifier
  behavior, not instructions for a session to run it.
- Kept `docs/codex/CODEX-KOR-MEMORY-AND-TOKEN-DESIGN.md`'s historical description of the then-uninstalled pages/body gate.
- Kept the original retirement brief and earlier start-index/age/coordinator/timeout response evidence as historical records.
  Ordinary references to memory/records pages, PDF pages and report pages are unrelated and unchanged.

## What is lost

`kor start-proof` was the only tool that ran a cold session and graded what it received; that executable proof path,
its wiring generator, transcript grading and token measurement are gone. `kor read` printed bodies whole for a subject,
X of Y; its deterministic subject matching, whole-body pagination and explicit large-read override are gone.
`kor recall` and `kor_brain.py show` remain, with their existing semantics.

A repo can no longer move to the whole-memory start merely by wiring hook settings: restoring that path requires
reintroducing the implementation and rebuilding. The first-work gate that demanded every stream page, a subject's
bodies and the assistant's acknowledgment is gone. Document-read gating via start-docs remains.

One session; no subagents, full-suite runs, deployments or user decisions. Checks caught the two pin-preparation defects
and the live-state difference; no user-found implementation faults. The review takeaway is to inspect test side effects
before treating a class filter as read-only, and to replay changed live failures on the original code before attributing them.
