# CODEX-BOARD-ADD response — 30 November 2026

Implemented `kor board add`, preserving the Python plan-review gate, and normalized `oq.py` input/output file paths for sqlcmd. Work is on `board-add` in the requested worktree. No push, installation, settings/hook changes, or full-suite run. Application writes were exclusively inside `BrainDb.OpenRolledBack(Login.Board)`; ordinary commit hooks remained enabled.

## Commits

| Step | Commit | Content |
| --- | --- | --- |
| A | `3eb52774` | Cases first; 45 failed / 3 passed / 48 total against unchanged production code. |
| B | `45f8729c` | Implementation and three additional edge cases; final 51 passed. |
| C | This response commit, `docs(board): record red-green proof and board add hand-back` | Evidence and operating flow. |

The branch already contained the two brief commits after `07c8c6cf`; they were retained.

## Existing code and schema checked

Searched Framework CLI/Start/Budget, `tools/SqlQuery`, `tools/verify_built_strings.py`, `docs/codex`, and KOR.Drafter's `db/tools` and migrations. Extended the existing CLI dispatch and reused `BrainDb`, `Git.ModuleOf`, and `PyText` for the output summary. `Program.Start.cs` reads `BoardState` using `Login.Board`; `BudgetStore` uses the same Board unit of work. `KorStandardsConnection` resolves that login through `KOR_ENGINEERINGTOOLS_STANDARDSDB`. No credentials were printed.

Read the actual Python guard's `text_sha`, `store_dir`, `stored_verdict`, and `VERDICT`, plus this machine's Python `tempfile` implementation. Read migrations 137 and 163 and queried live `sys.columns` using the Board login:

| Field | Live SQL type/length |
| --- | --- |
| Owner | nvarchar(60), required |
| What, DoneWhen | nvarchar(max), required |
| Budget | nvarchar(400); required for a new row by CK_Commitment_Budget |
| State | nvarchar(10), required |
| BlockedOn | nvarchar(400) |
| Evidence | nvarchar(max) |
| RecordedBy | nvarchar(100), required |
| RecordedAtUtc | datetimeoffset, required, database default |
| DueLocal / DueUtc / UpdatedAtUtc / ClosedAtUtc | nvarchar(40) / datetimeoffset / datetimeoffset / datetimeoffset, nullable |

The Board login can see the constraint names, but their definitions are hidden in `sys.check_constraints`; the definitions were read in the migrations. Missing Budget and blocked-without-BlockedOn are rejected before writing.

## Red, then green

Only these three classes were run, in Debug:

```bash
dotnet test Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj \
  -c Debug \
  --filter 'FullyQualifiedName~BoardAddTests|FullyQualifiedName~BoardReviewCompatibilityTests|FullyQualifiedName~OqPathTests' \
  --logger 'trx;LogFileName=board-add-green.trx' \
  --results-directory obj/board-add-proof -nologo
```

No build/test output was piped. PowerShell runs redirected output to logs and explicitly preserved `$LASTEXITCODE`.

Commit A's run: **45 failed, 3 passed, 0 skipped, 48 total**. After adding the two Unicode verdict variants and final-value-newline case, the final tests were also replayed against production sources from **`07c8c6cf`**: **48 failed, 3 passed, 0 skipped, 51 total**. That replay temporarily restored the base Program/oq sources and emptied the four new production files; a `finally` restored the implementation byte-for-byte before the final build.

Final run: **51 passed, 0 failed, 0 skipped**, test duration **8 seconds**: BoardAddTests 25, BoardReviewCompatibilityTests 19, OqPathTests 7.

| Case / method | Base result | Final result |
| --- | --- | --- |
| FlagsWithGoInsertOnceAndReadBackEveryField | 1 failed | 1 passed |
| FileMultilineWhatHashesOriginalTextIncludingUnknownWordColon | 1 failed | 1 passed |
| NoReviewExportsCanonicalFlagsThenFileRoundTripsWithSameSha | 1 failed | 1 passed |
| NonGoRefusesAndNamesReviewFile: CHANGE, GO then CHANGE, prose GO | 3 failed | 3 passed |
| MissingRequiredFieldNamesItAndWritesNothing: Owner/What/DoneWhen/Budget | 4 failed | 4 passed |
| ColumnLimitRefusesBeforeReviewOrSizedParameterTruncation | 4 failed | 4 passed |
| BlockedRequiresBlockedOn: absent/present | 2 failed | 2 passed |
| AmbiguousOrBomInputRefuses: duplicate, reserved continuation, BOM | 3 failed | 3 passed |
| FlagValueStartingKnownKeyCannotChangeFieldsOnFileReplay | 1 failed | 1 passed |
| ReviewedFileCannotBeOverriddenByUnreviewedFlags | 1 failed | 1 passed |
| ClosedBoardConnectionReturnsOneEvenWithHookAndLeavesNoRow | 1 failed | 1 passed |
| DefaultStateAndRecordedByAreFrozenInExportedFlags | 1 failed | 1 passed |
| ExactColumnLimitsAndTrailingValueNewlineSurviveFileRoundTrip | 1 failed | 1 passed |
| HelpIsSpecificToBoardAdd | 1 failed | 1 passed |
| TextShaEqualsPython: five texts below | 5 failed | 5 passed |
| EntirePythonWhitespaceSetEqualsPort | 1 failed | 1 passed |
| DefaultStoreEqualsPythonOnThisMachine | 1 failed | 1 passed |
| TempCandidatesUsePythonPriorityAndSkipUnusableFolders | 3 failed | 3 passed |
| LastStandaloneVerdictMatchesPythonIncludingBom | 9 failed | 9 passed |
| DryRunShowsConvertedInputAndOutputWithoutConnecting | 1 failed | 1 passed |
| SqlcmdReceivesNormalizedFileArgumentsOnly | 3 failed / 3 passed | 6 passed |

The three already-passing controls are an existing backslash path, a simple relative filename, and query text containing a forward-slash path. They are regression controls, not red gates.

Local evidence remains in `obj/board-add-proof/board-add-red.trx`, `board-add-base-final.trx`, and `board-add-green.trx`; the corresponding logs are under `obj`. Invalid-input tests require a board-specific diagnostic, so generic pre-feature CLI usage cannot falsely pass them. Every successful database case reads the row by the printed Id and checks all eight supplied fields, the timestamp, and the nullable unsupplied columns before rollback.

## Python compatibility and built artifact

Each hash below was calculated independently by the installed Python guard and compared with C#:

| Text (escapes shown literally) | Matching SHA-256 |
| --- | --- |
| `one\ttwo\tthree` | `6899ee404683a14e8c2a03149860df25d67d34d9cd4dae7350cbe91e4b3976be` |
| ` one\r\ntwo\nthree\r ` | `6899ee404683a14e8c2a03149860df25d67d34d9cd4dae7350cbe91e4b3976be` |
| `café\u00a0東京\u2003😀` | `4c0a9e0657a22d7ab67bf4956a2399d6a9c2eecad3f1ff027f02b6c8cdc47f67` |
| `one\u001ftwo\u001cthree\u001dend\u001e` | `841b12fbfd9b18e23300ee4d17ec6331fbde45c10f62d179627d0a4776e07a97` |
| `Owner: Framework\nWhat: Test flags\nDoneWhen: Read back\nBudget: one test\nState: open\nRecordedBy: test session 12345678` | `fc4fea3889fdf54757ed8e5cda6a7abc46ab4b8d804d7b47fe42cc7d60cba8c6` |

The round-trip integration case also compares C# and Python for text actually generated from flags. Python and C# both selected **`C:\Users\ilalonde\AppData\Local\Temp\claude-plan-reviews`** with `PLAN_REVIEW_DIR` unset. Separate cases establish TMPDIR, TEMP, TMP priority and skipping nonexistent candidates.

The verdict regex preserves last-match behavior, bold/period/dash forms and BOM behavior. Python also case-folds dotted/dotless I in `VERDICT`; the C# pattern explicitly includes those variants, with differential cases for both.

Ran:

```bash
python -I tools/verify_built_strings.py \
  Kor.Operations.Framework.Cli/bin/Debug/net8.0-windows/kor.dll \
  -s 'kor board add --owner O --what W --done-when D --budget B'
```

Result: **FOUND**, in the **276,992-byte** DLL, using UTF-16LE byte matching. The built DLL's `board add --help` also printed the new usage and exit-code meanings.

Ran `oq.py --dry-run-argv -i C:/x/y.sql -o C:/x/y.txt` using a fake connection environment; it did not connect:

```text
argv: ['sqlcmd', '-S', 'test', '-d', 'test', '-U', 'test', '-b', '-W', '-s', '|', '-w', '400', '-l', '15', '-t', '120', '-i', 'C:\\x\\y.sql', '-o', 'C:\\x\\y.txt']
password passed in child env var: SQLCMDPASSWORD
password in argv: False
```

## Three-call flow, with actual rolled-back output

These are the exact bash arguments for the final round-trip case. The local built DLL is used because this task does not install kor. A deployed version uses `kor board add` in its place. The first call writes the canonical file and exits 3; review it, then add from that file:

```bash
dotnet 'C:/VIsual Studio Projects/Operations-board-add/Kor.Operations.Framework.Cli/bin/Debug/net8.0-windows/kor.dll' board add \
  --owner 'Framework test' \
  --what $'board-add-test-9cbf96f79e1e4371a443a7e730babc0d\nDetails: round trip' \
  --done-when 'read back equal; rolled back' \
  --budget 'one rolled-back test; local files and Board login' \
  --state open --blocked-on 'test dependency' \
  --evidence 'test evidence' --recorded-by 'board-add test'

python -I 'C:/VIsual Studio Projects/Framework/tools/plan_review_guard.py' review \
  'C:/Users/ilalonde/AppData/Local/Temp/kor-board-add-f6f5c48516d3.txt'

dotnet 'C:/VIsual Studio Projects/Operations-board-add/Kor.Operations.Framework.Cli/bin/Debug/net8.0-windows/kor.dll' board add \
  --file 'C:/Users/ilalonde/AppData/Local/Temp/kor-board-add-f6f5c48516d3.txt'
```

For long text, call 1 can instead be `cat > file <<'EOF'` with the Key: value blocks; calls 2 and 3 use that file.

**Proof boundary:** the automated run called the same CLI dispatcher with a supplied rolled-back Board transaction. It supplied a synthetic `VERDICT: GO` in its isolated `PLAN_REVIEW_DIR` between calls; it did not invoke a paid reviewer. The second command above is the actual guard's review command for normal use. A normal CLI invocation commits after successful read-back; the tests never do. The temporary test file and review directory were cleaned up after the case.

Actual captured output from the final test:

```text
Unreviewed flags (exit 3):
kor board add: no GO review; review file: C:\VIsual Studio Projects\Operations-board-add\obj\board-add\fd21305ba56c4737904c269d4e9733cf\reviews\f6f5c48516d39fb7d00a65dd12576b31d6a3ebcce660c141cd9d8e44026d03b0.txt
python -I "C:/VIsual Studio Projects/Framework/tools/plan_review_guard.py" review "C:\Users\ilalonde\AppData\Local\Temp\kor-board-add-f6f5c48516d3.txt"
kor board add --file "C:\Users\ilalonde\AppData\Local\Temp\kor-board-add-f6f5c48516d3.txt"

Reviewed file (exit 0, transaction rolled back):
board row 8636 added (Owner: Framework test) [open] board-add-test-9cbf96f79e1e4371a443a7e730babc0d Details: round trip
```

## Covers / does not cover

Covers validation, reserved file keys and duplicate line numbers, BOM refusal, file/flags round trips, exact-text review under Python's whitespace rules, last-verdict semantics, column limits without sized-parameter truncation, one parameterized INSERT followed by read-back, and the Board-login transaction. A savepoint removes an insert if its read-back fails; owned transactions commit only after read-back. `--hook` cannot turn a board error into success. No-GO/CHANGE returns 3, invalid input 2, database/I/O failure 1, successful add 0.

In files, a known `Key:` at column 1 is a field header; unknown `Word:` lines continue the current value. Repeated headers, indented reserved labels in continuation lines, and reserved labels on continuation lines supplied through flags are refused. File text itself is hashed; field flags cannot override it. Flag-generated text includes default State and RecordedBy so its exported attribution survives a later session. Absent session ID uses `unknown`.

Does not judge whether a row is good; the reviewer does. Does not cover rows written through raw SQL, authenticate the author of an existing review file, or prove the quality of an actual reviewer invocation. An incorrect/forged GO is a same-class miss, stated in the verb header. Production commit and server-loss-at-commit were not exercised: the required proof uses rolled-back transactions.

Process scorecard: one Codex session, six focused test invocations including the initial harness correction and final base replay, zero full-suite runs, zero paid reviewer calls, zero user decisions needed. Checks/review caught the isolated Python stdin encoding issue, the opaque closed-transaction error, Python's Unicode verdict folding, and the trailing-newline round trip. No token/dollar telemetry was available. Final source review focused on review/input equivalence, transaction ownership, and parser boundaries.

`git diff --stat 07c8c6cf..HEAD` before response C showed 10 files, 925 insertions, 2 deletions, including the pre-existing brief. The same command is run again after C so the hand-back includes the response itself.
