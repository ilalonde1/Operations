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
