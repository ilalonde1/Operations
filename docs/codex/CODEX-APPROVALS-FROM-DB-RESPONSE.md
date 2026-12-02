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
