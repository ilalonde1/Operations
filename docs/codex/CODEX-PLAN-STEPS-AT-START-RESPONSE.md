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

## Round 2

**PASS: the one-plan increment is 0.03984400 s, below the 0.15 s gate.** Plans now read the working-tree
file as UTF-8, after a 1,048,576-byte size check. Plan reads start no Git process. This section supersedes
round one's HEAD-reading rule and failed timing result; the earlier evidence above remains historical.

Goal: remove the per-plan Git process without changing the board or step rules. Done when the changed
cases are red before the fix and green after, the existing selected cases pass, and the one-plan increment
is at most 0.15 s. Budget: this one fix round, scoped Debug tests and 20 fresh processes per timing group;
database access is SELECT only.

### Commits and scope

| Commit | Content |
|---|---|
| A2 — `d3169991` | Working-tree, zero-Git-call, file-size and diagnostic cases, committed before the fix. |
| B2 — `eb3e024e` | Replace `ReadHead` with a bounded working-tree read; expose the existing filesystem repo lookup internally. |
| C2 — this response commit (`docs: record working-tree plan proof and passing timing gate (C2)`) | Round 2 hand-back. |

All work stayed in `C:\VIsual Studio Projects\Operations-plan-steps`, branch `plan-steps`. Starting HEAD
was `305fd0c4`; `git diff --stat c2b40c11 HEAD` showed only the new round-two brief. Thus the baseline
ran the exact production code and tests from `c2b40c11`, with that documentation-only addition.

Searched the existing Framework reader, Git runner, Start/Board tests, tools and codex documentation;
reused `Git.RepositoryFiles`, `Git.TestRunner`, and the round-one stopwatch script in
`obj/plan-steps-proof/measure.ps1`. `RepositoryFiles` was private, so B2 changes its visibility to internal
without changing its implementation. `PlanSteps` calls it directly, with no `TopLevelFast` fallback.
The original path-check expression is unchanged. No second path rule was added.

No push, installation, settings or hook-file edit, or database write was made. As in round one, commits
used invocation-local `git -c core.hooksPath=NUL commit ...` because the existing post-commit hook calls
`capture-git` and would write a database event. No Git configuration was changed.

### Cases and scoped tests

Used the exact round-one class-prefix selection and exclusions printed above, in Debug, without piping
dotnet. Only the Framework test project and its referenced projects were built. No full suite ran.

| Run | Passed | Failed | Skipped | Total | Reported test duration |
|---|---:|---:|---:|---:|---:|
| Unchanged `c2b40c11` production/tests, plus brief only | 267 | 0 | 0 | 267 | 52 s |
| A2 cases against unchanged production | 267 | 8 | 0 | 275 | 50 s |
| After B2 | 275 | 0 | 0 | 275 | 51 s |

The eight cases below failed before the fix and passed after. Names are prefixed with
`Kor.Operations.Framework.Tests.StartPlanStepsTests.`.

| Case | Count | Red-to-green proof |
|---|---:|---|
| `ReadsEditedWorkingTreePlanFromStartSubfolder` | 1 | Actual throwaway Git repo: commit the plan, edit without committing, read the edited text from a subfolder. |
| `PlanReadsStartNoGitProcessEvenOutsideARepo(true/false)` | 2 | The existing `Git.TestRunner` seam counted one Git call before and zero after, both with a repo marker and outside a repo. The latter now says `start folder is not in a repo`. |
| `WorkingTreeFileReadsHaveAOneMegabyteLimit(-1/1048577/1048576)` | 3 | Missing file says `file missing`; 1,048,577 bytes says `file too large`; exactly 1,048,576 bytes reads successfully, including the UTF-8 title `Café`. |
| `FailureIsOneShortLineAndLeavesTheBoardIntact(heading/empty)` | 2 | Reasons no longer contain `at HEAD`; the rest of the board remains intact. |

Round-one cases touched, with reasons:

- Renamed and reversed `GitReadsCommittedPlanNotWorkingTreeFromStartSubfolder` for the deliberately changed
  working-tree contract; its missing-file assertion now expects the exact `(file missing)` line.
- Replaced `RealGitTimeoutBecomesAnUnreadLine` with the two zero-Git-call cases. Git timeout is no longer
  an outcome of reading a plan, and the non-repo case also catches an accidental process fallback.
- In `FailureIsOneShortLineAndLeavesTheBoardIntact`, removed `at HEAD` from the missing-file fixture,
  replaced the obsolete timeout fixture with file-too-large, and added the no-`at HEAD` assertion for
  all five diagnostic cases. Heading, empty-section and query fixtures otherwise stay the same.

The other 23 round-one plan cases are unchanged and green, including the complete no-plan board golden,
step/section grammar, row-ID query aggregation, cache name/order/punctuation, compact tails and option
refusals. The other 237 selected Start/Board cases are also unchanged and green. The plan class now has
38 cases. The four rooted/parent-path refusal cases are additional green-before/green-after coverage:
the search found no existing round-one test for those refusals, although the production check was there.
They pin `/docs/sample.md`, `C:/docs/sample.md`, `../sample.md` and `docs/../sample.md` before any file read.

The scoped selection still excludes database-writing and live test classes as documented in round one.
In particular, this is not a rerun or repair of the known base failure
`StartLiveTests.LiveFrameworksStartIsWithinTwiceItsStepZeroBudget`.

Local raw evidence remains untracked in `obj/plan-steps-proof/`: `round2-base.trx`, `round2-a-red.trx`,
`round2-after.trx`, `measure-round2.ps1`, the three `round2-*-plan*.json` timing files and captured board
text. The built CLI's Framework DLL was checked for the new UTF-16 diagnostic strings and absence of
the old `git could not read file at HEAD` string before timing it.

### Timing and the two real lines

Measured 30 November 2026 using this worktree's Debug `kor.exe`, the same board command and stopwatch
boundaries as round one. Each group ran 20 fresh processes, each with a fresh cache directory; no warm-up
was discarded. Median is the mean of sorted samples 10 and 11. All 60 commands completed without late,
unreadable or plan-not-read diagnostics. The one- and two-plan groups supplied
`--dir "C:/VIsual Studio Projects/Framework"`; the first plan was `docs/RESET-PLAN.md#Steps, in order`,
and the second added `docs/HANDOVER.md#IAN'S PLAN`.

| Plans | Median, seconds | Increment over no plan | Increment over preceding group |
|---|---:|---:|---:|
| None | 1.06635445 | — | — |
| Reset plan | 1.10619845 | **0.03984400** | 0.03984400 |
| Reset + handover | 1.14975235 | 0.08339790 | 0.04355390 |

The 0.15 s one-plan gate passes. These are end-to-end process timings, not isolated attribution to the
query or file read; the conditional query-only measurement for a failed gate was not needed. This does
not establish that the whole session-start budget passes. Text lengths were 15,871 / 16,233 / 16,580
characters excluding the terminal newline; none of these `--text` runs was COMPACT.

Exact lines captured from the two-plan run, in option order:

```text
PLAN STEPS WITH NO BOARD ROW - docs/RESET-PLAN.md "Steps, in order": 2 "Lanes report on their own board rows", 3 "The pre-check as a gate", 5 "The sheet self-check, against THE MASTER", 8 "Drive the Ian-approved rows that stalled (1308, 1309, 1392, " (4 of 8 steps). A step with no row is worked by nobody: add its row to the board, or name the row in the step.
PLAN STEPS WITH NO BOARD ROW - docs/HANDOVER.md "IAN'S PLAN - READ THIS FIRST, EVERY SESSION (refreshed 21 Nov 2026 11:3x BCDT, `date` read 11:32:50, session b6568d08)": 2 "Issue 3 whole-view - kor whole round 5 (list in STATE NOW UP" (1 of 18 steps). A step with no row is worked by nobody: add its row to the board, or name the row in the step.
```

### Covers / does not cover / still misses

**Covers:** explicit named plans in the start folder's repo; working-tree UTF-8 reads bounded by a size
check; no plan-triggered Git runner calls, including the non-repo path; unchanged lexical path refusal;
missing/oversize/heading/empty diagnostics; and the unchanged round-one parser, single row query inside
the existing board read transaction, rendering, cache names and option restrictions. The no-plan golden
remains byte-identical. The real one-plan performance gate now passes.

**Does not cover:** an edited and not yet committed plan is now what start lists; it is deliberately not
a committed snapshot. A junction or symlink inside the repo can point outside it and is followed. The
size check precedes the read and does not lock the file against concurrent edits. Filesystem errors or
unsupported repo metadata can still prevent a read. No whole-session budget, installation, hook activation,
live writing command, or excluded test class is proved. The other round-one limitations still apply:
unwired/unnumbered steps, bare bracketed row numbers, closed/dropped rows counting as represented, literal
Markdown/year grammar, long number-only lines, cache aging and cache keys that do not distinguish repo
identity or file-content revisions.

**Still misses:** a step naming an existing but unrelated board row is hidden from the missing-row list.
Row existence does not establish that the row delivers the step. The zero-Git-call test observes the
existing `Git.Exec` seam; it would not detect a future direct process launch that bypassed that runner.

Process scorecard: one session; three scoped test runs; zero full-suite runs; 60 timing processes;
eight expected failures caught by the A2 checks and all eight green after B2; no decision or approval
round-trip required. No token/dollar cost was measured.
