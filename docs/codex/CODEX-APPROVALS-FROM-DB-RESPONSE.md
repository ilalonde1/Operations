# Approvals from brain.Event — response

Implemented on `approvals-from-db`. The recorded final full-suite run is **not green**: 2,508 passed / 4 failed,
including the three baseline failures and one existing budget fixture missing a transcript UUID. That fixture was
subsequently corrected and its class passed 2/2. The full suite was not repeated beyond the brief's one-final-run limit;
the original TRX and its `NEW FAILURES` verdict are preserved, not replaced with a composite result. A final recording
edge correction (D, described below) passed the 157-case consumer filter. Thus the final tree has focused verification,
but no fresh full-suite result after C/D.

| Commit | Work |
|---|---|
| `41483a7a` | `approvals from db A: cases (codex)` — cases only, 29 failures against unchanged base production code |
| `8bb4b75f` | `approvals from db B: ingest typed prompts and read shared approvals (codex)` |
| `5a79ac7a` | `approvals from db C: complete the budget hook transcript fixture (codex)` — one fixture field, no production change |
| `1001a5fa` | `approvals from db D: record token-bearing prompts beyond the text cap (codex)` |
| This response commit | Evidence, committed last |

A was never amended. Commits used ordinary `git commit`; no hook bypass, push, install, deployment, migration,
settings change, other guard change, or source edit outside this worktree was performed.

Goal: record the requested typed approvals and make the two kor decisions read the shared database. Done-when:
the provenance cases, reader/CLI, both consumers, rollback checks, timing and named baseline comparison are recorded.
Budget/scope: this worktree's Framework projects; one initial and one final full Framework run, sequential targeted
checks, Debug for tests and Release for the expressly requested timings. No numerical effort budget was supplied.

## What is recorded, and when

`Capture/ApprovalPrompt.cs` factors the prompt predicate out of `CoordinatorApproval.TypedApproval`. Ingestion and
historical role replay share it. Ordinary entries must be user/cli, this session, `typed` or `queued`, non-meta,
non-sidechain, without `toolUseResult`, text-only, human origin when present, with a parseable nonfuture timestamp.
`suggestion_accepted` is still excluded. Neither capture-ask's stored origin nor a recorder file establishes approval.

`Capture/ApprovalStore.cs` records a prompt only when it has a valid transcript UUID and a complete, unquoted,
unfenced `IAN-APPROVED-[A-Z-]+` token line, with optional arguments. Ordinary prompts are not stored by this feature.
One prompt can carry multiple tokens but produces one event:

```text
Module: Framework
Kind: gate
Outcome: ian-typed
Ref: prompt <session>:<uuid>
Session: <session>
Actor: kor approval
Detail: {session, uuid, line, at, entrypoint, promptSource, text, transcript, partialLastLine}
```

`at` is the transcript timestamp, not the insertion time. Text uses the existing `SecretGuard.Mask` and `Redact.Text`,
then is capped at 4,000 characters; `BrainStore.Insert` remains the sole write path and applies its existing fit/mask
again. Masking precedes clipping so a credential crossing the boundary cannot leak a prefix. A clipped final line is
excluded from matching: truncation cannot turn row `22480` into `2248`. A complete token ending at character 4000 is
still usable. A token outside the retained complete text cannot grant approval, but its typed prompt is still recorded
once, as the brief requires. The existing masker's classification
limits remain; no second credential classifier was added.

The real attachment cited by brain.Memory #133556 was inspected in the local Framework transcript
`2c92fbae-ad51-417d-bad0-908766b4de05.jsonl`, line 1274, UUID `3a89c1a4-789f-4b85-9814-bfa58b6cc329`.
It has root `entrypoint: cli`, `isSidechain: false`, and attachment `type: queued_command`, `commandMode: prompt`,
`humanTurn: true`, `origin.kind: human`, prompt text and timestamp. It lacks `promptSource`. These explicit fields
prove the queued-human case under the requested extension; stored `promptSource` is normalized to `queued`.
Missing human proof, peer origin, meta/sidechain/tool-result fields and suggestion-accepted sources are rejected.
The fixture preserves this field shape with sanitized values, rather than claiming byte-identical production data.

Ingestion runs in the existing `CaptureTool` path and inside `ApprovalStore.Find` before its query, for the calling
session. The latter defaults to `CLAUDE_CODE_SESSION_ID`; both guard consumers explicitly supply their hook/session
context. A query's optional session filter is separate from the calling session, so any-session lookup can find an
approval recorded on another machine without ingesting that machine's files.

The incremental `FindCached` scan was moved into ingestion and still uses `CheckCache` role snapshots. `RecorderHash`
and cached permission were removed. The checkpoint holds path, byte offset, physical line number, write time and a
hash of the preceding 256 bytes. It handles appended content, truncation, ordinary growing replacements, legacy cache
upgrade, partial UTF-8, and a JSON line whose newline has not arrived yet. Only the incomplete final line is retried.
Successful owned transactions checkpoint after commit; caller-owned transactions keep offsets only in that `BrainDb`
instance, so rollback cannot hide a prompt from a later transaction. No-token scans open no SQL connection.

Deduplication queries the session/UUID reference, not the line number. Sequential reingestion, cache loss and movement
within the transcript do not add another event. Two racing hooks can still insert two rows: no unique constraint or
migration was added. They are harmless for this reader, which chooses the newest matching prompt/event.

## Reader, CLI and consumers

`ApprovalStore.Find(pattern, since, session?)` returns `(Id, At, Session, Text)` or null. Additional optional parameters
supply the existing transaction, clock and ingestion context for hooks/tests. Its decision query reads only `brain.Event`
with `Kind=gate`, `Outcome=ian-typed`, prompt `at > since` and `at <= now`; a supplied session scopes the query. Results
are ordered by prompt timestamp, then event ID. Regex matching uses recorded text after the shared quote/fence
exclusions and incomplete-final-line exclusion. Regex execution has a timeout. Database errors propagate to the
consumer; there is no filesystem or cached-positive fallback.

```text
kor approval find --pattern REGEX --since-hours H [--session ID]
```

Success: exit 0 and one line `brain.Event #N <at> <session>: <text clipped>`.
No match: exit 1 and `no typed approval`.
Database/ingestion failure: exit 1 and an explicit error on stderr. Adding `--hook` cannot change failure into exit 0.
The CLI's success, no-match, calling-session ingestion, cross-session read and closed-database paths are exercised.

`CoordinatorApproval` now queries that reader for the exact coordinator token, this session, strictly under 12 hours.
`BudgetApproval` queries it for the exact `IAN-APPROVED-OVER-BUDGET <row>` or `IAN-APPROVED-BUDGET <row>` under the same
session/window rules. Both deny and report read errors. Budget ledger and enforcement calls pass their existing
transactions, including rollback-only tests. Existing coordinator lift auditing remains. Historical `role replay`
continues to reconstruct historical decisions from the transcript using the shared predicate; it is not the live guard.

The old `promptsDir` parameters remain for call compatibility but no longer affect decisions. Consequently the old
assertions that a missing, mismatched, malformed or rotated recorder vetoes a valid typed transcript had to change.
This is a required consequence of moving authority to the DB, and is an exception to the brief's blanket claim that
all existing-case answers can stay identical. Provenance, token/row matching, session, expiry and tool-result exclusions
are retained. Historical test names were kept for `testdiff`; comments identify the changed recorder assertions.
Existing transcript fixtures gained UUIDs and approval writes gained rollback transaction injection.

## Red/green evidence

The initial checkout was `9258fb7e`, not `09f31815`: the only difference was the supplied brief. I detached to
`09f31815` for the initial full suite and baseline Release build, then returned to `approvals-from-db`. A's targeted
red run used unchanged production code equivalent to `09f31815` and compiled successfully before failing assertions.

All following names are in `ApprovalStoreTests`. The original A run failed all 29 cases; the final targeted and full
runs passed them. Negative provenance cases already wrote no rows on base, but their end-to-end cases failed because
the DB-reader CLI did not exist. Positive ingestion cases failed on the missing event, not a compile error.

| Test name | Cases | Red → green |
|---|---:|---|
| `TranscriptProvenanceIsRecordedAndFoundOnlyWhenTyped` | 15 | 15 failed → 15 passed |
| `TypedUuidIsRecordedOnceEvenAfterCacheLossAndLineMovement` | 1 | failed → passed |
| `QuotesFencesAndOrdinaryTextCannotLift` | 6 | 6 failed → 6 passed |
| `ScopeAndPromptTimeControlTheNewestMatch` | 1 | failed → passed |
| `ReaderIngestsBeforeItsFirstDecisionAndThenNeedsOnlyDatabase` | 1 | failed → passed |
| `BudgetReaderIngestsBeforeDecisionAndUsesTheStoredRow` | 2 | 2 failed → 2 passed |
| `DbErrorNeverReturnsSuccessEvenWithHookFlagAndSaysWhy` | 1 | failed → passed |
| `CaptureMasksCredentialsCapsTextAndNeverRecordsAnOrdinarySecretPrompt` | 1 | failed → passed, fixture correction below |
| `PartialAppendIsRetriedAndASecondTypedUuidIsNotSkipped` | 1 | failed → passed |

The 15 provenance variants are `typed`, `queued`, `attachment` (accepted), and `sdk`, `meta`, `peer`, `side`,
`suggestion`, `tool`, `no-uuid`, `other-session`, `future`, `attachment-peer`, `attachment-no-human`,
`attachment-suggestion` (rejected). Quote cases cover blockquote, double quotes, both fence styles, prose mention and
ordinary no-token text. Budget cases cover both budget token names.

One A fixture needed correction in B: `ghp_` plus repeated `A` characters is deliberately a placeholder to the existing
masker. The test now uses the recognized synthetic value already used by `SecretGuardTests`. The corrected test was
also run against the untouched baseline Release `kor.dll` and Framework DLL and failed because capture wrote no row
(`approvals-corrected-fixture-base.trx`). Current binaries were restored and rebuilt before further verification.
A itself was not amended; no masking guard was changed.

`ApprovalStoreFollowupTests` adds 11 green boundary cases: `TruncationCannotChangeTheApprovedRowNumber`,
`ACompleteTokenEndingAtCharacter4000CanStillLift`, `DatabaseTextStillExcludesQuotedAndFencedTokens` (four cases),
`RolledBackScanNeverHidesThePromptFromANewTransaction`, `PartialUtf8AndLateNewlinePreservePhysicalLineNumbers`,
`PersistentCheckpointReadsAppendedLinesAndInvalidatesTheOldRecorderCache`,
`CliIngestsCallingSessionBeforeAnAnySessionFind`, and
`BothConsumersDenyAndReportADatabaseFailureAfterSuccessfulIngestion`.
These supplementary cases were not independently red-run against the base; the red/green claim above is for A.

Final specification review found that B unnecessarily required the token to remain inside the clipped text before
recording the event. D removes that extra recording condition without widening the reader. Its additional case,
`ApprovalStoreFollowupTests.TokenBeyondTheTextCapIsRecordedButCannotGrant`, failed against B's Release binaries
(expected one event, got zero), then passed against D. The complete consumer filter passed 157/157, including all
**41 approval-specific cases**. This focused red/green correction occurred after the one full run and is disclosed here.

## Runs and the full-suite discrepancy

All tests used only `Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj`, Debug, with TRX logging.
Raw evidence is local under ignored `obj/approvals/`; no full solution was built or tested.

| TRX | Passed | Failed | Notes |
|---|---:|---:|---|
| `approvals-base.trx` | 2,469 | 3 | Full suite once at `09f31815`, 11m16s |
| `approvals-red.trx` | 0 | 29 | A, production unchanged |
| `approvals-green.trx` | 2 | 27 | First implementation run; missing valued CLI option and masking-fixture issue |
| `approvals-green2.trx` | 28 | 1 | Remaining failure was the masking fixture |
| `approvals-consumers.trx` | 271 | 0 | Approval, coordinator and budget filters |
| `approvals-capture.trx` | 279 | 0 | Approval, capture/turn capture, K4/K5b and coordinator integration filters |
| `approvals-final-targeted.trx` | 153 | 0 | Consumer/boundary checks |
| `approvals-corrected-fixture-base.trx` | 0 | 1 | Corrected masking fixture against baseline binaries |
| `approvals-verified-targeted.trx` | 154 | 0 | B production code, including UTF-8/newline boundary |
| `approvals-final.trx` | 2,508 | 4 | Full suite once at B, 13m31s |
| `approvals-budget-fixture-recheck.trx` | 2 | 0 | `FullyQualifiedName~BudgetConcurrencyTests`, after the UUID-only correction |
| `approvals-cap-recheck.trx` | 157 | 0 | Final D production code and consumers, including BudgetConcurrencyTests |
| `approvals-cap-red-on-b.trx` | 0 | 1 | Token-after-cap recording case against B binaries |
| `approvals-cap-green.trx` | 1 | 0 | Same case after restoring D binaries |

No skips occurred in these runs. The three failures present in both full suites are:

- `FileMemoryLiveTests.LiveEveryImportedMemoryIsOnTheMemoryPartOnceAndGoesStaleWhenItsFileChanges`
- `StartSplitLiveTests.LiveTheSidePartsPrintSessionStartJsonWithinBudgetAndWriteNothing`
- `StartLiveTests.LiveFrameworksStartIsWithinTwiceItsStepZeroBudget` (median 6.59s base, 7.66s final)

The additional full-run failure is
`BudgetConcurrencyTests.SqlHookLogsBudgetRefusalAndRequiresBudgetTokenNotSpendToken`.
`BudgetBoundaryTests.cs` contains this second class; the earlier `FullyQualifiedName~BudgetBoundaryTests` filter did
not include it. Its synthetic transcript lacked UUID. C adds `uuid = Guid.NewGuid()` and changes no assertion or
production code. Its entire class then passed 2/2. This is a verified fixture correction, not a fresh full-suite pass.

The actual two-file comparison was:

```text
dotnet Kor.Operations.Framework.Cli/bin/Debug/net8.0-windows/kor.dll testdiff obj/approvals/approvals-base.trx obj/approvals/approvals-final.trx

failures in both: 3; only in new: 1; failing in base, passing in new: 0
tests only in new: 40 (0 of them failing); base tests missing from new: 0
VERDICT: NEW FAILURES - 1 failing only in new, 0 base tests missing from new
```

Exit 1. The two runs contain 2,466 and 2,506 distinct names respectively; some existing theory names repeat.
No blame sequence was supplied, so testdiff reports started-but-unfinished cases as not measured. Both test processes
completed and produced their TRX files. The comparison was not rewritten after the focused fixture recheck.

All new live writes used `BrainDb.OpenRolledBack`; per-test disposal checks verify absence. Final read-only queries
returned **0** brain.Event rows with `Actor='kor approval'` and **0** `ian-typed` rows with session `zz-approval-%`.
No approval test row was left in KorStandards.

## Release timing

Built only the Framework CLI and its Framework dependency in Release at base and B; both builds had zero warnings
and errors. `obj/approvals/Measure.ps1` drove the local Release executable with benign Bash `git status --short` hook
input, a roughly 5.6 MB local transcript and explicit local cache. Each phase used one first invocation and 20 subsequent
process invocations per verb, appending an ordinary transcript line each time. No approval or capture event was written.

| Path | Base median | B median | Observed difference | First invocation, base → B |
|---|---:|---:|---:|---:|
| `kor enforce` | 230.65 ms | 325.68 ms | +95.03 ms | 2,341.55 → 2,947.14 ms |
| `kor capture-tool` | 154.98 ms | 243.50 ms | +88.52 ms | 174.19 → 280.74 ms |

These are observed end-to-end differences, including process startup and the live check environment, not isolated
ingestion cost. The benign enforce path does not enter an approval reader, yet also slowed; that is evidence of timing
variation, not proof that all of the capture difference is variation.

To isolate the added scan, B's Release library was invoked in-process in PowerShell against the same local
transcript, with 100 measured samples per mode after warm-up:

- unchanged file: median **0.10695 ms**, maximum 0.5615 ms;
- appended line: median **1.31640 ms**, maximum 7.9863 ms;
- first complete 5.6 MB scan: **91.7794 ms**.

This measures the added no-token ingestion cost. It does not measure a newly typed token's INSERT, a guarded decision's
DB query, a database outage, or every possible transcript/regex. D changes only recording after a token is found;
the measured no-token path is unchanged, but timing was not repeated at D. Raw timings are `obj/approvals/timing/*.json`.

## Rule 11, boundaries and brief corrections

The class addressed is local prompt text being mistaken for shared, typed approval. The harness covers provenance
positives/negatives, stored evidence, UUID idempotence, two ingestion entry points, session/window/quote boundaries,
closed-DB denial, rollback and both consumers. It does not authenticate the human behind a CLI or a SQL login,
exercise a distributed insert race, replace enrollment, or migrate the other applications' readers.

Concrete same-class misses and limits:

- A token reaches the DB only at the producer's next enrolled capture-tool or approval-reader call. A remote run
  cannot see it before that. Existing enrollment code describes capture-tool for Bash/PowerShell PostToolUse and
  PostToolUseFailure; no claim is made that an unwired or unmatched tool hook runs it.
- Any holder of korbrain_app INSERT can forge an `ian-typed` row: the same trust boundary as forging the old files.
- A growing replacement preserving the checkpoint tail, or a forged same-length/same-time cache/file pair, can evade
  the cheap incremental invalidation. Concurrent hooks can duplicate a UUID row; the reader tolerates that.
- Unsupported future attachment provenance, suggestion-accepted text, a missing UUID, or a token beyond retained
  complete text does not grant. Existing credential-masker limitations remain.

Prior art searched: Framework capture/enforcement/budget/tests, `tools/`, `docs/codex/`, and
`../KOR.Drafter/db/tools/`. Existing `BrainStore`, `BrainDb`, `CheckCache`, `SecretGuard`, CLI dispatch/options and
`kor testdiff` were reused. No parallel recorder, schema, or approval policy was introduced.

Read brain.Memory #132772, #133548, #133556 and #147048 and oversight.Commitment #2092. The board's DoneWhen does
name approvals read from brain.Event with typed-by-Ian red/green. The `gate` enum and real rolled-back INSERTs confirm
that the existing kind works; the Brain login returned NULL for the constraint definition, so no claim rests on
unavailable DDL text. `TurnCapture.PromptOrigin` indeed does not itself establish CLI provenance.

Other corrections to the brief: starting HEAD included the brief commit; recorder-dependent answers necessarily
change as described above; the sample guard is present here as `tools/claude_run_sample_guard.py`, not at the stated
Framework tools path, and its `ian_typed(transcript)` reads the supplied transcript rather than globbing every session.
The Drafter functions and HandoffGate still read local transcripts and remain follow-up work. This job does not claim
to complete all of board row 2092 or demonstrate deployment on KOR-302N.

Process scorecard: one session, no delegated agents; two full Framework runs total, twelve targeted runs including the
fixture-only recheck and corrected-fixture red check; two Release builds; no product run, push or install. Token/dollar
accounting is unavailable. Checks found the CLI-option omission, fixture-mask mismatch and missed UUID fixture; none
was reported by Ian first. Specification review caught the over-restrictive token-after-cap recording condition.
The budget fixture was missed because a filename was mistaken for its contained class set.
The practical review lesson is to enumerate every test class in touched files before constructing class filters.

## Round 2 — cold capture cost and token-free appends

Implemented in **`897c7d95`**, on `approvals-from-db`. Starting HEAD was `d30834ba`, the supplied Round 2 brief
on top of `a857f977`; its product code was unchanged. The benchmark base is `3f935f77`. A source comparison
confirmed that its Framework and CLI product code matches `09f31815`. No branch reset was needed.

Goal: remove the cold-process capture regression without changing approval decisions. Done-when: measure the
individual costs, meet the requested 30-pair capture medians, preserve ingestion/reader cases, run the named
class filters before and after, and commit this evidence last. Scope/budget: these Framework projects only;
Debug filtered tests, isolated Release benchmark publishes, no full suite, push or installation. No numerical
effort budget was supplied. Prior art searched: Framework capture/enforcement/tests, `tools/`, `docs/codex/`,
and the existing local approval measurement artifacts. `obj/approvals/Measure.ps1` supplied the process-launch
pattern; the existing cache, writer, reader and `testdiff` were reused.

### Where the time went

The regression reproduced before edits: unchanged capture added **36.83 ms** and ordinary growth **45.68 ms**.
The brief's precise +44 ms unchanged result is machine/run dependent; the cold overhead itself was real.
An instrumented, separately published copy collected timestamp boundaries and printed them after measurement.
Each entry below is a median across 30 fresh processes, in milliseconds; medians of individual intervals do not
necessarily sum to the median total. Repeated cache-read intervals on the grown path are summed per invocation.

| Before: measured interval | Unchanged | Grown |
|---|---:|---:|
| Ingest entry, including cold call/JIT/static overhead | 1.31 | 1.41 |
| Session validation and file-exists check | 3.23 | 3.51 |
| Role cache file reads | 0.42 | 0.54 |
| `RoleSnapshot` deserialization | **26.29** | **27.56** |
| File metadata and checkpoint-reuse decision | 2.83 | 2.56 |
| Appended JSON scan | — | 0.73 |
| New checkpoint fingerprint | — | 2.74 |
| Save after reloading the role cache | — | 5.24 |
| **Whole Ingest call** | **35.04** | **45.09** |

The dominant unchanged cost was reflection-based deserialization of the whole role/check object graph, before
the unchanged-file return. A finer metadata probe measured about **2.75 ms** in `FileInfo.LastWriteTimeUtc`,
versus 0.01 ms for construction and 0.09 ms for Length. The Windows .NET 8 implementation converts through local
time before returning UTC: see [FileSystemInfo.Windows.cs](https://raw.githubusercontent.com/dotnet/runtime/v8.0.0/src/libraries/System.Private.CoreLib/src/System/IO/FileSystemInfo.Windows.cs)
and [FILE_TIME](https://raw.githubusercontent.com/dotnet/runtime/v8.0.0/src/libraries/Common/src/Interop/Windows/Kernel32/Interop.FILE_TIME.cs).
The cold classifier after ingestion also cost about 3.3–3.5 ms even for Read hooks whose Command is null.

Final instrumented Ingest medians are **2.10 ms unchanged / 7.45 ms grown**. Their main intervals are:
cache read/parse 0.71 / 0.72 ms; validation/file-exists 0.31 / 0.28 ms; metadata/reuse 0.36 / 0.34 ms;
grown tail-method entry/open/old-hash 1.20 ms, byte inspection 0.95 ms, new hash 0.01 ms, save 2.89 ms.
The final no-command capture dispatch costs 0.08 / 0.14 ms. These are diagnostics, not the end-to-end acceptance
numbers: the final process delta also benefits from avoiding the classifier's pre-existing unnecessary work.

### Implementation and preserved boundaries

- `CheckCache.Approval.cs` reads only the Scan from the same per-session role-cache JSON. Its narrow writer
  preserves role, approval-log and unknown properties, clears Checks as the existing writer does, and replaces
  the same file through a temporary file. No cached approval decision or second cache was introduced.
- Unchanged transcripts return after metadata comparison. Grown transcripts validate the preceding 256-byte
  SHA256 checkpoint, then search appended bytes with span `IndexOf` and a 12-byte overlap between 4096-byte
  chunks. Token-free blocks do no transcript JSON parsing and open no SQL connection. They still count
  LF/CRLF/CR physical lines and save Length, Line, LastWriteUtc and TailHash. The unfinished final line,
  including partial UTF-8, remains available to the next scan.
- A candidate token calls the original typed-prompt parsing/masking/UUID/SQL path. `Find` still ingests before
  querying; the capture-tool call site still ingests before the no-command return. Caller-owned transactions
  retain offsets only within that transaction's `BrainDb`; persistent checkpoints follow successful owned
  writes. Lane/peer exclusions, quote/fence handling, UUID deduplication and DB-error denial are unchanged.
- Session validation now implements the identical ASCII/length predicate directly. Windows file metadata is
  converted directly to UTC, with the original FileInfo fallback. The checkpoint is still the identical SHA256
  hex digest: Windows 10+ uses documented [BCryptHash](https://learn.microsoft.com/en-us/windows/win32/api/bcrypt/nf-bcrypt-bcrypthash)
  with its [SHA256 pseudo-handle](https://learn.microsoft.com/en-us/windows/win32/seccng/cng-algorithm-pseudo-handles),
  falling back to managed SHA256. No transcript text is persisted in the fingerprint; no unsafe build flag was added.
- `ClaudeCapture.Tool` returns immediately for the same null/whitespace Command that Classify already rejects.
  A separate command handler keeps classifier initialization and command-handler JIT off Read hooks. Ingestion
  remains ahead of this return, demonstrated by an actual capture-tool case that inspects the row before any Find.

**Encoding assumption:** the transcript writes `IAN-APPROVED-` literally, never with those characters encoded
as `\uXXXX`. The byte pre-check would miss an escaped prefix; this is stated in the code and test boundary comment.

### Like-for-like process measurements

Both sides were published only from `Kor.Operations.Framework.Cli.csproj`, with
`-c Release -r win-x64 --self-contained false`. Each sample launched a fresh executable with the same benign
Read hook payload and flags. A local immutable **8,723,543-byte** real transcript was copied per binary. The
synthetic session differs from every real prompt's session, preventing benchmark approval writes. Grown cases
append one ordinary assistant JSON line per call. There is one priming scan and three unmeasured launches per
mode, then **30 measured runs per binary**, alternating base/candidate order. All samples are retained; no
outliers were discarded. Median is the mean of sorted samples 15/16; p90 is sample 27.

| Batch / path | Base median / p90 | Candidate median / p90 | Median delta |
|---|---:|---:|---:|
| Before: unchanged capture | 142.82 / 149.55 | 179.65 / 186.56 | +36.83 |
| Before: grown capture | 148.59 / 154.68 | 194.27 / 213.15 | +45.68 |
| Before: benign enforce | 144.81 / 154.18 | 141.83 / 150.47 | −2.98 |
| Final, three-mode batch: unchanged capture | 176.50 / 262.10 | 166.49 / 289.41 | −10.01 |
| Final, three-mode batch: grown capture | 143.85 / 174.02 | 145.93 / 195.59 | **+2.08** |
| Final, three-mode batch: benign enforce | 159.00 / 183.88 | 165.78 / 253.35 | +6.78 |
| Final, unchanged-only confirmation | 232.52 / 279.69 | 231.02 / 290.96 | **−1.49** |
| Final, enforce-only confirmation | 138.97 / 158.94 | 139.13 / 182.29 | **+0.16** |

Times are milliseconds. Both capture cases meet the requested 5 ms median margin in the final measurements;
the separate confirmations use new 30-pair batches, not subsets of the three-mode batch. The benign enforce
control confirms negligible added median cost in its repeat. Host contention is substantial: earlier batches
had p90s above a second, and an earlier implementation still showed +6.06 ms on growth. Those results were
retained rather than replaced with a claim of uniform speedup. The p90s above do **not** establish a tail-latency
improvement. These measurements do not bound arbitrary append sizes, first full scans, token INSERTs, guarded
enforce queries, DB outages or concurrent writers.

Raw evidence is under ignored `obj/approvals/round2/`: `Measure-Round2.ps1`, `before-samples.json`,
`handler-split-samples.json`, `after-unchanged-samples.json`, `after-enforce-samples.json`,
`profile-before-samples.json`, `profile-fileinfo-samples.json`, `profile-classifier-before-samples.json`, and
`profile-unchanged-grown-samples.json`; intermediate batches remain alongside them. Instrumentation was confined
to the separate profile source/binary. The final published library contains the new handler/native methods and
diagnostic literal, and contains no ColdProbe. Benchmark output/exit checks passed and its hook-error-log match
count was zero; checking that log matters because `--hook` can otherwise hide a capture exception.

### Filtered verification and exceptions

All tests were Debug, only `Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj`. The requested
class filter was:

```text
FullyQualifiedName~Tests.ApprovalStore|FullyQualifiedName~Tests.Budget|FullyQualifiedName~Tests.CoordinatorRole
```

The combined final check appended `|FullyQualifiedName~Tests.CaptureTests`. The final handler-only refactor was
then checked with `FullyQualifiedName~Tests.ApprovalStore|FullyQualifiedName~Tests.CaptureTests`.

| Local TRX under `obj/approvals/` | Passed / failed | Scope |
|---|---:|---|
| `round2-before-classes.trx` | 470 / 0 | Requested classes, before changes |
| `round2-capture-before.trx` | 141 / 0 | CaptureTests before changing capture dispatch |
| `round2-final.trx` | 624 / 0 | Requested classes + CaptureTests + 13 new cases |
| `round2-final-capture.trx` | 195 / 0 | ApprovalStore + CaptureTests after the final handler split |

`kor testdiff` reports **NO NEW FAILURES** and zero baseline tests missing for both before-classes → final and
capture-before → final-capture. The first comparison adds 154 names: 141 separately baseline-tested capture
cases and 13 new cases. The second adds the 54 approval cases. No full suite was run in Round 2.

New cases cover appended-only work and zero SQL/transcript parsing, a closed-DB token-free append, recording
before the Read hook's early return, Find across split token chunks with LF/CRLF/CR and matching full-scan line
numbers, partial-token completion/late newline, role/log preservation, exact ASCII session validation, legacy
SHA256 checkpoint reuse, native/managed hash parity, UTC file-stamp parity and escaped/unknown cache properties.
The work counter excludes the explicitly bounded fingerprint reads. These supplementary cases were not red-run
against unmodified base; the before/after baseline claim is for the existing classes. Test disposal verified zero
approval rows for each synthetic session after rollback.

Intermediate failures are preserved and disclosed:

- The initial broad name filter also selected unrelated Start test methods: `round2-before.trx` was 484 passed /
  2 failed **before edits**. These were StartSplitLiveTests' expected `LEGACY MEMORY (` text and StartLiveTests'
  6.72-second budget assertion. The corrected class filter above excludes them.
- `round2-verified.trx` was 478 passed / 4 failed. Two were explicit SQL execution timeouts. The attachment-positive
  CLI case returned 1 in the same interval; its assertion alone does not prove the cause. The UUID case compared
  `2026-12-02T04:43:15.5621590+00:00` with `2026-12-02T04:43:15.562159+00:00`: the same instant with different trailing
  zero formatting. No existing assertion or date serialization was changed; all four passed in later checks.
- A new test's xUnit analyzer rejected `Where` before `Assert.Single`; it was corrected to the predicate overload
  before the passing runs. No warning suppression or compiler-setting workaround was added.

The remaining trust, concurrent-insert and producer-hook timing limits in Round 1 still apply. A growing
replacement that preserves the bounded fingerprint, an escaped token prefix, or a token awaiting its producer's
next hook can escape these checks. The benign performance harness does not exercise guarded commands; the
focused consumer tests supply the functional evidence for their DB decisions.

Process scorecard: one session, no delegated agents, **zero full-suite runs**, nine completed filtered runs
(including the overly broad initial filter and intermediate failure run), plus one rejected test compilation.
Multiple Release/profile and 30-pair timing iterations were needed; raw evidence is retained. Checks found the
serializer cost, validation/UTC/crypto initialization, unnecessary classifier work and the test analyzer issue;
no new fault was reported by Ian during this round. Token/dollar accounting is unavailable. Review lesson:
measure fresh-process paths through their caller, since warmed ingestion microbenchmarks hid both reflection
startup and work immediately after ingestion. Code and this response use plain `git commit`; no hooks were
bypassed, no push or install was performed.
