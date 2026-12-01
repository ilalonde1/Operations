# CODEX-KOR-WHOLE-CUT - kor whole refuses only on its proven part; the rest stays in the code, switched off

Worktree: `C:\VIsual Studio Projects\Operations-kor-whole-cut`, branch `kor-whole-cut` at Operations develop 7713e44b.
Work ONLY in this worktree. Commit there; do not push, do not install kor, do not change settings or hooks, do not
write any database (SELECT only). Expected size: one enforcement option, one filter in one function, tests.
About 30 minutes.

## Why (Ian 29 Nov, record #142140: "cut kor whole down to its proven part")
After nine narrowing rounds kor whole still refuses wrongly. All 295 of its refusals to date
(`oversight.GuardRefusal`, Guard 'kor-whole'): 14 judged right, 46 judged wrong, 235 unjudged. On 29 Nov it refused one
board write three times over a plan reviewer's sentence and a test count, and each attempt to open a flag added flags.
The part judged right again and again is narrow: ONE named record read CUT (head / tail / cut), then a board close or
a message - 8 of the 14 right ones (11713-11715, 11717, 12293, 12412-12414). Everything else it does reads free text
for counts and phrases ("N failed", "not checked", "out of scope"), and free text keeps fooling it.

## What exists - change it in place, delete nothing
- `Kor.Operations.Framework/Whole/WholeGate.cs` (1,562 lines). `Decide(door)` (line 1398) calls `Judge(door)`
  (line 1414), which adds the rule codes: W2 (a flag explained away, about line 1433), W4 (a whole-of-Y claim on a cut
  output, 1453), W3 (the expensive step or a board close while a flag is unopened, 1464), W1 (flags not accounted for
  at a door, 1482), and returns `string.Join("+", rules)` at 1492.
- The proven flag: the round 6.2 hole made at lines 1172-1178 - `new WholeGate.Reading($"record {record.Name} read cut
  (...)", 1, 0, "record read cut", true)` on a `Flag` whose `Record` is set. It is cleared by an uncut read of the same
  record, as today.
- Tests: `Kor.Operations.Framework.Tests/WholeGate*.cs`, seven files, 140 [Fact]/[Theory] methods.

## The change
1. Add an enforcement choice that is PASSED IN, never a mutable static (xUnit runs classes in parallel; a static here
   is a shared-state flake): e.g. `enum WholeEnforcement { CutRecordOnly, All }` given to the ledger/gate where it is
   constructed, default `CutRecordOnly` at every production call site.
2. Under `CutRecordOnly`, `Judge` refuses ONLY for cut-record holes (a predicate on the flag: `Record` set and its
   reading the "record read cut" one - make that a named constant or bool, not a repeated string):
   - W1 at any accounting door: only unaccounted cut-record holes count.
   - W3: only on a board CLOSE (`door.Close`), only for open cut-record holes. `door.Step` (the expensive step) never
     refuses.
   - W2 and W4 never refuse.
   The refusal text lists only those holes and asks only for them. Every other flag is still collected, renewed and
   discharged exactly as today - it simply cannot refuse and is not named in a refusal.
3. Under `All`, behaviour is byte-for-byte today's.
4. The CLI: `kor whole` (hook and `--replay`) takes `--enforce all|cut-record` (default cut-record) so the two can be
   replayed side by side. Nothing else about the hook's input, output shape or logging changes; a refusal still logs
   one GuardRefusal row as today; an allow logs nothing.
5. Line references corrected (review 4115): `Decide` is at WholeGate.cs:1403 and `Judge` at :1416. The LIVE path is
   `kor context --hook`: the gate runs inside it (`WholeRefusal` -> `WholeDecide`, the comment at
   Program.Whole.cs:9-13), and the `WholeLedger` is built at Program.Whole.cs:57. That call site gets the default
   `CutRecordOnly`; add a CLI-level case showing `kor context --hook` allows a count-flag board close and refuses a
   cut-record board close with no flag given. `--enforce` is accepted wherever the ledger is built from the CLI.
6. No flag-collection code, regex or rule is deleted. This is a switch, so a rule can be turned back on when real
   refusals judge it right.

## Cases first (commit A), then the change (commit B), then the response (commit C)
Commit A alone, red at 7713e44b (say how many are red). New file `WholeGateCutTests.cs`, built with the existing test
helpers, all under `CutRecordOnly`:
- still REFUSED: a record read cut then a board close (W3); the same then a reply and a message (W1); refusal text
  names the record and nothing else; an uncut read of that record then the close -> allowed. Build one from the real
  row 12293 (read `oversight.GuardRefusal` Id 12293 and its session transcript for the command shape).
- now ALLOWED, each also asserted REFUSED under `All` (so the case proves the switch, not a broken setup): a check
  output "47 failed" then a board close; "117 of 119 passed" then a reply; a reviewer's sentence "Not checked whether
  X" then a board close; a flag explained away as noise (W2); a whole-of-Y range claim on a cut output (W4); an open
  count flag then the expensive step (`door.Step`); a count flag then `kor record`.
- mixed: a count flag AND a cut-record hole open, then a board close -> refused, the text names ONLY the record.
- re-printing a flagged output several times under `CutRecordOnly` never produces a refusal (the 29 Nov self-feeding).
Existing tests: the 140 methods prove the parked logic. Change them ONLY by passing `All` explicitly where the gate is
constructed (a shared helper if they have one), so they stay green with no assertion changed. List how many call sites
you touched. If an existing test cannot be kept green that way, stop and say which and why.

## Proof and hand-back
- The WholeGate test classes, then the full `Kor.Operations.Framework.Tests` ONCE with a trx, then `kor testdiff`
  against a base run at 7713e44b. The database must be REACHABLE for both runs: a live base is 47 failed results,
  44 failing names. Use `set -o pipefail` or do not pipe a dotnet command.
- Replay, both ways: `kor whole --replay` on three real transcripts of your choice from
  `C:\Users\ilalonde\.claude\projects` that hold kor-whole refusals (pick them from GuardRefusal sessions), once with
  `--enforce all` and once with the default; give a table per session: refusals under all, refusals under cut-record,
  and for each one that remains, the record it names. Put the literal `--replay` on the command line of any script
  that prints refusal text.
- Hand back `docs/codex/CODEX-KOR-WHOLE-CUT-RESPONSE.md`: commits A/B/C; each case red-then-green; suite and testdiff
  lines; the replay tables; and, in its own section, what the gate still covers, what it no longer refuses, and the
  real catches this gives up. Start from the six judged-right refusals that become ALLOW: 11719, 11823 (a review's
  "not checked" at a reply), 11740, 11834 (a real count deficit at a reply), 12415, 12416 (a "Not checked" before a
  board close) - name each and what stops that fault now, or that nothing does.
