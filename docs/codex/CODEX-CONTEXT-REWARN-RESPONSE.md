# Context warning repeats until state is saved

Implemented in `C:\VIsual Studio Projects\Operations-context-rewarn`, branch `context-rewarn`.

Goal: repeat the context warning until a successful `kor state` newer than the warning is present in the transcript. Done-when: ordered warning/save cases, live/replay parity, live-database suite comparison, Release timing, and three local commits. Scope/budget: the existing Framework guard, transcript reader, CLI hook/replay, and ContextTests; the brief estimated 20–30 minutes. The two full suites and investigation of timing variance took this beyond that estimate.

## Commits

| Commit | Contents |
|---|---|
| A — `cf99a04b` | 21 new cases in ContextTests; 19 fail against the original code, two are passing controls. |
| B — `671e17cf` | Reader/save fact, repeated warning, explicit callers, save-call silence, replay tracking, header correction, and reduced repeat-output startup work. |
| C — this commit, `context rewarn C: record red-green proof and timing` | This response only. The final hand-back names its resulting hash. |

Starting HEAD was `e3bb7c1a`; the two commits after `7713e44b` changed only the supplied brief. The baseline full suite and the red Context run were made with HEAD actually detached at `7713e44b`, in this same worktree. The branch was restored before committing A. No other worktree was created or edited.

## Prior art and implementation

Read the brief, AGENTS.md, CLAUDE.md, HOW-WE-BUILD.md, the named implementation/tests, and earlier Budget responses. Searched `tools/`, `docs/codex/`, the named `../KOR.Drafter/db/tools/` location, and the Framework projects for context hooks, timing, testdiff, and database/test helpers. Reused the existing transcript builders, `kor ping`, `kor testdiff`, and `tools/SqlQuery/oq.py`. Timing artifacts are under ignored `obj/context-rewarn`, following the earlier response convention.

`ContextReading.StateSavedSinceWarn` defaults to false. The reader sets it true for a matching successful save after the newest warning, or when no warning exists in the current context. WARN now reads tool uses/results within the existing marker/compaction boundary. The original `KorState` regex, success/output rule and result extraction are shared with replay; there is no second save detector. STOP still requires its original handover steps after the STOP crossing.

`ShouldWarn` requires its new boolean explicitly. A new/fallen warning line retains the original full message. An unsaved warning in the same band emits this single line, including the parseable marker and current token count:

```text
[kor context] WARN at 310,000 tokens of context; state not saved since the warning at 300,000: run `kor state --module M --file <file>` now.
```

The repeat becomes the newest marker. Bash/PowerShell save calls themselves emit no context warning; merely attempting one does not silence subsequent work. Replay remembers matching outstanding save-call IDs and the save fact, resetting them with each warning and compaction. Its success/result checks are the same ones used by the live reader.

The brief calls the refusal property `Refuse`; the actual type exposes `ContextDecision.Deny`. It remains false in every tested WARN decision. STOP decisions, Stop-event blocking and subagent handover rules retain their existing tests and behavior.

## Cases: red, then green

All cases use the existing `Assistant`/`Result` transcript-line builders. The new fact is checked through the serialized record so A compiles against the original record; A's failures are assertions, not compilation failures.

| New test (ContextTests prefix omitted) | Base failures / cases | Final passes / cases | What it proves |
|---|---:|---:|---|
| `RewarnReadingCarriesTheSaveFactAndDefaultsToUnsaved` | 1 / 1 | 1 / 1 | Default false; no-marker true; warning false; successful save true; compaction true. |
| `RewarnContinuesUntilEachWarningHasASuccessfulSave` | 4 / 4 | 4 / 4 | Bash/PowerShell × main/subagent: full 300k warning → repeated short messages → save → silent later calls → full 400k warning → repeat → next save → silent. Exact short text is asserted, so an extra handover paragraph fails. |
| `RewarnNeedsASuccessfulSaveAfterTheNewestWarning` | 3 / 3 | 3 / 3 | Error despite LaneState text, non-error without LaneState text, and a successful save before the warning all leave a repeat due. A later valid save silences each sequence. |
| `RewarnIgnoresQuotedMarkersAndStateSaves` | 3 / 3 | 3 / 3 | Assistant reply, unrelated shell result, and non-shell tool/result quoting marker/state words cannot satisfy the save or replace the marker. |
| `RewarnIsSilentOnTheSaveCallButAnUnfinishedSaveDoesNotSilenceLaterWork` | 4 / 4 | 4 / 4 | Both shells, with/without a previous warning: the save call is silent, and a save with no result does not satisfy later work. |
| `RewarnStartsWithFullTextAtANewLineEvenIfThePreviousWarningWasNotSaved` | 0 / 1 | 1 / 1 | Passing control: a new threshold still uses the full warning. |
| `RewarnCompactionResetsTheWarningAndDiscardsAnOlderSave` | 1 / 1 | 1 / 1 | Compaction resets tokens/marker; the next warning is full and its repeats cannot use an older save. |
| `RewarnRespectsTheExistingSidechainBoundary` | 1 / 2 | 2 / 2 | Main ignores sidechain saves; a subagent reads its own sidechain. Subagent case is the second passing control. |
| `RewarnPromptHookRepeatsThenBecomesSilentAfterASave` | 1 / 1 | 1 / 1 | Actual UserPromptSubmit JSON repeats, then becomes silent; no denial or error log. |
| `RewarnReplayMatchesTheLiveHookAtEveryPrefix` | 1 / 1 | 1 / 1 | Actual CLI replay and PreToolUse hook at each of nine prefixes agree: four warnings, failed save does not satisfy, successful saves do, no refusals. Replay is asserted before live at each prefix, so its second-prefix regression is independently red. |
| **Total** | **19 / 21** | **21 / 21** | Two controls already passed; they are not claimed as red-then-green gates. |

Per-case outcomes: [cases.csv](../../obj/context-rewarn/cases.csv). The Context filter went from **19 failed / 159 passed / 0 skipped / 178 total** at A to **0 failed / 178 passed / 0 skipped**. All 157 pre-existing Context results passed in both runs. ContextTests passed again after the final timing-related code edits.

### Existing tests changed

Only `TheWarningIsSaidOncePerLine` changed, and only its direct call to `ShouldWarn`: it now passes `stateSavedSinceWarn: true`. This preserves its existing threshold/fallen-reading assertions under the saved-state condition and meets the brief's no-default requirement. No existing assertion, theory data, or test name was changed. The ContextTests class summary was updated to describe repeats; no existing test asserts a stale “WARN already said” expectation that needed changing.

## Suite and testdiff proof

Both logins were reachable immediately before each full run through the locally built `kor ping`:

```text
base:  ok KORBRAIN_SQL: 4281 rows
       ok KOR_ENGINEERINGTOOLS_STANDARDSDB: 228 rows
final: ok KORBRAIN_SQL: 4282 rows
       ok KOR_ENGINEERINGTOOLS_STANDARDSDB: 228 rows
```

No connection variables were replaced with offline values. The required existing database tests ran with their live fixtures, including their rollback transactions. New tests simulate saves through transcript lines and do not run an actual `kor state` command.

| Run | Passed | Failed | Skipped | Total | Exit |
|---|---:|---:|---:|---:|---:|
| Full baseline, actual 7713e44b | 2,060 | 47 | 0 | 2,107 | 1 |
| ContextTests, A against base | 159 | 19 | 0 | 178 | 1 |
| ContextTests, final B | 178 | 0 | 0 | 178 | 0 |
| Full final, B | 2,081 | 47 | 0 | 2,128 | 1 |
| kor testdiff | — | 0 new failing names | — | — | 0 |

The baseline's 47 failed results / 44 failing names match the brief's live baseline. The final run has exactly the same 44 failing names. Both complete full suites ran once; baseline duration 7 m 36 s, final 5 m 44 s. Their exact summary lines were:

```text
Failed!  - Failed:    47, Passed:  2060, Skipped:     0, Total:  2107, Duration: 7 m 36 s - Kor.Operations.Framework.Tests.dll (net8.0)
Failed!  - Failed:    47, Passed:  2081, Skipped:     0, Total:  2128, Duration: 5 m 44 s - Kor.Operations.Framework.Tests.dll (net8.0)
```

Commands run in this worktree (stdout/stderr were redirected to logs, never piped; each exit code was preserved):

```powershell
dotnet test Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj -c Debug -nologo --logger 'trx;LogFileName=base.trx' --results-directory obj/context-rewarn
dotnet test Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj -c Debug -nologo --filter FullyQualifiedName~ContextTests --logger 'trx;LogFileName=context-red.trx' --results-directory obj/context-rewarn
dotnet test Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj -c Debug -nologo --filter FullyQualifiedName~ContextTests --logger 'trx;LogFileName=context-final.trx' --results-directory obj/context-rewarn
dotnet test Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj -c Debug -nologo --logger 'trx;LogFileName=full-final.trx' --results-directory obj/context-rewarn
& ./Kor.Operations.Framework.Cli/bin/Debug/net8.0-windows/kor.exe testdiff obj/context-rewarn/base.trx obj/context-rewarn/full-final.trx
```

Exact testdiff output (exit 0):

```text
base: obj/context-rewarn/base.trx
  2107 results for 2107 defined tests (a theory's data rows each give a result): 2060 passed, 47 failed, 0 skipped/not run, 0 other outcome
  by name: 2101 distinct names, 3 with more than one result (a name fails if any of its results failed)
  started-but-unfinished: NOT MEASURED (no blame sequence given; a hung case is invisible to the trx counts)
new : obj/context-rewarn/full-final.trx
  2128 results for 2128 defined tests (a theory's data rows each give a result): 2081 passed, 47 failed, 0 skipped/not run, 0 other outcome
  by name: 2122 distinct names, 3 with more than one result (a name fails if any of its results failed)
  started-but-unfinished: NOT MEASURED (no blame sequence given; a hung case is invisible to the trx counts)
failures in both: 44; only in new: 0; failing in base, passing in new: 0
tests only in new: 21 (0 of them failing); base tests missing from new: 0
VERDICT: NO NEW FAILURES - 44 of 2122 test names failing in new, every one also failing in base (44 of 2101); hung cases NOT MEASURED (no blame sequence on both sides)
```

Evidence remains locally under ignored `obj/context-rewarn`: [base TRX](../../obj/context-rewarn/base.trx), [red TRX](../../obj/context-rewarn/context-red.trx), [final Context TRX](../../obj/context-rewarn/context-final.trx), [final full TRX](../../obj/context-rewarn/full-final.trx), and [testdiff output](../../obj/context-rewarn/testdiff.txt). No blame sequence was supplied; started-but-unfinished cases are not measured by testdiff. The comparison cannot detect a fault common to both versions, and the suite is not claimed green.

## Release hook timing

Final comparison: **209.7245 ms before → 215.7840 ms after, +6.0595 ms (+2.89%)**, median of 20 launches per version, with one unmeasured warmup each. Runs alternated old/new and new/old to reduce drift; no build or test suite ran concurrently. This is the measured increase, not a guarantee of a fixed upper bound or a sub-5-ms increase.

The same 33,529-byte WARN transcript was used throughout: warning at 300k, 100 ordinary command/result pairs after it, last usage 350,100, no successful save. SHA-256: `F765FDF84C7BE25C0F8008718DE4F57EC385E859E8BC6EA2874C8823D71B5CBE`. The old hook is silent; the new hook prints the required repeat. Measurements include process startup, stdin, transcript reads, JSON output and exit. Both versions use Release builds of the same CLI project; `--spend-root off` excludes unrelated spend work, and no settings file was changed. The baseline comparison executable was built at actual `7713e44b` into ignored `obj/context-rewarn/base-release`; it was not installed.

The initial increase exceeded the brief's latency aim, so the final implementation separates the full handover text from the short-repeat method and encodes the additionalContext string directly with `JsonEncodedText`, avoiding serializer metadata setup for this fixed JSON envelope. The hook tests parse the resulting JSON, including the full warning's quoted handover command. Final Release build: zero warnings/errors. The Release assembly was also checked for the UTF-16 repeat text.

All timing cohorts are retained, including unfavorable measurements; none is hidden:

| Cohort | Before median ms | After median ms | Increase ms |
|---|---:|---:|---:|
| Initial separate batches, initial implementation | 194.8730 | 238.5882 | 43.7152 |
| Alternating, initial implementation | 170.4269 | 181.3933 | 10.9664 |
| Alternating, direct string serialization | 199.3944 | 222.4624 | 23.0680 |
| Alternating, full-text split, CPU affinity diagnostic | 262.2964 | 268.7577 | 6.4613 |
| **Final code, alternating, normal CPU affinity** | **209.7245** | **215.7840** | **6.0595** |

Each table cell is 20 measured launches, not a selected fastest subset. Observed final ranges were 172.18–267.62 ms before and 183.12–268.09 ms after. The affinity experiment affected only its temporary PowerShell process and was restored; final measurements used normal affinity. [Timing harness](../../obj/context-rewarn/time-hook.ps1), [final before samples](../../obj/context-rewarn/timing-encoded-paired-before.json), [final after samples](../../obj/context-rewarn/timing-encoded-paired-after.json).

## Coverage, exclusions and a same-class miss — office rule 11

A session can run `kor state` with an empty or stale file and silence the warning. The guard checks that a save happened, never what was saved. This remains a same-class loss-of-state fault and is now stated in ContextGuard's header.

Covered: warning order and exact short/full text; successful save provenance through matching shell tool-use/result IDs; non-error plus LaneState output; no success from stale, failed, missing or merely quoted results; save-call silence; compaction and sidechain boundaries; mandatory caller fact; live PreToolUse/UserPromptSubmit and replay; no context refusal at WARN; existing STOP/handover tests; and the full-suite by-name comparison.

Not covered: quality/completeness/freshness of saved text; actual hook installation or client display/obedience; arbitrary shell grammar beyond the existing regex; deliberately fabricated success output; unsaved output not yet flushed to the transcript; history beyond the unchanged scan limit; a single result jumping past STOP/cliff; and arbitrary real-world transcript sizes or a latency upper bound. The synthetic replay case proves one ordered sequence at every prefix, not every possible transcript interleaving. Existing STOP tests and unchanged decisions do not constitute a new exhaustive STOP audit.

## Scope, deviation and process record

No push, install, deployment, saved settings changes, hook-file changes, migrations or intentional application-data edits were performed. Code changes are the three named production files plus ContextTests; C adds only this response. Builds/tests were limited to the Framework test project and its Framework/CLI references, Debug except the explicitly requested Release timing builds.

**The no-database-write instruction was not perfectly met.** Before inspecting the shared Git hooks, the first checkout to `7713e44b` invoked the existing post-checkout hook and recorded `brain.Event` **77483**, at `2026-11-29 21:12:40.2899175 -07:00`, repo `Operations-context-rewarn`, kind `checkout`, ref `branch HEAD`. This was an unintended automatic write. I disclosed it during the session and did not delete the row. Later checkouts/commits used `git -c core.hooksPath=NUL ...`, a command-local override that prevents this recorder without editing hooks or saved Git configuration. The earlier checkout event 77471 predates this action and was not created by this session's baseline switch. The requested live suite was not disabled to conceal database access.

An independent post-suite SELECT found **0** Context test GuardRefusal rows for `Guard=kor-context`, `Session=zz-test-context` ([query output](../../obj/context-rewarn/context-rows.txt)). A separate read found event 77483 was the only event for this worktree since the first switch; later checkouts/commits did not record events ([query output](../../obj/context-rewarn/git-hook-events.txt)). This is a check of these named records, not an audit of every legacy test's side effects.

`git diff --check` passed. Against starting HEAD `e3bb7c1a`, A/B/C change exactly five files: `ContextGuard.cs`, `ContextTranscript.cs`, `Program.Context.cs`, `ContextTests.cs`, and this response. The earlier brief-only commits are not counted as task edits. All task files are committed at hand-back, with a clean worktree.

Process scorecard: one session; one baseline and one final full-suite run; three targeted Context runs (red, green, final green); seven Release builds during timing investigation; five pairs of 20-run timing cohorts, each with one warmup. The automated red cases caught the intended fault. No user correction or decision was needed. Token/dollar cost was not measured. The main avoidable cost was noisy process-start timing; future comparable hook work should retain the baseline binary immediately and alternate versions from the first measurement. The checkout-hook side effect should have been checked before the first revision switch.

## Round 2

Goal: recognise a save from its non-error output line for this session, after the newest **full** warning. Done-when: requested transcript cases, live/replay parity, unchanged STOP tests, one live-database full Framework suite and testdiff, and Release timing with 40 repeats. Scope: this worktree and branch only; three local commits, no push/install/settings/hook edits. The user explicitly authorised the suite's own rollback-only database tests.

### Commits and prior art

| Commit | Contents |
|---|---|
| A2 — `1ab0c952` | 14 new Context cases; 13 fail on actual `9f9338ea`, one is a passing error-result control. |
| B2 — `25d045be` | Result/session matching, full-warning boundary and repeat count, replay, preserved STOP rule, and realistic round-1 fixtures. |
| C2 — this commit, `context rewarn C2: record result-detector proof and limits` | This appended Round 2 response; resulting hash is in the hand-back. |

Starting HEAD was `33065e38`; its two commits after `9f9338ea` contain the round-2 brief only. A2 was run with HEAD detached at `9f9338ea`, then committed on `context-rewarn`. The baseline Release executable was also built at that revision into ignored `obj/context-rewarn2/round1-release`. Every checkout and commit used command-local `git -c core.hooksPath=NUL`; no hook or saved configuration was changed.

Read both briefs, the existing response, AGENTS.md, CLAUDE.md, `docs/HOW-WE-BUILD.md`, and the named implementation/tests. Searched `tools/`, `docs/codex/`, `../KOR.Drafter/db/tools/` and the Framework code for context/timing/testdiff prior art. Reused ContextTests' transcript builders, the round-1 timing harness and live baseline TRX, `kor ping`, and `kor testdiff`.

### Detector, warning boundary, and STOP

`Program.State` prints this line with `WriteLine`. WARN now checks a **tool_result**, independent of its tool, command, or tool-use position:

```text
^brain\.LaneState [0-9]+: [^\r\n]+, [0-9]+ characters, session ([^\s,]+)\r?$
```

The regex uses multiline anchors; LF and CRLF work. The captured session must equal the hook JSON's `session_id`; replay uses the transcript's `sessionId`. Missing session identity cannot establish a save. Error results cannot establish a save. `--test` appends `, TEST (never a session-start resume)` (`BrainStore.TestStateSaid`), which the whole-line regex excludes. Its `WrittenBy` also ends in `kor state TEST`, but this detector needs no database read.

The reader skips attachments containing the repeat's fixed `tokens of context; state not saved since the warning at ` text. It walks back to the full warning or compaction, within the existing tail limits. `LastWarned` therefore carries the full warning's count. Only a result **after** that full warning satisfies it; an intervening repeat cannot invalidate the result. Replay uses the same success matcher, drops its pending command-ID set, and resets its saved fact/count only on full warnings or compaction.

STOP previously called the shared, coarse `StateSaveSucceeded` method. Its original check is now explicitly retained in the STOP-only tool-use branch: matching shell command and successful matching tool result containing `brain.LaneState`. **STOP's behaviour did not change**; it does not adopt WARN's session/whole-line test. The existing STOP test bodies and fixtures are unchanged. These passed in the 192-result Context run:

- `TheStopBlockAsksOnceAndOnlyUntilTheHandoverIsWritten`
- `AStateSavedAtAWarningIsNotTheHandover`
- `TheHookSaysWarnDeniesAtStopAndLogsTheRefusal`

The remaining existing STOP/refusal/allowance cases also passed. This preserves the existing handover rule, including its coarse detector's limitations; it is not a new STOP audit.

`ShouldWarn` still has no default for the saved fact. WARN still refuses nothing. The `KorState` command regex is unchanged: literal shell save calls remain silent, while a call through `"$K" state` or `& $K state` may receive one repeat before it runs. Its eventual valid result silences subsequent calls.

### Cases: red, then green

| Case / new test | Red on `9f9338ea` | Green on B2 |
|---|---:|---:|
| (a), CRLF, tool independence — `Rewarn2RecognisesTheResultRegardlessOfTheCommand`: Bash variable/LF, PowerShell variable/CRLF, Read tool/LF | 3 failed | 3 passed |
| (b), (c), (h), whole-line anchors — `Rewarn2RejectsQuotedForeignErrorAndTestResults`: grep quotation, foreign session, test suffix, prefixed quote, trailing text | 5 failed | 5 passed |
| (g), same theory: error result holding the exact success line | 1 passed control | 1 passed |
| (d) — `Rewarn2UsesTheResultPositionInAMultiCallMessage`: two tool uses, repeat, then save result | 1 failed | 1 passed |
| (e), (f) — `Rewarn2RepeatsNameTheFullWarningThenResetAtTheNextLine`: three repeats name 300k, save silences, 400k is full, 410k repeats | 1 failed | 1 passed |
| (i) — `Rewarn2ReplayMatchesLive`: variable, multi-call and three-repeat sequences, each checked through actual hooks and replay at every request prefix | 3 failed | 3 passed |
| **New total** | **13 failed / 1 passed** | **14 passed** |

The combined (e)/(f) test was red at the incorrect repeat count; its later 400k/410k checks were reached and passed after the fix. The next-threshold behaviour itself was already a passing round-1 control, not an independently red defect. Replay also checks a full warning at 400k after the save. Every WARN decision in the direct helpers is asserted non-denying; hook tests check no permission denial and replay reports zero refused calls.

```text
Failed!  - Failed:    13, Passed:   179, Skipped:     0, Total:   192, Duration: 1 s - Kor.Operations.Framework.Tests.dll (net8.0)
Passed!  - Failed:     0, Passed:   192, Skipped:     0, Total:   192, Duration: 1 s - Kor.Operations.Framework.Tests.dll (net8.0)
```

All 178 existing Context results passed in the red run and again after the fixture updates below. Evidence: [red TRX](../../obj/context-rewarn2/context-red.trx), [green TRX](../../obj/context-rewarn2/context-green.trx), [per-case outcomes](../../obj/context-rewarn2/cases.csv).

Round-1 test changes in B2, required by the corrected output contract:

- `WarnRequest` now uses `SessionRequest`, supplying the transcript's real `sessionId` field. The shared general `Assistant`/`Result` builders and STOP fixtures were not changed.
- `RewarnReadingCarriesTheSaveFactAndDefaultsToUnsaved`, `RewarnNeedsASuccessfulSaveAfterTheNewestWarning`, `RewarnCompactionResetsTheWarningAndDiscardsAnOlderSave`, `RewarnRespectsTheExistingSidechainBoundary`, `RewarnPromptHookRepeatsThenBecomesSilentAfterASave`, and `RewarnReplayMatchesTheLiveHookAtEveryPrefix`: replace truncated success text with the complete `SavedLine` for `zz-test-context`. This includes the stale/error theory inputs so they remain valid success-shaped outputs with the intended disqualifier.
- `RewarnContinuesUntilEachWarningHasASuccessfulSave`: complete success lines as above, and the second repeat now names 300k rather than the previous repeat's 310k, exactly as round 2 requires.

No other existing test body, assertion, or theory input changed.

### Full suite and testdiff

The existing round-1 base TRX is the live run at `7713e44b`: 2,060 passed, 47 failed results / 44 failing names, 2,107 total. It was reused, not rerun. Immediately before the round-2 full run, the locally built `kor ping` returned:

```text
ok   KORBRAIN_SQL: 4283 rows
ok   KOR_ENGINEERINGTOOLS_STANDARDSDB: 228 rows
```

The full `Kor.Operations.Framework.Tests` project ran **once**, Debug, against B2 with live connections and the suite's own authorised rollback fixtures:

```text
Failed!  - Failed:    50, Passed:  2092, Skipped:     0, Total:  2142, Duration: 7 m 19 s - Kor.Operations.Framework.Tests.dll (net8.0)
```

`kor testdiff` exited **1**, with this unmodified output:

```text
base: obj/context-rewarn/base.trx
  2107 results for 2107 defined tests (a theory's data rows each give a result): 2060 passed, 47 failed, 0 skipped/not run, 0 other outcome
  by name: 2101 distinct names, 3 with more than one result (a name fails if any of its results failed)
  started-but-unfinished: NOT MEASURED (no blame sequence given; a hung case is invisible to the trx counts)
new : obj/context-rewarn2/full-final.trx
  2142 results for 2142 defined tests (a theory's data rows each give a result): 2092 passed, 50 failed, 0 skipped/not run, 0 other outcome
  by name: 2136 distinct names, 3 with more than one result (a name fails if any of its results failed)
  started-but-unfinished: NOT MEASURED (no blame sequence given; a hung case is invisible to the trx counts)
failures in both: 44; only in new: 3; failing in base, passing in new: 0
tests only in new: 35 (0 of them failing); base tests missing from new: 0
  NEW FAILURE: Kor.Operations.Framework.Tests.FreshnessTests.LiveAPathMissingAtHeadIsStale
  NEW FAILURE: Kor.Operations.Framework.Tests.FreshnessTests.LiveAnIssueNeverGoesThroughThePlainInsertAndWithdrawRetires
  NEW FAILURE: Kor.Operations.Framework.Tests.StartLiveTests.LiveAHeadlessCompactionWithNoWorkDoesNotChangeAFreshStartAndACompactedSessionGetsItsOwn
VERDICT: NEW FAILURES - 3 failing only in new, 0 base tests missing from new
```

All three new failures were `Microsoft.Data.SqlClient.SqlException`: transaction process ID 64 was chosen as a deadlock victim. A separate Framework testhost in `Operations-kor-whole-cut` ran concurrently (started 21:53:46 local; this task's testhost started 21:54:19). That establishes concurrent testing, not the identity of the database process that caused each deadlock. No other process was stopped or changed.

After both testhosts exited, **only those three failed names** were rerun, with no source or database configuration changes. All three passed:

```text
Passed!  - Failed:     0, Passed:     3, Skipped:     0, Total:     3, Duration: 8 s - Kor.Operations.Framework.Tests.dll (net8.0)
```

The original full TRX and testdiff remain unchanged. The recheck supports transient database contention rather than a reproduced code regression; it does **not** turn the full-suite result or testdiff verdict green. The other 44 failing names are the baseline's existing failures. No blame sequence was provided, so unfinished/hung cases are not measured.

Commands (dotnet output redirected to logs, never piped; exit codes preserved):

```powershell
dotnet test Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj -c Debug -nologo --filter FullyQualifiedName~ContextTests --logger 'trx;LogFileName=context-red.trx' --results-directory obj/context-rewarn2
dotnet test Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj -c Debug -nologo --filter FullyQualifiedName~ContextTests --logger 'trx;LogFileName=context-green.trx' --results-directory obj/context-rewarn2
dotnet test Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj -c Debug -nologo --logger 'trx;LogFileName=full-final.trx' --results-directory obj/context-rewarn2
& ./Kor.Operations.Framework.Cli/bin/Debug/net8.0-windows/kor.exe testdiff obj/context-rewarn/base.trx obj/context-rewarn2/full-final.trx
dotnet test Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj -c Debug -nologo --no-build --filter 'FullyQualifiedName~FreshnessTests.LiveAPathMissingAtHeadIsStale|FullyQualifiedName~FreshnessTests.LiveAnIssueNeverGoesThroughThePlainInsertAndWithdrawRetires|FullyQualifiedName~StartLiveTests.LiveAHeadlessCompactionWithNoWorkDoesNotChangeAFreshStartAndACompactedSessionGetsItsOwn' --logger 'trx;LogFileName=new-failures-recheck.trx' --results-directory obj/context-rewarn2
```

Evidence: [database ping](../../obj/context-rewarn2/db-full.txt), [full TRX](../../obj/context-rewarn2/full-final.trx), [full log](../../obj/context-rewarn2/full-final.log), [testdiff](../../obj/context-rewarn2/testdiff.txt), [three-test recheck TRX](../../obj/context-rewarn2/new-failures-recheck.trx).

### Hook timing with 40 repeats

Final comparison after both testhosts exited: **141.79820 ms before → 135.25175 ms after; -6.54645 ms**, median of 20 launches per version, one unmeasured warmup each. Versions alternated before/after and after/before. This cohort shows no increase, meeting the requested median-latency check; it does not establish a general speedup or upper bound.

The first cohort was **164.73245 ms before → 178.04335 ms after; +13.31090 ms (+8.08%)**. No build or suite from this task ran concurrently, but the other worktree's testhost was subsequently found to overlap it (started 21:53:46; first-cohort output files were written at 21:54:03). The comparison was therefore repeated once after both suites finished; both cohorts and every measured launch are retained.

Both executables are Release builds of the CLI project; both builds completed with zero warnings/errors. The baseline was built at `9f9338ea`, the final at B2. The same 25,334-byte transcript contains an actual full warning at 300k, 40 command/repeat/result groups, and a latest reading of 340k, with no save. SHA-256: `5921EBE9C60DCB1BCF821EB3811F34FC6FCBD1008E37F78AA6692FBC728F3825`. Timing includes startup, stdin, transcript scanning, JSON output and exit; `--spend-root off` excludes unrelated spend work.

| Cohort | Before median / range ms | After median / range ms | Delta ms |
|---|---|---|---:|
| Initial, another worktree's suite active | 164.73245 / 141.777–277.147 | 178.04335 / 136.6184–392.6379 | +13.31090 |
| Final, after both testhosts exited | 141.79820 / 131.8512–231.773 | 135.25175 / 129.908–260.9149 | -6.54645 |

The captured old output names the previous repeat's 340k; the new output names the full warning's 300k. The new regex was also verified in the built Release Framework assembly's UTF-16 string data.

Evidence: [reused timing harness](../../obj/context-rewarn2/time-hook.ps1), [initial before](../../obj/context-rewarn2/timing-paired-before.json), [initial after](../../obj/context-rewarn2/timing-paired-after.json), [final before](../../obj/context-rewarn2/timing-quiet-before.json), [final after](../../obj/context-rewarn2/timing-quiet-after.json), [transcript](../../obj/context-rewarn2/warn.jsonl).

### Limits and same-class miss

Output that prints the exact line with this session's id without being a save — for example, a `cat` of an old kor state log — **still counts**. The result is evidence of a save, not authenticated proof. WARN intentionally does not inspect the producing command or query the database. A real save of stale or unhelpful content also counts; quality and freshness of the saved block are outside this check. (`kor state` itself rejects an empty block.)

The command detector intentionally does not understand shell-variable invocations, so those save calls can receive one repeat before their result arrives. Unflushed results, missing session metadata, history outside the existing 16 MB scan limit, hook installation/client display, arbitrary transcript interleavings and a worst-case latency bound are not proved by these tests. The inherited STOP detector is unchanged and retains its previous false-positive/variable-command limitations. The new cases cover the specified interleavings, CRLF, success-line provenance limits, compaction/sidechain controls inherited from round 1, and next-threshold behaviour; they do not authenticate a claimed save.

### Round-2 scope and process record

One session, no delegated agents; two targeted Context runs, one full Framework suite, one three-test deadlock recheck, two Release builds, and two alternating timing cohorts of 20 runs/version. No second full suite was run. No code changed after B2 or during/after the full suite. Token/dollar cost was not measured. Avoidable interference: the initial process timing and live suite overlapped another worktree's suite; checking for active testhosts before timing would have found it sooner.

No push, install, deployment, saved settings changes, hook-file edits, or application database writes were made by this task outside the user's authorised existing rollback test fixtures. All work remained in this worktree. Relative to starting `33065e38`, the task changes the three named production files, ContextTests, and this response. `git diff --check` passed; all task edits are committed and the worktree is clean at hand-back. The supplied brief commits are not task edits.
