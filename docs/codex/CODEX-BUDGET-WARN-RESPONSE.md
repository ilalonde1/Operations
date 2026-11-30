# Budget warning response

The guard still cannot see a Budget write made by Python SqlClient code, dynamic SQL or a stored procedure: those routes receive no warning. An unreadable `.sql` input now gets only a warning that a session may ignore. Readable, unapproved existing-row Budget writes remain denied.

Completed in `C:\VIsual Studio Projects\Operations-budget-warn`, branch `budget-warn`. No push, installation, deployment, settings/hook changes or database writes. Database access in this session was SELECT only; test processes used deliberately invalid connection variables.

## Commits

- **A — `18ab1ff7`**, `budget warn A: reproduce unreadable SQL refusals and guard fall-through`. One new test file. Against unchanged cbca5420 production code: **29 red, 10 green, 39 total**.
- **B — `46d0cd00`**, `budget warn B: allow unreadable SQL while preserving later refusals`. Only `SqlWriteCutGuard.Budget.cs` and `Program.Enforce.cs`.
- **C — this response commit**, `budget warn C: record cases, suite comparison and coverage limits`. No implementation or test changes.

Starting HEAD was `27eb5970`; its difference from `cbca5420` was only the supplied brief. The baseline full suite ran at an actual detached `cbca5420` in this worktree, then the worktree returned to `budget-warn`. No other worktree was created or modified.

## Grounding

Read the brief, AGENTS.md, CLAUDE.md, HOW-WE-BUILD.md, the named Budget tests and the earlier Budget round-two response. Searched `tools/SqlQuery`, `docs/codex` and the Framework projects for Budget inspection, command segmentation, refusal logging, cache fixtures and testdiff. Reused `tools/SqlQuery/oq.py`, `CommandSegments`, the existing `Program.Run` Board parameter, `CheckCache` and `kor testdiff`; no parallel guard or comparison tool was introduced.

SELECTs read `KorStandards.oversight.GuardRefusal` IDs **11705, 11723, 11724**. All three were marked `wrong`. Their `Matched` field stores the refusal reason, not the original command, so the commands were recovered from the sessions named by those rows:

| Row | Transcript command timestamp (UTC) | Actual input |
|---|---|---|
| 11705 | 2026-11-24 23:07:31.155 | `python -I oq.py -W -s "\|" -i "$S/lane-move.sql"`, with the original assignments, directory change, redirections and subsequent reads |
| 11723 | 2026-11-27 01:39:15.443 | A heredoc creating `q1.sql`, then `python -I tools/SqlQuery/oq.py -i "…/scratchpad/dq/q1.sql"`; the file would be created only when the command executes |
| 11724 | 2026-11-27 01:39:21.619 | `Q=$(cat <<'EOF' … EOF)` containing Deltek INFORMATION_SCHEMA reads, then `python -I tools/SqlQuery/oq.py -q "$Q"` |

11705 came from Framework session `cdd9af72-97aa-4d37-97e1-fe3f328821cb`; 11723/11724 came from Operations session `a4053fa7-2d77-4fe3-bb04-c97a14ad036c`, subagent transcript `agent-a64243bc4207a1b64.jsonl`. Tests contain the complete commands as inert strings. For 11723, only the historical temporary directory is relocated under the test fixture, guaranteeing the input file is absent without touching the historical file. No recorded command was executed.

## Behavior

The existing result contract gains `IsWarning`; its four-argument `DecideBudget` signature and ordinary refusal payload remain compatible with the existing tests. Missing inputs, unreadable/oversized files, nonliteral queries and caught inspection exceptions accumulate warnings. Each names its segment and input, including the file path as written, and explains the literal readable `.sql` path / literal `-Q` remedy.

Exception handling now surrounds each input, with separate handling for segment parsing and for `CommandSegments.Of` itself. A caught file-read exception continues to the next input and segment. A readable Budget refusal returns immediately and wins over collected warnings; no subsequent exception can replace it.

`SqlBudgetRefusal` returns false for warnings and never enters refusal logging. The existing SQL-write-cut, coordinator-role and brain.Check paths therefore still run. Non-hook output prints `warn: <text>` followed by the ordinary final allow/deny line. Hook output waits for the final allow and emits one `PreToolUse` object with joined warning text in `additionalContext`, without a deny field. Warnings are passed through the existing secret masker before display.

**A later guard's denial drops the budget warning** and emits its normal single deny object. This also prevents two JSON objects on stdout. There was no other allow-time `additionalContext` producer in this enforce call to merge; the existing context guard is a separate verb. The warning is retained on both normal allow and no-database/no-cache allow paths.

## Cases: before and after

Every row below refers to `BudgetWarnTests`. The final case file was unchanged between the definitive red run and all final green runs.

| Test | Before B | After B |
|---|---:|---:|
| `UninspectableInputWarnsAndNamesItsSegment`: missing `-i` value, absent file, variable file path, `-Q $var`, `-Q @x` | 5 red | 5 green |
| `OversizedFileWarnsAndNamesPathAsWritten`: `MaxScriptBytes + 1` | 1 red | 1 green |
| `InspectionExceptionWarnsForThatInput`: real file held with `FileShare.None`; independent read asserts IOException | 1 red | 1 green |
| `MultipleUninspectableInputsEachWarnOnce`: three inputs across two segments | 1 red | 1 green |
| `ReadableBudgetWriteWinsInEitherSegmentOrder`: Bash/PowerShell, `;`/`&&`, both orders | 4 red, 4 green | 8 green |
| `ThrowingInputDoesNotHideReadableBudgetWrite`: same order/shell/separator matrix with the locked file | 4 red, 4 green | 8 green |
| `KeepScanningInputsWithinOneSegment`: missing/locked `-i`, then literal `-Q` UPDATE | 2 red | 2 green |
| `ThrowingInputDoesNotHideAnotherWarningOrHarmlessQuery` | 1 red | 1 green |
| `ReadableUpdateApprovalAndInsertKeepTheirDecisions`: deny UPDATE; matching row approval allows; INSERT allows without warning | 1 green | 1 green |
| `RealWrongRefusalsBecomeWarnings`: 11705, 11723, 11724 | 3 red | 3 green |
| `HookWarningIsOneJsonObjectAllowsAndNeverAttemptsRefusalLog`: cached checks and no-cache paths | 2 red | 2 green |
| `WarningFallsThroughAndLaterDenyIsOneJsonObject`: SQL-write-cut, brain.Check, coordinator self-demotion | 3 red | 3 green |
| `TextWarningPrecedesTheUsualFinalDecision`: final allow and final deny | 2 red | 2 green |
| `ReadableBudgetRefusalStillAttemptsExactlyOneLog` | 1 green | 1 green |
| **Total** | **29 red, 10 green** | **39 green** |

The eight write-first ordering cases and two unchanged-behavior controls already passed before B; they are not claimed as red-then-green fixes. Every red case is green afterward.

The no-write logging proof uses the **existing caller-owned Board seam**: a `BrainDb` carrying a closed `SqlConnection`, constructed through reflection. A logging attempt fails locally and produces one hook-error line. A warning alone produces zero such lines; a real Budget denial produces exactly one. Later denials also produce exactly one. This proves the call boundary without a live database; it does not assert persistence of a real server row. The refusal INSERT path itself is unchanged.

Before finalizing A, the first exploratory run exposed three fixture mistakes: the cut case lacked the preceding option shape used by the existing cut tests; a coordinator target under `obj` was legitimately allowed; and the error-log assertion expected a stack trace although the logger records only messages. Corrected those fixtures and reran against restored, unchanged production code before amending A. The earlier exploratory broad `~Budget` filter also selected unrelated Start/Recall tests; the definitive filter below selects Budget classes.

**Existing tests changed: none.** Searching and reading the existing Budget test files found no assertions that an uninspectable input must refuse. Their SQL-refusal assertions exercise readable Budget writes and remain unchanged.

## Suite and testdiff proof

All builds/tests were Debug, scoped to Framework.Tests and its Framework/CLI references. Every test process set these process-only variables, with no registry or persistent environment changes:

```powershell
$env:KOR_ENGINEERINGTOOLS_STANDARDSDB='budget-stop-offline'
$env:KORBRAIN_SQL='budget-stop-offline'
```

This prevents test fixtures from writing even rolled-back transactions to the database. The three Budget database tests recognize the existing offline marker and skip. Other database-dependent tests fail, so the full suite is **not claimed green**.

| Run | Passed | Failed | Skipped | Total | Exit |
|---|---:|---:|---:|---:|---:|
| Full baseline at cbca5420 | 1,787 | 278 | 3 | 2,068 | 1 |
| Final A cases against original production | 10 | 29 | 0 | 39 | 1 |
| Final Budget classes | 146 | 0 | 3 | 149 | 0 |
| Final full Framework suite, once | 1,826 | 278 | 3 | 2,107 | 1 |
| `kor testdiff` | — | **0 new failing names** | — | — | 0 |

Commands run, with stdout/stderr redirected to corresponding `.log` files rather than piped; the dotnet exit code was preserved:

```powershell
dotnet test Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj -c Debug --logger 'trx;LogFileName=base.trx' --results-directory obj/budget-warn -nologo
dotnet test Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj -c Debug --filter 'FullyQualifiedName~BudgetWarnTests' --logger 'trx;LogFileName=cases-red-final.trx' --results-directory obj/budget-warn -nologo
dotnet test Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj -c Debug --filter 'FullyQualifiedName~Kor.Operations.Framework.Tests.Budget' --logger 'trx;LogFileName=budget-final-corrected.trx' --results-directory obj/budget-warn -nologo
dotnet test Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj -c Debug --no-build --logger 'trx;LogFileName=full-final.trx' --results-directory obj/budget-warn -nologo
dotnet Kor.Operations.Framework.Cli/bin/Debug/net8.0-windows/kor.dll testdiff obj/budget-warn/base.trx obj/budget-warn/full-final.trx
```

Final suite line:

```text
Failed!  - Failed:   278, Passed:  1826, Skipped:     3, Total:  2107, Duration: 36 s
```

Exact testdiff conclusion:

```text
failures in both: 275; only in new: 0; failing in base, passing in new: 0
tests only in new: 39 (0 of them failing); base tests missing from new: 0
VERDICT: NO NEW FAILURES - 275 of 2101 test names failing in new, every one also failing in base (275 of 2062); hung cases NOT MEASURED (no blame sequence on both sides)
```

Local proof artifacts: [testdiff output](../../obj/budget-warn/testdiff.txt), [275 failing names with base/final outcomes](../../obj/budget-warn/failure-names.tsv), [base TRX](../../obj/budget-warn/base.trx), [red TRX](../../obj/budget-warn/cases-red-final.trx), [Budget TRX](../../obj/budget-warn/budget-final-corrected.trx), [full final TRX](../../obj/budget-warn/full-final.trx). These are ignored build artifacts retained in this worktree, not additional committed files. Repeated theory names account for 278 failed results versus 275 failing names. No blame sequence was collected, so started-but-unfinished cases are not measured.

Verified the built Framework DLL contains the new warning text as UTF-16 before the final no-build run. `git diff --check` passed. The implementation commit changes exactly the two intended production files; A adds one test file; C adds this response.

## Rule 11: coverage, exclusions and a same-class miss

**Class covered:** inability to inspect one SQL input must neither become a Budget denial nor suppress inspection of later readable inputs or enforcement by later guards.

Covered: missing, nonexistent, variable, oversized and IOException inputs; warning count, input identification and remedy; both shell orderings and separators; input-level recovery after a throw; readable UPDATE protection and approval; INSERT allowance; the three real false refusals; warning/log separation; single-object hook output; final text output; all three later guard paths; and a by-name full-suite comparison under identical offline conditions.

Not covered: live refusal-row persistence, real hook installation or the client displaying/obeying additionalContext, exhaustive exception injection for every catch type, a forced failure of `CommandSegments.Of` itself, complete shell/SQL grammar, arbitrary Python SqlClient code, dynamic SQL, stored procedures, SQLCMD includes/variables, or a file changing after inspection. A walker failure warns for the command as a whole because it has not returned inspectable segments. Unknown exceptions outside the handled types retain the existing hook-failure behavior.

**Concrete same-class miss:** `sqlcmd -Q "EXEC dbo.RaiseCommitmentBudget @Id=2318"` can call a procedure that updates Budget; the text contains no visible UPDATE/MERGE assignment, so this guard allows it silently. Likewise, an unreadable file can actually contain a Budget UPDATE: the new policy deliberately warns and allows, and this harness cannot make a session heed that warning.

Process: one session; one baseline and one final full-suite run; no product runs; no user decision required. Test-fixture errors were found by checks and corrected before finalizing A. Token/dollar cost was not measured.
