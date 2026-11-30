# STATE NOW age — response

Implemented the brief with Ian's override: **a newer `stale` decision gives the age line**. Stale means its source
changed, not that the decision was withdrawn. Only `retired` and `superseded` decisions are excluded by status.
`NewerStaleDecisionStillGivesTheAgeLine` proves this separately in State, unsplit Record, and PagesBody.

## Commits and scope

| Step | Commit | Contents |
|---|---|---|
| A | `b43ec202` | One new test file, `StartAgeTests.cs`; no production change. |
| B | `a9eaf8ba` | Four existing Start source files changed in place. |
| C | This document's commit, `docs: report STATE NOW age proof and timings` | This response. Its final hash is in the hand-back message. |

Work stayed on `state-now-age` in `C:\VIsual Studio Projects\Operations-state-now-age`. The starting HEAD was
`fb3b7f38`; `git diff --stat 3bc87583 HEAD` before A showed only `docs/codex/CODEX-STATE-NOW-AGE.md`, so the tested
baseline production code is exactly `3bc87583`. A's cases were run against that code before B.

I searched the existing Start tests, `tools/` for start/timing/benchmark helpers, and `docs/codex/` for STATE-NOW-AGE
and timing evidence. The implementation reuses `HandoverState.Read`, `ReadRecords`, `StateNow`, `Stamp`, `Git.Exec`,
and the existing throwaway-repo and rolled-back database patterns. No parallel renderer or application was added.

No existing test was changed. No solution build, full Framework test suite, `kor testdiff`, installation, push,
settings edit, or hook-file edit was performed. Git's existing post-commit hook invokes the installed kor to write
`brain.Event`; the three commits therefore use an empty hooks directory through command-scoped `git -c core.hooksPath=...`,
without changing configuration. The new live case and the timing test use rolled-back transactions; the measured
state CLI path is read-only.

## What changed

- `HandoverState` retains its positional constructor. Its new `LastChangedAt` and `AgeWhy` init properties carry
  the file's last committer timestamp or the explicit failure reason. One additional `Git.Exec` uses the existing
  three-second timeout: `git log -1 --format=%cI <resolved HEAD sha> -- <resolved handover path>`. The strict ISO
  timestamp includes its offset. Timeout, failed execution, empty output, and unparseable output are distinct.
- `StartRecord.CreatedAtUtc` is a nullable init property, populated from `RecordColumns` for both lane and Office
  result sets. The open-issues projection retains its existing shape and skips this extra ordinal; the live case
  reads an open issue through the same batch to exercise that boundary.
- The pure `StateNowAge` function compares instants and filters by the requested lane, decision kind, status,
  and a timestamp **more than** the named two-minute `StateNowClockAllowance` after the handover commit. The comment
  explains the PC/KOR-APP01 clock difference. Office-list rows never enter this comparison. Missing record times
  do not count. Neither handover age property set means not asked; no section means no age line.
- The line is added once, in `StateNow`, immediately under its heading and before the dirty-file notice. It names
  the newest decision by timestamp, with descending id as a tie-breaker, and prints at most five ids with the true
  additional count. The maximum database name length and integer-id widths keep it below 400 characters. It survives
  the State section cut, the Record floors and final cut, and page one. An unreadable commit time gets the explicit
  could-not-check line in that same place.

## Tests: before and after

Both runs used the same command, with `base.trx` then `after.trx` as the log filename:

```powershell
dotnet test 'Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj' -c Debug --filter 'FullyQualifiedName~Kor.Operations.Framework.Tests.Start' --logger 'trx;LogFileName=base.trx' --results-directory '.state-now-age-work' -nologo
```

This selects the nine existing Start classes plus the new `StartAgeTests` class. The dotnet command was not piped.
The initial test-file build caught two xUnit analyzer warnings about `Assert.Single(Where(...))`; both were corrected
to the predicate overload before A. The two completed scoped runs built successfully with warnings treated as errors.
The built Framework assembly lacked the age-line literal before and contained it afterward (checked as UTF-16).

| Population | Baseline | After |
|---|---|---|
| New cases | 17 passed, **21 failed** | **38 passed, 0 failed** |
| Existing cases | 201 passed, 4 failed | 201 passed, same 4 failed |
| Total | 218 passed, 25 failed, 0 skipped / 243 | 239 passed, 4 failed, 0 skipped / 243 |

The 17 exclusion/control cases already passed at base; they are green-to-green controls, not claimed as red-to-green
gates. The 21 positive cases failed on assertions against the unchanged implementation. Test-only reflection sets
the new init properties when present and leaves them absent at base, so A compiles and demonstrates missing behavior
instead of substituting compiler errors for red cases.

| Case in `StartAgeTests` | Variants | Base → after |
|---|---|---|
| `NewerDecisionIsNamedDirectlyUnderTheHeadingInEveryRenderer` | State, Record, PagesBody; id/name/time and position | 3 red → 3 green |
| `NewerStaleDecisionStillGivesTheAgeLine` | State, Record, PagesBody; Ian's override | 3 red → 3 green |
| `OnlyMoreThanTwoMinutesIsKnownToBeNewer` | -1, 0, 1, 2 minutes; 3 minutes | 4 green → green; 1 red → green |
| `OneTickBeyondTheAllowanceCounts` | Strict boundary above two minutes | Red → green |
| `TheSameInstantWithAnotherOffsetIsNotNewer` | Same instant at +00:00 and +09:00 | Green → green |
| `NonDecisionsAndWithdrawnDecisionsDoNotGiveTheLine` | Finding, lesson, reference; retired, superseded decision | 5 green → green |
| `NoDecisionsOrAnUndatedDecisionGivesNoLine` | Empty list and null record timestamp | Green → green |
| `OfficeListAndAnotherLaneAreExcluded` | All three renderers; also a same-lane row misfiled in Office | 3 green → green |
| `ThreeNewerDecisionsNameTheNewestTimeThenTheOtherIds` | Timestamp order differs from id order; `and 2 more` | Red → green |
| `SevenNewerDecisionsKeepTheTrueCountAndOnlyFiveIdsUnder400Characters` | 120-character name; true count 6; five ids | Red → green |
| `UnreadableCommitTimeSaysWhyInEveryRenderer` | Timed out, failed, no output, unparseable; each checks all renderers | 4 red → green |
| `NotAskedOrNoSectionHasNoAgeLine` | All three renderers; neither property, absent section, absent handover | 3 green → green |
| `StateCutKeepsTheAgeLineAndEndsWithTheCutNote` | Over 15,000 characters; older and unknown-age lines | 2 red → green |
| `RecordWithEverySectionAtItsFloorStillKeepsTheAgeLine` | Exactly HookBudget; STATE NOW at floor; final cut note | Red → green |
| `PageOneKeepsTheAgeLineAsLineTwoOfTheFirstBlock` | Multiple pages; age line is line 2 of block 1 | Red → green |
| `GitReadsTheHandoversCommitterTimeNotHeadOrAuthorTime` | Default path and `_five-questions` citation to `docs/LEAD-HANDOVER-x.md` | 2 red → green |
| `LiveViewExcludesWithdrawnDecisionsAndCarriesTheDatabaseTimeThroughBothReads` | Rolled-back `zz-test-` lane; withdrawn/superseded absent, live decision present; both readers; open issue | Red → green |

The git cases use local throwaway repositories, no hooks or signing, different author/committer dates, and a later
unrelated HEAD commit. The live case reads the database-assigned timestamp back independently through RecordStore
and compares it with both Start read paths before checking the rendered line.

These four existing failures match by full test name before and after; none was fixed or loosened:

| Existing case | Base | After |
|---|---|---|
| `StartLiveTests.LiveFrameworksStartIsWithinTwiceItsStepZeroBudget` | Median **3.55 s**, limit 2.82 s | Median **3.85 s**, same limit |
| `StartPagesLiveTests.TheLanesWholeMemoryIsOnThePagesAndWithinTheWiring` — Framework | Needs 49 pages, 40 wired | Same |
| Same method — KOR.Drafter | Needs 88 pages, 40 wired | Same |
| `StartSplitLiveTests.LiveTheSidePartsPrintSessionStartJsonWithinBudgetAndWriteNothing` | First memory page lacks `LEGACY MEMORY (` | Same |

## Timing

Twenty measured samples per path, per version; no discarded samples or unmeasured warmup. Median is the mean of
sorted samples 10 and 11. Each CLI sample launches the worktree's Debug `kor.dll` via `dotnet`, with a fresh temporary
`--cache-dir`, and includes process startup, output draining, and exit. Every output was checked for the live STATE
NOW heading and absence of the late/unreadable/cache fallback markers. It never invokes the installed kor.

The CLI working directory was `C:\VIsual Studio Projects\Operations-state-now-age` in both cohorts, for both modules.
RepoLocator reads the sibling `Framework` and `KOR.Drafter` repositories in both versions. The working directory
and the resolved repository folders were unchanged between cohorts; no main-checkout/worktree substitution was made.

The load-and-render cohort is **the existing budget test's exact stopwatch**, including connection, load, render,
and rollback, run four times with five samples each. It calls `ModuleState.Load` with `FrameworkDir()` resolving to
`C:\VIsual Studio Projects\Framework`, identically before and after. I pooled its 20 printed samples and calculated
their median, rather than taking a median of four medians. The test prints to 0.01 s, which limits this cohort's
precision. Each invocation failed its unchanged 2.82 s threshold, as did the scoped baseline and after runs.

The repeated timing-test command was:

```powershell
dotnet test 'Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj' -c Debug --no-build --no-restore --filter 'FullyQualifiedName=Kor.Operations.Framework.Tests.StartLiveTests.LiveFrameworksStartIsWithinTwiceItsStepZeroBudget' --logger 'trx;LogFileName=before-load-1.trx' --results-directory '.state-now-age-work' -nologo
```

It was repeated as `before-load-1` through `before-load-4`, then `after-load-1` through `after-load-4` after the
changed build. No test suite or build launched by this task ran concurrently with any timing cohort. Source edits
during the baseline timing did not change the loaded binaries: these timing-test runs explicitly used `--no-build`.

| Path (20 before / 20 after) | Before median | After median | Added median | Before range | After range |
|---|---:|---:|---:|---:|---:|
| Framework `start --part state --text` | 1.133120 s | 1.039401 s | **-0.093718 s** | 0.937040–1.634485 s | 0.942691–2.196280 s |
| KOR.Drafter `start --part state --text` | 1.134284 s | 1.266231 s | **+0.131947 s** | 0.962122–2.011885 s | 1.064560–1.596783 s |
| Existing Framework load-and-render | 4.035 s | 4.165 s | **+0.130 s** | 3.45–6.60 s | 3.53–15.76 s |

**No measured added median exceeds 0.15 s.** One additional git process remains; the explicit could-not-check line
was not traded away. These sequential live-machine measurements include substantial variability, especially the
15.76 s load-and-render outlier, and do not establish a general speedup or isolate the git process's cost.

The 20 load-and-render samples, grouped by invocation and sorted within each group as the existing test prints them:

- Before: `3.45, 3.67, 3.74, 3.97, 4.25`; `3.47, 3.51, 3.59, 3.73, 4.13`;
  `3.81, 4.29, 4.87, 4.98, 6.60`; `3.76, 4.10, 4.19, 4.64, 4.84`.
- After: `3.53, 3.60, 3.61, 3.75, 4.12`; `3.64, 3.94, 4.32, 5.46, 15.76`;
  `3.82, 4.48, 5.22, 6.74, 7.76`; `3.75, 4.02, 4.21, 4.25, 4.56`.

Raw TRX results, all CLI timing samples, the timing script and temporary caches are retained locally under the
ignored `.codex_builds/state-now-age/` directory. They are not part of the three commits. The response records the
commands as executed before that scratch-directory move.

## Coverage, limits, and a same-class miss (office rule 11)

**Covered:** relative age of a read STATE NOW and dated, non-withdrawn decisions in its lane; stale decisions count;
timestamp ordering with offsets and clock allowance; every requested render path and trim; file-specific git history;
unreadable-age messages; SQL timestamp propagation and the live view's retirement/supersession exclusions.

**Not covered:**

- Contradiction: a decision that agrees with the handover is flagged all the same. This is an age signal.
- Semantic edits: committing a change to the handover without updating STATE NOW can silence the line. A completely
  unchanged file in an unrelated commit does not advance `git log -- <path>`; the throwaway cases prove that.
- Original decision time: a decision re-recorded with a new `CreatedAtUtc` can be flagged even if its substance is old.
  A source-changed (`stale`) decision is **not missed on that basis**; this corrects the brief's original limitation.
- Office authority: a newer Office-lane decision can overrule a module handover but is never named by this line.
- Cache age: a start printed from cache is as old as that cache; this change does not refresh or invalidate it.
- Git history completeness, machine clocks drifting by more than two minutes, and whether the section's content is
  true. The failure-message tests inject each reason; they do not force an actual git process timeout or malformed
  output. CLI timings are local observations, not an upper latency bound.

**One same-class fault still missed:** someone edits only the handover's historical log and commits it after a
contradictory decision, leaving STATE NOW untouched. The file's commit time advances and the age line disappears
although the state text is still out of date. Detecting that would need section-level history or semantic review.
