# Board wait live test repair response

Completed on `board-wait-live-fix` in `C:\VIsual Studio Projects\Operations-bwlive`.
Starting HEAD was `78f747c9`, whose only change from `origin/develop` / `98513e35`
was the supplied brief. The baseline below therefore uses exactly `98513e35`'s
product and test code. No product code changed, and no product fault was found.

Searched `BoardWaitTests.cs`, `BrainDb.cs`, `Start/BoardState.cs`, `tools/SqlQuery/oq.py`,
and the existing board response files under `docs/codex`. Reused
`NamedRowsAreReadOnTheExistingTransactionWithoutTheirOwnerOrWhat`'s transaction and
INSERT pattern, the existing loaders/renderer, and the existing SQL query helper.
The database read confirmed row 2471 is `done`, with `ClosedAtUtc` equal to
`2026-12-01 05:21:08.8747685 +00:00`; its `BlockedOn` still contains
`CODEX-PROOF-TO-CLOSE`. It is no longer an open board fixture.

| Commit | Change |
| --- | --- |
| A: `07174a19` | Add `AProseBlockedRowIsListedAsWaitAsProseOnTheLiveRead`; keep the old test. |
| B: `1d610eeb` | Delete `FrameworkRow2471IsProseOnTheLiveRead`. |
| C: this response-only commit, `docs: record board wait live fixture repair evidence` | Record results and the requested same-class search. |

Commits use plain `git commit`, without amendments or hook bypasses. Nothing was
pushed or installed. Source edits are limited to `BoardWaitTests.cs` and this file.

The new fixture uses the Board login and `BrainDb.OpenRolledBack`, a GUID-based
`wait-test-` tag, `What = $"[{tag}] work"`, a unique `wait-owner-` owner, state
`blocked`, `ClosedAtUtc = NULL`, and plain prose in `BlockedOn`. Both
`BoardState.LoadTagged(db, tag)` and `BoardState.Load(db, new[] { owner }, true)`
see that uncommitted row on the same transaction. Each must load exactly the
fixture, show `UNBLOCKED (0):` and `WAIT AS PROSE (1):`, and place the fixture's ID
and prose between the WAIT AS PROSE heading and `open row(s).`.

Exactly three test invocations ran, all Debug and all using the requested filter:

```powershell
dotnet test Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj -c Debug -nologo --filter "FullyQualifiedName~BoardWait" --logger "trx;LogFileName=board-wait-live-base.trx"
dotnet test Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj -c Debug -nologo --filter "FullyQualifiedName~BoardWait" --logger "trx;LogFileName=board-wait-live-A.trx"
dotnet test Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj -c Debug -nologo --filter "FullyQualifiedName~BoardWait" --logger "trx;LogFileName=board-wait-live-B.trx"
```

| Tested state | Passed | Failed | Skipped | Total | Exit | Evidence |
| --- | ---: | ---: | ---: | ---: | ---: | --- |
| Base product/tests (`98513e35`, at brief-only HEAD `78f747c9`) | 28 | 1 | 0 | 29 | 1 | Old pinned test fails `Assert.Contains(s.Rows, ...)`. |
| A | 29 | 1 | 0 | 30 | 1 | New fixture test passes; only the old pinned test fails. |
| B | 29 | 0 | 0 | 29 | 0 | Every selected test passes. |

A's new test is green on the base product code; this is a test repair, not a
product fix requiring a red new test. TRX result names and counters were read
back from `Kor.Operations.Framework.Tests/TestResults/`; these files are ignored.
The commands were not piped. The full test suite was not run.

Rows left: **0** matching `RecordedBy = N'BoardWaitLiveTests'` in
`KorStandards.oversight.Commitment`, checked after the baseline, A, and B from
separate read connections using the Board connection variable and `oq.py`:

```sql
SELECT COUNT(*) AS BoardWaitFixtureRows
FROM oversight.Commitment
WHERE RecordedBy = N'BoardWaitLiveTests';
```

The original neighboring fixture and the new fixture share this marker. Their
writes were confined to rolled-back units. No connection string or password was
printed or saved. `git diff --check` passed, and comparing both product source
directories against `98513e35` returned no differences.

Covers: live Board-login SQL loading and rendering of a controlled prose-only
blocked row through both tag and owner filtering, caller-transaction visibility,
and absence of an unblocked row in those isolated results.

Does not cover: `BrainDb.Read`'s snapshot/fallback/retry wrapper, Framework-specific
owed/guard sections, actual helper-owned fixtures, compact rendering, or other
live tests' data dependencies. The wider suite remains the worker's check.

One same-class miss: closing or editing live board row 1647 can invalidate
`BrainRecallTests.TrapC_TheJobFixListBringsRow1647ToThe31218Brief` while this repaired
BoardWait test stays green. The recall tests' as-of filter reads today's versions
of older rows; it does not freeze their content. These tests were inspected, not
run or changed.

The requested literal scan was run over `Kor.Operations.Framework.Tests` before
and after the repair:

```powershell
rg -n 'Id\s*==\s*\d{3,}|"row \d{3,} "' Kor.Operations.Framework.Tests
```

At base it had four hits: `BoardWaitTests.cs:92`, `BoardWaitTests.cs:326`,
`BoardWaitTests.cs:331`, and `StartSplitTests.cs:302`. Lines 326 and 331 were the
removed live row-2471 dependency. Both remaining hits are listed below.

An expanded scan also checked board references and record IDs embedded in assertions:

```powershell
rg -n 'Assert\..*(Doc\.Ref == "(?:board row |#)[0-9]{3,}"|d\.Ref == "board row [0-9]{3,}"|"board row [0-9]{3,} \[")|Assert\..*record #[0-9]{3,}' Kor.Operations.Framework.Tests
```

This returned 13 hits. All 15 final hits from the two scans are listed here;
paths are relative to `Kor.Operations.Framework.Tests/` and line numbers are at B.
Ten hits depend on existing live IDs; five are controlled in-memory inputs.

| File:line | Reference | Classification |
| --- | --- | --- |
| `BoardWaitTests.cs:92` | row 1000 | In-memory `Row` fixture; no live read. |
| `StartSplitTests.cs:302` | ID 91002 | In-memory `IndexSide()` fixture. |
| `BrainRecallTests.cs:87` | record 129845 | Live as-of ranking assertion. |
| `BrainRecallTests.cs:97` | record 129933 | Live as-of ranking assertion. |
| `BrainRecallTests.cs:108` | board row 1647 | Live negative ranking assertion; removal can make absence vacuously pass. |
| `BrainRecallTests.cs:127` | board row 1647 | Live standing-ask assertion. |
| `BrainRecallTests.cs:128` | board row 1647 | Render assertion over the same live standing-ask result. |
| `BrainRecallTests.cs:229` | board row 1647 | Live as-of ranking assertion. |
| `BrainRecallTests.cs:231` | record 131897 | Current live ranking assertion. |
| `BrainRecallTests.cs:293` | record 131821 | Literal input to the pure `PushBack.SeenClaim` parser. |
| `RepeatGateNarrowTests.cs:52` | record 129845 | Live `repeat --as-of` output assertion. |
| `RepeatGateTests.cs:68` | record 129845 | Live recall dependency; only refusal-log writes roll back. |
| `RepeatGateTests.cs:105` | record 132096 | Live recall dependency; only refusal-log writes roll back. |
| `StartSplitTests.cs:266` | records 91008 / 91001 | In-memory `IndexSide()` fixtures. |
| `WholeGateTests.cs:91` | record 135770 | Literal input to the pure `WholeGate.Readings` parser. |

These are the complete hits for the stated searches, not a claim that regexes
detect every possible dependency on mutable live data. No other test was fixed.
