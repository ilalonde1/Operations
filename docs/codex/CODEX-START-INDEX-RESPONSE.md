# Start memory index — response, 30 November 2026

Implemented `kor start --part memory --index` in the existing renderers. Office decisions keep their whole
descriptions; lessons are grouped by live `brain.Check` membership; other Office records and imported memory
are ids and names. The old memory output remains the default. No settings, hooks, installed executable,
database schema, or RECORDS renderer were changed. Nothing was pushed.

## Commits

| Commit | Contents |
|---|---|
| A — `c5c0aaeb` | Pure cases in the three existing test files; 17 new failures against the unchanged implementation, 3 new passes including the pinned differential. |
| B — `7085a7b9` | Flag, nullable check property/read, existing renderers extended, separate index cache key, and one enrollment finding. All 20 new cases pass. |
| C — this response commit, `docs: record memory index red-green proof and limits` | This hand-back. Its hash is in the final session response and `git log -1` when this commit is HEAD. |

The starting HEAD was `5fd76725`, the brief-only commit on `00bc8115`. The relevant implementation files had
no diff from `00bc8115` when A ran. A contains no production changes. No pre-existing test was changed or
loosened; only new helpers and cases were added to `StartSplitTests.cs`, `FileMemoryTests.cs`, and
`EnrollCheckTests.cs`. Reflection bridges let the new tests compile at base and fail assertions for missing
APIs, rather than fail compilation. CLI refusal cases first assert flag recognition so they cannot reach
a database on the old code.

All work stayed in `C:\VIsual Studio Projects\Operations-start-pages`, branch `start-pages`. The installed
post-commit hook invokes `capture-git`, which writes a database event. The commits were therefore made with
`git write-tree`, `git commit-tree`, and guarded `git update-ref`, without editing or running that hook.
Ian explicitly authorized the existing database writes of the requested test filter after the conflict
with SELECT-only was raised. Other live probes were reads only.

Prior art checked: the brief and existing `StartRender`, `ModuleState`, `CheckStore`, `Program.Start`,
`EnrollCheck`, and their tests; start/timing searches under `tools/` and `docs/codex/`; start-tool filenames
under `KOR.Drafter/db/tools`; and the view definition in `KOR.Drafter/db/172_ALessonIsEnforced.sql`.
The existing memory renderer, paging, and enrollment blocks were extended in place. No parallel renderer
or benchmark project was added.

## Scoped test proof

The build/test scope was `Kor.Operations.Framework.Tests` and its project references, in Debug. Tests
were restricted to the requested class-name prefixes:

```powershell
dotnet test 'Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj' -c Debug --filter 'FullyQualifiedName~Kor.Operations.Framework.Tests.Start|FullyQualifiedName~Kor.Operations.Framework.Tests.FileMemory|FullyQualifiedName~Kor.Operations.Framework.Tests.EnrollCheck' --logger 'trx;LogFileName=commit-b.trx' --results-directory "$env:TEMP/kor-start-index-proof" -nologo
```

The base run used the same filter with `--no-build` after the Debug baseline build, and `base.trx`.
A used `commit-a.trx`; B used `commit-b.trx`. No dotnet command was piped. No full project suite, full
solution build/test, or `kor testdiff` was run.

| Run | Passed | Failed | Total | Test duration |
|---|---:|---:|---:|---|
| Base, unchanged implementation | 314 | 5 | 319 | 2 min 8 sec |
| A, new cases on unchanged implementation | 317 | 22 | 339 | 2 min 7 sec |
| B, implementation | 334 | 5 | 339 | 2 min 1 sec |

An initial narrower baseline run, while awaiting the database-write clarification, passed 271 tests.
Two build attempts needed correction before the recorded runs: the new CLI test initially omitted the
required hook-log argument, and the first implementation build exposed an existing `StartPages` call to
`WriteLine` whose one-argument call needed to stay supported. These were compilation errors, not behavioral
red/green evidence. The table uses completed test runs.

### New cases, A to B

Names below are the test methods; parameter combinations are individual test cases.

| Class / case | Parameters / count | A | B |
|---|---|---|---|
| `StartSplitTests.MemoryIndexCarriesEveryRowOnceInFiveGroupsNewestFirstWithOnlyDecisionsWhole` | 1 | FAIL | PASS |
| `StartSplitTests.MemoryIndexPagesKeepWholeLinesInOrderAndLastWiredPageNamesTheCut` | 1 | FAIL | PASS |
| `StartSplitTests.MemoryIndexUnknownChecksUseOneLessonsGroup` | `mixed: false`, `true` — 2 | both FAIL | both PASS |
| `StartSplitTests.MemoryIndexOmitsOfficeIndexAndPrintsEmptyGroups` | 1 | FAIL | PASS |
| `StartSplitTests.MemoryIndexMasksNamesAndDecisionDescriptions` | 1 | FAIL | PASS |
| `StartSplitTests.MemoryIndexFlagIsRefusedOnEveryOtherPartBeforeAnyRead` | `records`, `state`, `record`, `board`, `pages`, `all` — 6; each tests plain and hook modes | all FAIL | all PASS |
| `StartSplitTests.MemoryWithoutIndexIsByteForByteThePreIndexRender` | 1; plain and hook-budget text | PASS | PASS |
| `FileMemoryTests.MemoryIndexWithOnlyTheImportedIndexKeepsTheNoImportedRowsLine` | 1 | FAIL | PASS |
| `FileMemoryTests.MemoryIndexFailedCheckReadIsUnknownAndChangesNoOtherContent` | `partial: false`, `true` — 2 | both FAIL | both PASS |
| `EnrollCheckTests.MemoryPagesMustAllUseTheSameIndexMode` | `false,true` and `true,false` — 2 | both FAIL | both PASS |
| `EnrollCheckTests.MemoryPagesMustAllUseTheSameIndexMode` | `false,false` and `true,true` — 2 | both PASS | both PASS |

The differential's literal expected text was verified against unchanged `Memory` before A was committed.
It uses the same synthetic records as the grouping/paging cases and remains byte-for-byte green in B.
The failure seam checks both an immediate exception and an iterator that yields an id then throws: every
flag becomes null, every other record field remains identical, the old render remains identical, and the
index matches an explicitly unknown-check render. It also checks successful membership and an empty set.

### Existing failures, observed before and after

These names come from `base.trx`, not the brief's anticipated list. Comparing the sorted failed test names
in base and B produced **zero differences**. All five also failed in A.

| Test | Base | B |
|---|---|---|
| `StartPagesLiveTests.TheLanesWholeMemoryIsOnThePagesAndWithinTheWiring(module: "Framework", folder: "Framework")` | FAIL: needs 49 pages, 40 wired | FAIL: needs 50 pages, 40 wired |
| `StartPagesLiveTests.TheLanesWholeMemoryIsOnThePagesAndWithinTheWiring(module: "KOR.Drafter", folder: "KOR.Drafter")` | FAIL: needs 88 pages, 40 wired | FAIL: needs 88 pages, 40 wired |
| `FileMemoryLiveTests.LiveEveryImportedMemoryIsOnTheMemoryPartOnceAndGoesStaleWhenItsFileChanges` | FAIL: expected legacy group absent from four wired pages | same failure |
| `StartSplitLiveTests.LiveTheSidePartsPrintSessionStartJsonWithinBudgetAndWriteNothing` | FAIL: expected legacy group absent from four wired pages | same failure |
| `StartLiveTests.LiveFrameworksStartIsWithinTwiceItsStepZeroBudget` | FAIL: 7.47 s median, limit 2.82 s | FAIL: 7.22 s median, limit 2.82 s |

The Framework live page count changed between observations; the tests read a moving database. The new
index is opt-in and is not exercised by those unchanged live tests.

## Query and failure behavior

`StartRecord.HasLiveCheck` is a nullable init property. No check requested means null. On `--index`,
`ReadSide` appends this third result set to its existing lane/Office batch on the same connection:

```sql
BEGIN TRY
    EXEC sys.sp_executesql
        N'SELECT DISTINCT MemoryId FROM brain.vw_LiveCheck WHERE MemoryLane = @office;',
        N'@office nvarchar(60)', @office = @office;
END TRY
BEGIN CATCH
    SELECT CAST(NULL AS int) AS MemoryId;
END CATCH;
```

`@office` is `Office`. `MemoryLane` selects the record's lane, regardless of the check's application
`Module`. Membership is by the record's Id in the returned MemoryIds. No description, hook path, board
row, retirement predicate, or direct `brain.Check` table query is used.

The inner SELECT compiles within `sp_executesql`, allowing missing-view and permission errors to reach
the outer CATCH without discarding the earlier record sets. A null result is NOT READ; a successful
empty result means no checks. The C# seam consumes the entire result before setting any flags and maps
exceptions to null. If any lesson's flag is unknown, all lessons appear in the single "checks not read"
group. Without `--index`, the extra query is not sent.

Index and ordinary memory use different cache keys. The cut note and fallback read command retain
`--index`. The existing `Chunk` algorithm and hook budget are unchanged.

## Timing and live preview

Measured the worktree's own Debug `Kor.Operations.Framework.Cli/bin/Debug/net8.0-windows/kor.exe`, never
the installed executable. Each run launched a new process with these arguments and a separate temporary
cache directory:

```text
start --module Framework --part memory --page 1 --pages 1 --text --cache-dir <temporary directory>
```

The index batch adds `--index`. Each batch has 20 runs; the median is the mean of sorted observations
10 and 11. Output was captured, and every run was checked for successful live memory output without a
late/unreadable/cache fallback; index runs were also checked for successful check reads. Timed batches
had no concurrent test run. An earlier baseline batch that overlapped tests (median 1.292 s) was discarded
and repeated in isolation before implementation.

| Mode | Runs | Median seconds | Minimum | Maximum |
|---|---:|---:|---:|---:|
| Before, ordinary memory | 20 | 1.233102 | 1.052648 | 1.523552 |
| After, ordinary memory | 20 | 1.077397 | 0.793310 | 1.437503 |
| After, `--index` | 20 | 0.830094 | 0.737428 | 1.202265 |

Ordinary after minus before: **-0.155704 s**. Index minus ordinary after: **-0.247304 s**.
The requested end-to-end measurement shows no increase over the **0.10 s** stop threshold. This includes
rendering, process startup, and live database variability; it does not isolate the SQL query's own cost.

Raw results are under `%TEMP%/kor-start-index-proof`: `base.trx`, `commit-a.trx`, `commit-b.trx`,
`before-isolated-seconds.json`, `after-seconds.json`, and `after-index-seconds.json`.

The live Framework text preview showed 85 whole Office decisions, 16 lessons with a live check, 53 with
no check, 23 other Office records, and 121 imported rows: **298 entry ids, 298 distinct ids**, 40,381
characters. A one-page hook preview was valid SessionStart JSON with **9,409** additionalContext
characters and a cut note saying four more pages were needed. Its cache file was
`start_Framework_memory1of1-index.txt`. This does not establish that a single wired page carries the
index; whole decisions still consume space. No wiring was changed.

## What this covers, what it does not, and a same-class miss

The pure cases cover the five group counts/order, exact-once ids, complete decision descriptions,
omission of other descriptions and both curated index records, both kinds of file import, stale labels,
empty groups, unknown checks, failed/partial reads, name/description masking, whole-line paging for the
fixture, cut notes, wrong-part refusals in both modes, mixed enrollment settings, and the pinned old
memory text. The live preview and timing exercise successful SQL membership reads and the CLI output.

The limits remain:

- A lesson enforced by a hook or test path, without a live `brain.Check`, is listed under NO brain.Check.
- A check that exists but refuses nothing still counts as a check. This change does not evaluate its quality.
- A record whose name says little is found only by recall; the index does not supply its body.
- The lane's own lessons are not split by check; they belong on the RECORDS pages.
- A start printed from the cache is as old as that cache; the existing fallback banner says so.
- The pure seam does not reproduce every SQL/network failure, SQL batch compilation, or reader-disposal
  failure. Permission-denial behavior was not induced against the live database.
- The differential pins this synthetic fixture, not every possible database population or the JSON
  envelope. Existing tests and the hook preview supply additional coverage, not an exhaustive proof.
- No installed rollout, recall relevance, full suite, or fixed number of sufficient wired pages is proved.
  `Chunk` still hard-splits an individual line longer than its chunk capacity; that pre-existing behavior
  was not changed, and the whole-line fixture keeps each line below that capacity.

**One same-class fault still missed:** if the SQL membership read incorrectly returns one real lesson's
MemoryId instead of another, the pure tests with hand-built flags and a successful live count could still
pass while those lessons appear under the wrong check headings. The tests do not independently audit
every live view row against the database's check lifecycle.
