# CODEX-BUDGET-WARN - the budget guard WARNS on SQL it cannot read; it does not refuse

Worktree: `C:\VIsual Studio Projects\Operations-budget-warn`, branch `budget-warn` at Operations develop cbca5420.
Work ONLY in this worktree. Commit there; do not push, do not install kor, do not change settings or hooks, do not
write any database (SELECT only). Expected size: one function's four return paths, one caller, one test file.
About 20-30 minutes.

This is Part B of `CODEX-BOARD-FRESHNESS.md` (branch board-freshness fe0256a8), cut out to run alone. Part A of that
brief is NOT part of this job - build nothing from it.

## Why (Ian 28 Nov, "3 yes", record #140666)
The budget guard refuses a command whenever it cannot inspect its SQL. Real use since 23 Nov: 5 of 5 real refusals
wrong, 0 real catches - GuardRefusal 11705 (a brain.Memory lane move from a .sql file), 11723 and 11724 (read-only
Deltek INFORMATION_SCHEMA reads). Read those three rows (`oversight.GuardRefusal`, SELECT only) and build your cases
from their commands.

## What exists - change it in place, build nothing parallel
- `Kor.Operations.Framework/Enforce/SqlWriteCutGuard.Budget.cs`, `DecideBudget` (line 21). It returns a
  `BudgetRefusal` on four cannot-inspect paths: line 52 ("SQL input is missing"), line 58 ("SQL input file cannot be
  inspected"), line 64 ("SQL input is not literal"), line 72 ("SQL inspection failed", the catch).
- Its only caller: `Kor.Operations.Framework.Cli/Program.Enforce.cs`, `SqlBudgetRefusal` (lines 180-196): logs a
  GuardRefusal row (guard "budget", rule "existing row Budget write") and writes the PreToolUse deny JSON.
- A warning shape already in this codebase: `Kor.Operations.Framework/Context/ContextGuard.cs` emits PreToolUse
  `hookSpecificOutput.additionalContext` for its WARN level. Use that same output shape; invent no new one.
- Tests: `Kor.Operations.Framework.Tests/BudgetBoundaryTests.cs`, `BudgetRoundTwoTests.cs`, `BudgetStopTests.cs`,
  `BudgetLedgerTests.cs`.

## The change
1. All four cannot-inspect paths become a WARNING, and the command is ALLOWED.
2. The scan must NOT return early on a warning: it goes on through the rest of the command's inputs and segments,
   so a later READABLE Budget write in the same command is still refused. A refusal wins over any warnings.
3. The warning (additionalContext) says the guard could not check this input for a Budget write, names the input
   (the segment text and, for a file, the path as written), and says how to make it inspectable (a literal path to a
   readable .sql file, or a literal -Q query). One warning per uninspectable input; several in one command are joined.
4. The catch at line 72 warns too - but only for what could not be inspected; it must not swallow a refusal already
   found earlier in the same command.
5. A warning writes NO `oversight.GuardRefusal` row. A refusal logs exactly as today.
6. Nothing else changes: a Budget write it CAN read (e.g. a literal
   `UPDATE oversight.Commitment SET Budget = N'x' WHERE Id = 2318`) is still refused without Ian's
   IAN-APPROVED-BUDGET line; a new-row INSERT with a Budget is still allowed; the non-hook CLI form prints
   `warn: <text>` where it printed `deny: <text>`, and still exits as an allow.

7. A WARNING NEVER SHORT-CUTS THE OTHER GUARDS. Today `SqlBudgetRefusal` returning true makes `EnforceVerb` return at
   `Program.Enforce.cs:53`, skipping `SqlWriteCutRefusal` (line 54), the coordinator-role check and the brain.Check
   loop. A warning must FALL THROUGH: every later guard runs exactly as if the budget guard had said nothing, and a
   later deny still denies.
8. ONE JSON object on stdout per hook call. If a later guard denies, the output is that deny (the budget warning
   text may be appended to its reason, or dropped - say which). If nothing denies, the output is one object carrying
   the budget warning as `additionalContext`, merged with any other additionalContext the call already emits. The
   non-hook form prints the `warn:` line, then the usual final `deny:` / `allow:` line.
9. Keep-scanning also holds after a THROW: the try/catch (lines 24-72) wraps the whole segment loop, so move the
   handling to per-input (and keep an outer catch for `CommandSegments.Of` itself, which warns). An input that throws,
   followed by a literal Budget UPDATE, is still refused.

## Cases first (commit A), then the change (commit B), then the response (commit C)
Also in commit A: (i) the CLI/enforce-level case - an unreadable input plus a command another guard denies (pick one
the existing Enforce tests already use) -> denied, one JSON object; (ii) an unreadable input alone at that level ->
allowed, one JSON object with `additionalContext`; (iii) a throwing input, then a literal Budget UPDATE -> refused.
The existing Budget tests provoke NO inspection exception (a search of Budget*.cs for IOException /
UnauthorizedAccess / FileShare finds none): provoke one by holding the `-i` file open with `FileShare.None` while
`DecideBudget` runs.
Commit A alone, red at cbca5420 (say how many are red), in the existing Budget test style:
- each of the four paths -> allowed, with a warning naming the input: a `-i` with no value; a `-i` file that does not
  exist; a `-i` file over `CommandSegments.MaxScriptBytes`; a `-Q $var` and a `-Q @x`; an input that makes inspection
  throw (use whichever of the caught exception types the existing tests already provoke).
- the three real commands (11705, 11723, 11724) -> allowed with a warning.
- one unreadable input, THEN a literal Budget UPDATE, in one command (both orders; `;` and `&&`; Bash and PowerShell)
  -> refused, and the refusal is the Budget one.
- a readable Budget UPDATE alone -> refused as today; with a matching approval -> allowed as today; an INSERT with a
  Budget -> allowed, no warning.
- a warning writes no GuardRefusal row (assert through the same seam the existing tests use for the log; no live DB).
- the hook JSON for a warning carries `additionalContext` and NO `permissionDecision: deny`.
Existing Budget tests that assert a refusal on a cannot-inspect path change to assert the warning - list each one you
changed in the response, with the reason. No other existing test changes.

## Proof and hand-back
- The Budget test classes, then the full `Kor.Operations.Framework.Tests` ONCE, then `kor testdiff` against a base run
  you make at cbca5420 (failing by name before and after). Use `set -o pipefail` or do not pipe a dotnet command.
- Hand back `docs/codex/CODEX-BUDGET-WARN-RESPONSE.md`: commits A/B/C; each case red-then-green; the suite and
  testdiff lines; every existing test you changed; and, in its own section, what this covers, what it does not, and
  one same-class fault it would still miss (office rule 11). Start from: the guard still cannot see a Budget write
  made by Python SqlClient code, dynamic SQL or a stored procedure - and now says nothing at all for those, while an
  unreadable .sql file gets only a warning a session may ignore.
