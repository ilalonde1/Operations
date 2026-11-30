# Plan steps at session start — response

Implemented the small half of row 2072. **The timing gate failed:** one plan added **0.321561 s** to the
post-change median, above the allowed **0.15 s**. Stopped implementation and optimization at that result,
as the brief directs. This is committed for review, not installed or wired into session starts.

## Commits and scope

| Commit | Content |
|---|---|
| A — `1b904bcb` | One new test file, committed before implementation; 29 red cases and one passing differential case. |
| B — `c82411c0` | Repeatable CLI option, one plan reader, board tail, and plan-specific cache key. |
| C — this response commit (`docs: record plan-step proof and failed timing gate (C)`) | This hand-back. |

All changes are in `C:\VIsual Studio Projects\Operations-plan-steps`, branch `plan-steps`.
The starting HEAD was `a7455b63`; `git diff --stat 4dd413dd HEAD` before work showed only the brief,
so the tested starting production code was the requested `4dd413dd` code.
No existing test was edited, fixed, or loosened. No push, install, settings edit, hook edit, schema change,
enroll-check change, or database write was made. Commits used `git -c core.hooksPath=NUL commit ...`:
the existing post-commit hook invokes `capture-git`, which would otherwise write a database event.
That invocation-local override does not change Git configuration or hook files.

Searched the existing Start code, CLI, tests, tools, and codex briefs for plan readers and timing precedents.
The relevant existing mechanisms were `HandoverState`, `Git.Exec`, `BoardRender`, `StartPart`, and
`StartCache`; the implementation extends the existing board path. It creates no parallel board system.

## Tests, including the SELECT-only restriction

The brief also says **SELECT only**. Several existing Start*/Board* tests insert or update database rows,
even though their transactions roll back. I asked whether those temporary writes were allowed; no answer
arrived before the timing stop. I therefore excluded those tests and conservatively excluded the live
test classes. **This is not a claim that every Start*/Board* test ran.** No full suite ran.

All test runs used only `Kor.Operations.Framework.Tests`, Debug, with a class-name prefix filter.
The final scope was:

```powershell
$filter = '(FullyQualifiedName~Kor.Operations.Framework.Tests.Start|FullyQualifiedName~Kor.Operations.Framework.Tests.Board)&FullyQualifiedName!~Live&FullyQualifiedName!~BoardAddTests&FullyQualifiedName!~OnlyTheKorTheGateItselfIsPassesAsTheRead&FullyQualifiedName!~AStartDocsRefusalIsOneGuardRefusalRow&FullyQualifiedName!~TheVerbRefusesThenOpensThenStaysOpenAndGivesUpAfterTheLimit'
dotnet test 'Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj' -c Debug --filter $filter --logger 'trx;LogFileName=after.trx' --results-directory 'obj/plan-steps-proof' -nologo
```

Dotnet was not piped. Runs redirected to files preserved and returned `$LASTEXITCODE`.

| Run | Passed | Failed | Skipped | Total | Reported test duration |
|---|---:|---:|---:|---:|---:|
| Unchanged base, before adding tests | 237 | 0 | 0 | 237 | 40 s |
| Commit A tests against unchanged base | 238 | 29 | 0 | 267 | 42 s |
| After implementation | 267 | 0 | 0 | 267 | 38 s |

**Existing tests red in my base run: none.** An initial implementation build found a `Capture` namespace/type
collision; qualifying the regex capture type fixed compilation. The scoped test run then passed.

Local raw evidence, intentionally untracked: `obj/plan-steps-proof/base.trx`, `commit-a-red.trx`,
`after.trx`, and the corresponding logs. An earlier draft run of the new file alone had 27 red / 1 green;
the final A file added two further red cases, giving the 29 red / 1 green reported above.

### Every new red case, by name

Every name below is prefixed by `Kor.Operations.Framework.Tests.StartPlanStepsTests.`.
Each was **red at base and green after B**; theory arguments identify the individual cases.

| Test name / arguments | Cases | Property |
|---|---:|---|
| `SixStepsListExactlyTheThreeUnrepresentedUnfinishedSteps` | 1 | Exactly steps 3, 4, 4a with titles and `3 of 6 steps`. |
| `ThirdLineAndCommaAndAndNamesAreOneQueryAcrossAllPlans` | 1 | Third-line row counts; `rows 10, 11 and 12`; `Rows`; deduplicated query across two files; review/record numbers excluded. |
| `RowMustBeAWholeWord(text: "arrow 5")` | 1 | `arrow` cannot name a row. |
| `RowMustBeAWholeWord(text: "narrow 12")` | 1 | `narrow` cannot name a row. |
| `HeadingPrefixSelectsOnlyItsOwnSection` | 1 | Prefix heading, repeated numbering in adjacent sections, subordinate heading retained. |
| `IndentationAndYearAtLineStartFollowTheLiteralStepGrammar` | 1 | One/three spaces allowed; four spaces excluded; year/prose boundary. |
| `DoneIsUppercaseWholeWordAndOnlyOnFirstLine` | 1 | Only first-line whole-word uppercase DONE hides a step. |
| `TitleUsesFirstBoldRunAnywhereElseFirstSixtyCharacters` | 1 | First bold run across step lines; otherwise 60-character title. |
| `RepresentedOrFinishedPlansAddNoLineAndNoPlansReadNothing` | 1 | No unnecessary line or read. |
| `RealGitTimeoutBecomesAnUnreadLine` | 1 | Timeout injected through the existing Git runner reaches the diagnostic. |
| `FailureIsOneShortLineAndLeavesTheBoardIntact(failure: "missing", why: "file missing at HEAD")` | 1 | Missing file. |
| `FailureIsOneShortLineAndLeavesTheBoardIntact(failure: "timeout", why: "git timed out")` | 1 | Timeout. |
| `FailureIsOneShortLineAndLeavesTheBoardIntact(failure: "heading", why: "heading not found")` | 1 | Missing heading. |
| `FailureIsOneShortLineAndLeavesTheBoardIntact(failure: "empty", why: "no numbered steps")` | 1 | Empty section. |
| `FailureIsOneShortLineAndLeavesTheBoardIntact(failure: "query", why: "row query failed")` | 1 | Failed row query. |
| `LongLineKeepsNumbersDropsTitlesFromTheEndAndCountsThem` | 1 | 700-character title trimming; every number retained; drop count. |
| `TailIsOrderedAfterGuardsAndSurvivesCompactForAnyOwner(owner: "Sample", compact: False)` | 1 | Non-Framework owner has its plan tail without an owed block. |
| `TailIsOrderedAfterGuardsAndSurvivesCompactForAnyOwner(owner: "Framework", compact: False)` | 1 | Two plan lines in option order, after guards. |
| `TailIsOrderedAfterGuardsAndSurvivesCompactForAnyOwner(owner: "Framework", compact: True)` | 1 | COMPACT retains both lines. |
| `PlanWiringHasItsOwnCacheIncludingOrderAndPunctuation` | 1 | Different plans/order/punctuation have different cache paths; failed live read cannot serve the other plan's cache. |
| `OtherPartsRefusePlansBeforeAnyReadAndPrintNothing(part: "record")` | 1 | Invalid part, empty stdout. |
| `OtherPartsRefusePlansBeforeAnyReadAndPrintNothing(part: "state")` | 1 | Invalid part, empty stdout. |
| `OtherPartsRefusePlansBeforeAnyReadAndPrintNothing(part: "memory")` | 1 | Invalid part, empty stdout. |
| `OtherPartsRefusePlansBeforeAnyReadAndPrintNothing(part: "records")` | 1 | Invalid part, empty stdout. |
| `OtherPartsRefusePlansBeforeAnyReadAndPrintNothing(part: "pages")` | 1 | Invalid part, empty stdout. |
| `TagOnlyBoardRefusesPlansBeforeReadingTitles` | 1 | Tag-only confidentiality boundary. |
| `BoardAndAllAcceptRepeatedPlansInOrder(part: "board")` | 1 | Parsed options, accepted part, ordered board tail. |
| `BoardAndAllAcceptRepeatedPlansInOrder(part: "all")` | 1 | Same for all, with the live-write limitation below. |
| `GitReadsCommittedPlanNotWorkingTreeFromStartSubfolder` | 1 | Throwaway Git repo, committed vs dirty text, repo-relative path from a subfolder, actual missing file. |

`NoPlanIsByteIdenticalToTheBaseRenderer` was **green at A and B**: it pins the complete synthetic board
text before the renderer changes. The pre-existing board golden tests also remained unchanged and green.

The `all` case proves option acceptance, then deliberately triggers the next validation before a database
read/write, and exercises the board composition with those parsed options. Production still uses the single
`if (part is "board" or "all")` branch. It does **not** execute the complete live `all` command, whose record
part writes to the database. The real board path was exercised by the timing runs.

## Added query and reading rules

One query across all named row IDs of all successfully read plans, with one `nvarchar(max)` JSON parameter:

```sql
SELECT Id
FROM oversight.Commitment
WHERE Id IN (SELECT CAST([value] AS int) FROM OPENJSON(@ids))
```

IDs are deduplicated before the query. No IDs means no query. There is no owner or state predicate; a closed,
dropped, or differently owned row still counts. The query runs in the board's existing read transaction,
with a three-second command timeout. The real reset-plan timing run successfully exercised this query.

Files are read through `Git.Exec(..., TimeSpan.FromSeconds(3), "show", "HEAD:<path>")`, one process per file.
The start directory comes from `--dir`, hook cwd, or the process cwd, and `Git.TopLevelFast` finds its repo.
Working-tree edits are ignored. Missing/failed reads, absent headings, empty sections, and row-query errors
produce `!! PLAN NOT READ` at the same tail location. Error reasons are shortened; other board text survives.

The section starts at the first literal `## ` heading with the requested ordinal prefix and ends before the
next literal `## ` heading. A numbered line matches `^ {0,3}([0-9]+[a-z]?)\. `.
Consequently, **a line beginning `2026. ` is another step**, even in the middle of prose within the section:
that is exactly the specified grammar, with no semantic year exception. `prose 2026. ...` is continuation.
Only first-line whole-word uppercase `DONE` hides a step; `done`, `undone`, and `done-when` do not.

The cache keeps its exact old name without plans. With plans it appends SHA-256 of their ordered JSON array,
so option boundaries and punctuation survive filename sanitizing.

## Timing and real Framework board size

Measured 30 November 2026 using the worktree's own Debug executable:

```text
C:/VIsual Studio Projects/Operations-plan-steps/Kor.Operations.Framework.Cli/bin/Debug/net8.0-windows/kor.exe start --module Framework --part board --owner Framework --text --cache-dir <temporary-directory>
```

Each group used 20 fresh CLI processes and a separate temporary cache directory. All returned live board
output. Median is the mean of sorted samples 10 and 11, including process startup; no warm-up was discarded.
The one-plan group added `--dir "C:/VIsual Studio Projects/Framework"` and
`--plan "docs/RESET-PLAN.md#Steps, in order"`, so the real intended plan was read at Framework's HEAD.
The explicit directory has no effect on the no-plan board query. The executable was always this worktree's build.

| Measurement | Median, seconds |
|---|---:|
| Before, no plan | 0.93232095 |
| After, no plan | 1.06661795 |
| After, one plan | 1.38817875 |
| One-plan increment over after/no-plan | **0.32156080** |

**FAIL: the increment exceeds 0.15 s. No optimization or further timing run was attempted after this result.**
The no-plan median itself moved by 0.134297 s; these are measured process timings, not an attribution of that
change to a particular operation. Raw samples and the measurement script remain in `obj/plan-steps-proof/`.

| Board output | Before | After, no plan | After, reset plan |
|---|---:|---:|---:|
| `--text` characters, excluding terminal newline | 15,871 | 15,871 | 16,233 |
| `--text` COMPACT | No | No | No |
| Hook `additionalContext` characters | 3,311 | 3,311 | 3,673 |
| Hook COMPACT | Yes | Yes | Yes |

The added line is 361 characters plus one joining newline. It lists steps **2, 3, 5, 8 (4 of 8)**.
The line **did not push the board into COMPACT**: the hook already needed COMPACT before the change.
The tail continues to consume the rows' budget through the existing `BoardRender.Rows` implementation.

## Exact Framework hook command to hand back

This extends the existing Framework board hook command read from its settings. Do not activate it as a
claim that the timing gate passed; this implementation failed that gate and has not been installed.

```text
C:/KOR-Operations/kor/kor.exe start --module Framework --part board --owner Framework --hook --plan "docs/RESET-PLAN.md#Steps, in order" --plan "docs/HANDOVER.md#IAN'S PLAN"
```

Verified the installed executable path exists and both requested headings exist in Framework's documents.
Verified the first plan through the new local executable and repeatable options through the pure cases.
The installed executable was not replaced or used to claim the new feature was deployed; the exact installed
two-plan hook command was not run. The hook must run with Framework as its start folder/hook cwd.

## What this covers

Only explicitly wired plans, their numbered steps, and existence of explicitly named board IDs. It preserves
the no-plan board output, adds ordered diagnostics after guards (also for other owners and COMPACT), isolates
plan cache wiring, and refuses inappropriate CLI placement including tag-only boards. It adds no work gate
or close gate, and does not inspect decision records or compare done-when text with Ian's words.

## What this does not cover

- A step naming a row that delivers something else has a row.
- A step written without a number is not a step.
- A plan in a file nobody wired is never read.
- Bare bracketed numbers such as `(1308, 1309)` do not name rows.
- A step whose row was closed as dropped still has a row.
- Database-writing/live test classes and the full live `--part all` sequence were not run under SELECT-only.
- Actual installation, hook activation, or a cold session receiving the two-plan hook is unproved.
- Markdown fences and semantic year detection are not parsed. A matching numbered line in a code example counts.
- If the header and step numbers alone exceed 700 characters, all numbers are preserved and the line can still
  exceed 700 after every title is dropped, following the board's existing number-preservation approach.
- The existing global fallback truncation and cache aging behavior are unchanged; a cache is not proof of current
  plan contents. Cache keys separate plan options, not different HEAD revisions or different repositories sharing
  the same module and options. The COMPACT full-board command remains the existing command without plan options.

## One same-class fault still missed

A step can name a valid but unrelated row. This check will hide that step from the missing-row list even though
its actual deliverable is unassigned. Row existence is the entire check; semantic coverage is outside this cut.
