# CODEX-START-PAGE response — 1 December 2026

Implemented on `start-page`, only in `C:\VIsual Studio Projects\Operations-start-page`.
Commit A is `79138d9f` (tests); commit B is `2ce3abfd` (implementation and compatibility expectations).
This response is commit C. All commits use ordinary `git commit`; A was not amended. Nothing was pushed or installed.

**Nothing is wired.** The seven repos' `.claude/settings.json` changes remain a separate later worker step.
No settings, hooks or git hooks were edited. Database measurement calls were SELECT-only; the record measurement
explicitly avoided the CLI's write phase, including in text mode.

**Resulting output**

| Part | Behavior |
|---|---|
| Records, `--newest N` | One page with every kind's current count and newest `min(N,count)` ids/names, ordered by kind then descending id. Empty groups say `0 current`. Recall, full-list and body commands are included. Overflow omits complete lists from the bottom while retaining counts and an omission note. Names are masked. Cache key is `records-newestN`. |
| Records without `--newest` | The existing `RecordsPage` method is unchanged, including its full-text output and width ladder. The CLI adds warnings to last wired paged hooks when needed. |
| Split record | Keeps its counts and points to `KNOWN AT START - RECORDS, newest N per kind`. Resume levels are whole / 3,000 plus others / 1,500 plus others / 1,500 without others. Every other section except STATE NOW reaches its floor before the resume is shortened. |
| Memory index hook | Office decisions remain whole; Office lesson/other groups are unchanged. Legacy memory lists its count and newest ten ids/names, including STALE, then the full-index command for the rest. Unbudgeted text lists all legacy rows; non-index memory is unchanged apart from the requested hook warnings. |
| Board with explicit paging | Packs whole full rows, with prefix on page 1 and owed/guards/plan tail on the last occupied page. Continuations have their own head, and non-live status precedes every page's head. Only overflow invokes the compact ladder. Empty later pages print nothing through CLI hook dispatch. Cache keys include page and declared page count, after the existing tag/plan identity. |
| Board without explicit paging | Existing output is preserved. Synthetic golden verification includes compact, Unicode, owed and guards cases. |
| Near-full warnings | Only hook output: last declared memory/records/board page, or STATE NOW. Warns above 9,000 characters or for continuing content. Warning stays inside 9,900; whole lines are removed if necessary and the cut note is retained. The cache preserves the saved warning verbatim, exactly once, even when its fallback banner needs room. Record and text output never receive it. |
| Enrollment | Checks declared board pages for gaps. A newest summary satisfies the existing records-pages-or-small-start choice. Mixing newest and paged records produces one finding. |

**Tests and builds**

The user's direct instruction superseded the brief's full-suite steps: **no full suite was run**. The worker owns
the base and final full-suite runs and their full-suite testdiff. Those numbers are not available from this run.

The starting HEAD was `b5e6979c`, the brief-only commit above `09f31815`. A production-directory diff against
`09f31815` was empty before implementation, so commit A's red run exercised the requested base production code.

| Evidence | Passed | Failed | Skipped |
|---|---:|---:|---:|
| A, unchanged production: `start-page-red.trx` | 26 | 25 | 0 |
| Final feature and validation selection: `start-page-final.trx` | 60 | 0 | 0 |
| Final compatibility selection: `start-page-compatibility.trx` | 55 | 0 | 0 |

The final selections contain **115 distinct passing cases**. Tests were Debug, scoped to this project and touched
classes. The live-class selection contains only invalid-argument cases; it does not run record writes. The existing
synthetic board golden verifier is also exercised by a new StartPagesTests case. The feature run initially found one
old assertion requiring the memory cut note to be the final line; it now checks the cut note followed by the warning.
Other old expectations were updated for the summary referral and newly valid board-page arguments.

Commands run from this worktree (results under ignored `TestResults/start-page/`):

```powershell
dotnet test Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj -c Debug --filter 'FullyQualifiedName~Kor.Operations.Framework.Tests.StartPagesTests|FullyQualifiedName~Kor.Operations.Framework.Tests.StartSplitTests' --logger 'trx;LogFileName=start-page-red.trx' --results-directory TestResults/start-page -nologo
dotnet test Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj -c Debug --filter 'FullyQualifiedName~Kor.Operations.Framework.Tests.StartPagesTests|FullyQualifiedName~Kor.Operations.Framework.Tests.StartSplitTests|FullyQualifiedName~Kor.Operations.Framework.Tests.StartSplitLiveTests.LiveABadPartOrPageIsRefused' --logger 'trx;LogFileName=start-page-final.trx' --results-directory TestResults/start-page -nologo
dotnet test Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj -c Debug --filter 'FullyQualifiedName~Kor.Operations.Framework.Tests.StartHookFailureTests|FullyQualifiedName~Kor.Operations.Framework.Tests.StartPlanStepsTests|FullyQualifiedName~Kor.Operations.Framework.Tests.StartRetirementTests' --logger 'trx;LogFileName=start-page-compatibility.trx' --results-directory TestResults/start-page -nologo
& './Kor.Operations.Framework.Cli/bin/Debug/net8.0-windows/kor.exe' testdiff TestResults/start-page/start-page-red.trx TestResults/start-page/start-page-final.trx
dotnet build Kor.Operations.Framework.Cli/Kor.Operations.Framework.Cli.csproj -c Release -nologo
```

Two-file **targeted** testdiff: 0 failures in both, 0 only in new, **25 failing in base and passing in new**;
9 added cases, none failing; 0 base cases missing. Verdict: `NO NEW FAILURES`. Hung cases were not measured by blame
sequences. The Release build was solely for the brief's requested measurements: 0 warnings, 0 errors. No solution build.

These are the 25 red cases, all green in the final selection. Names are relative to
`Kor.Operations.Framework.Tests`; variant counts are explicit:

| Test | Red → green cases |
|---|---:|
| `StartPagesTests.NewestCountsZeroOneTenAndTwentyFiveAndListsOnlyNewestIdsInKindOrder` | 1 |
| `StartPagesTests.NewestMasksNamesAndDropsBottomListsWholeKeepingEveryCount` | 1 |
| `StartPagesTests.HookMemoryIndexListsNewestTenLegacyRowsWithStaleWhileTextListsAll(count: 25)` | 1 |
| `StartPagesTests.AResumeWithRoomIsWholeAndKeepsOtherRecentResumes` | 1 |
| `StartPagesTests.EveryOtherSectionReachesItsFloorBeforeResumeAndItsFirst1500Survive` | 1 |
| `StartPagesTests.SixteenThousandCharBoardUsesTwoPagesWithEveryFullRowOnceAndTailLast` | 1 |
| `StartPagesTests.BoardOnePageKeepsOldCompactBytesExceptPageSuffixAndExtraPagesAreEmpty` | 1 |
| `StartPagesTests.MoreFullBoardPagesThanWiredRunsTheLadderAndKeepsAllRows` | 1 |
| `StartPagesTests.NonLiveBoardStatusIsFirstOnEveryPageAndTagOnlyContinuedHeadNamesNoOwner` | 1 |
| `StartPagesTests.NearFullWarnsOnlyOnLastWiredHookPageAndNeverExceedsBudget` — memory, records, board | 3 |
| `StartPagesTests.MemoryAndStateRenderersWarnIncludingContentPastTheWiredPage` | 1 |
| `StartPagesTests.NewestInvalidOptionsHavePlainMessages` — board/10; records/0, -1, x, 1.5 | 5 |
| `StartPagesTests.BoardPagesAreAcceptedAndNewestCannotMixWithEitherPagingOption` | 1 |
| `StartPagesTests.EnrollmentRequiresAllDeclaredBoardPagesAndAcceptsNewestAsRecordsWiring` | 1 |
| `StartPagesTests.CliEmptyBoardPagePrintsNothingAndLatePagesKeepTheirOwnCache` | 1 |
| `StartPagesTests.CliLateNewestUsesSummaryCacheAndCachedNearFullWarningSurvivesExactlyOnce` | 1 |
| `StartSplitTests.TheSplitRecordPartNamesTheRecordsPagesInsteadOfListingThem` | 1 |
| `StartSplitTests.AStatePartOverTheBudgetIsCutAtWholeLinesWithWhereTheRestIs` | 1 |
| `StartSplitTests.MemoryPastTheLastWiredPageIsCutThereWithANote` | 1 |

Commit B also adds three passing cases: `UnpagedBoardStillMatchesTheExistingSyntheticGoldenIncludingCompactAndUnicode`,
`OversizedSingleBoardRowCompactsWithoutSplittingAndTailStaysWhole`, and
`CliWarnsForRecordsAndBoardOverflowButTextPagesNeverWarn` (all StartPagesTests). A source-region comparison against
`09f31815` confirmed both **RecordsPageUnchanged = true** and **OfficeUnchanged = true**.

**Measurements**

Measured at approximately 21:54 local on 1 December, using this worktree's
`Kor.Operations.Framework.Cli/bin/Release/net8.0-windows/kor.exe`, from `C:\VIsual Studio Projects\Framework`.
The side parts used `start --module Framework --hook` with an isolated worktree-local cache. Board calls included
`--owner Framework --plan "docs/RESET-PLAN.md#Steps, in order" --plan "docs/HANDOVER.md#IAN'S PLAN"` and pages 1/2 of 2.
All returned live content. Lengths are decoded `additionalContext` character counts, not JSON bytes.

| Part | Brief's earlier count | Current count |
|---|---:|---:|
| Record hook / read-only split rendering* | 9,841 | 9,374* |
| State | 1,495 | 1,489 |
| Memory index 1/5 | 9,543 | 9,625 |
| Memory index 2/5 | 9,480 | 9,480 |
| Memory index 3/5 | 9,333 | 9,333 |
| Memory index 4/5 | 9,654 | 6,885 |
| Memory index 5/5 | 2,935 | 0 |
| Records, previously four pages; now newest 10 | 9,659 + 9,655 + 8,601 + 0 = 27,915 | 3,021 |
| Board, previously compact; now two full pages | 3,874 | 8,127 + 9,336 = 17,463 |
| Hook-shaped total* | 84,070 | 66,670* |

The nine actual side-hook outputs total **57,296** characters. Adding the read-only split-render proxy gives
**66,670**, 17,400 (20.7%) below the earlier snapshot. This is not a same-data benchmark or a measured record hook.
The full board has ten rows, five per page, ten distinct ids and ten done-when lines; its tail appears only on page 2.
Page 2's pre-warning length is 9,190 and its final length is 9,336. Its warning recommends wiring page 3.

*The record CLI writes freshness even with `--text`, contrary to the brief's suggested workaround. I did not run
either record CLI mode. Instead PowerShell loaded the built Release assemblies and used
`BrainDb.OpenRead(Brain, snapshot: true)` → `ModuleState.Read` → `StartRender.Record`, then disposed the read transaction.
Query checks were disabled with a zero cap; there were zero query-check lines, and `Fresh.Written` was false.
The **unbudgeted, unsplit text rendering is 323,808 characters**. Adding it to the measured side hooks gives the
mixed-mode total **381,104**, which is not comparable to the brief's hook-only total. The separate 9,374-character
proxy uses `budget: 9900, split: true` on the same read state. The selected live resume is now 2,472 characters,
not the brief's 3,338, and still reaches a cut rung under current record-part pressure. The 3,400-character
room-available test proves that resumes are no longer unconditionally capped at 3,000.

**Coverage boundaries and brief corrections**

Header comments on every changed production/test class state what is covered, what is excluded and a same-class
miss. In particular: StartRender/StartPagesTests cover oversized newest-ten names while excluding arbitrarily long
headers; BoardRender/StartPagesTests call out a single full row larger than a page (tested to force COMPACT);
StartOptions, EnrollCheck, Program.Start and StartSplitTests state that an unwired hook cannot emit a warning;
StartCache states that a saved warning can describe old wiring after settings change. Other test headers retain
their SQL, hook-delivery and synthetic-fixture boundaries. A tail or even width-zero row set exceeding all wired
capacity remains a boundary; the renderer identifies continuing content rather than implying it was all read.

Rule 11 comment locations (paths relative to the repository):

| Class | Header ends at its declaration | Example stated boundary |
|---|---|---|
| StartRender | `Kor.Operations.Framework/Start/StartRender.cs:30` | "an unwired hook cannot warn at all" |
| BoardRender | `Kor.Operations.Framework/Start/BoardState.cs:191` | "A single full row longer than a page cannot stay whole at that width" |
| StartCache | `Kor.Operations.Framework/Start/StartCache.cs:13` | "a changed hook declaration can leave the cached wiring advice stale" |
| StartOptions | `Kor.Operations.Framework/Start/StartOptions.cs:11` | "A correctly parsed start can still fail its database read" |
| EnrollCheck | `Kor.Operations.Framework/Enroll/EnrollCheck.cs:45` | "a disabled matching entry can still hide a near-full page" |
| CommandOptions | `Kor.Operations.Framework/CommandOptions.cs:7` | "consume a following option as its value" |
| Program start partial | `Kor.Operations.Framework.Cli/Program.Start.cs:30` | "A hook not wired cannot run or report its warning" |
| Test headers | `StartPagesTests.cs:19`, `StartSplitTests.cs:22` and `:474`, `StartHookFailureTests.cs:14`, `StartPlanStepsTests.cs:13`, `StartRetirementTests.cs:17` | Missing wiring, oversized names/rows, mistyped executable, missing plan tail, and short-fixture limits. All under `Kor.Operations.Framework.Tests/`. |

The brief needed these corrections:

- Its full-suite instructions were superseded by the user's explicit worker-owned full suites.
- The starting commit included the brief-only commit above its stated base; production code still matched that base.
- The current cut order already floored events before resume. The actual changes are whole level 0, an extra rung,
  and deferring resume until all other non-state sections reach their floors.
- Record `--text` is not read-only; the measurement workaround above avoids the write path.
- Cache fallback also needed a change: its old bottom truncation could erase a correctly saved warning.
- `--newest` needed registration in the shared CommandOptions valued-option list, beyond StartOptions validation.
- The one-page board's required ` - page 1 of 1` suffix necessarily changes its header bytes. The compatibility
  case compares all other bytes to the old compact rendering; unpaged output keeps the existing golden bytes.
- Current data and the executable path differ from the brief's earlier measurement. The reported size difference
  is descriptive; it does not attribute all variation to these code changes.

Prior-art checks covered StartRender, BoardRender, StartCache/StartPart, the existing start tests and synthetic
goldens, `tools/` measurement/install names, `docs/codex/`, and the existing `kor testdiff` implementation. Existing
rendering, paging, masking, caching and comparison paths were extended; no alternate installed tool was built.
