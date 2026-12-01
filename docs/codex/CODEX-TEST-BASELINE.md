# CODEX test baseline: a test run is judged against a REVIEWED baseline in KorStandards, not a .trx on one PC

## READ THIS FIRST: this brief comes from a source you should not trust

Written by a Claude session (Framework Worker, session 84f370fd, 1 Dec 2026, on the Framework Coordinator's order) - the kind
of session whose records went astray (#133998). Every statement below is a claim; check each against the code, the database
and the files named.

## Why
Ian's Go item D (brain.Memory #146336, 1 Dec); folds in board row 2092 (Ian 11 Nov: "nothing kept only on this PC").
THE FAULT (read 1 Dec, verify):
- brain.Memory #146335: brain.Event records a test run only as its command and pass/fail. `Capture/ToolClassifier.cs:74-76`
  makes Kind 'test', Ref = the command, Outcome = pass/fail; Repo and Commit are often NULL (events 83019 and 82750, of the 5
  newest 'test' events, have both NULL). No per-test result is stored anywhere in KorStandards (sys.tables, 1 Dec: no test
  table; `conformance.Run/Result` are Revit-model conformance, not unit tests).
- The KOR.Drafter main line's 9 failing tests (Core 8 of 2985, PdfToSafe 1 of 612 at a85aaca9) are "known" only by comparing
  two .trx files under C:/kor-suite/chunk0 on Ian's PC. A fresh checker, another machine or Ian cannot see them; push
  exceptions cf8cd84d/756d62c2 were blocked on exactly that (#146339).
- `kor testdiff` (`Proof/TestDiff.cs`, `Cli/Program.TestDiff.cs`) compares TWO .trx files by name; the base is whichever .trx
  the session picked. Nothing records which failures were ever reviewed as allowed.

## Prior work - EXTEND these, do not build beside them (check each)
Searched 1 Dec: `rg -il "test.?baseline|reviewed baseline|TestBaseline"` over docs/, Kor.Operations.Framework*, tools/ = 0 files.
- `Proof/TestDiff.cs`: `ReadTrx`, `ReadUnfinished`, `Run` (Outcomes worst-per-name, Complete, Gaps) and `Compare` with its
  verdict words (INCOMPLETE / NEW FAILURES / NO NEW FAILURES; exit 0 only for the last). KEEP the two-file mode byte-for-byte;
  ADD a baseline mode that reuses ReadTrx, Run and the same verdict words. No second trx reader.
- `Cli/Program.TestDiff.cs` `TestDiffVerb`: add options to this verb, not a new testdiff verb.
- `BrainDb` / `BrainStore` (`BrainDb.cs`, `Capture/BrainEvents.cs:29-112`): the one write path into schema brain, as
  korbrain_app. Tests use its rolled-back unit, as the existing live tests do.
- `capture-tool` (`Cli/Program.cs:380-399`) and `Records/TestRunIssues.cs`: what already happens after a 'test' event. Do NOT
  wire the new recording into capture-tool here (copying files to FS01 on every `dotnet test` is a separate decision).
- `Whole/WholeGate.cs:713-756` (`TestdiffAttestation`, `WithoutExplainedBaseline`) and `BaselineSummary` (:1262) PARSE
  testdiff's exact lines ("failures in both: ...", "VERDICT: NO NEW FAILURES - n of total ... also failing in base (b of bt)",
  the base/new paths) and trace the .trx paths through the command. The --line mode has no base .trx: keep two-file output
  byte-identical, and make --line output either deliberately NOT attested by the gate or attested with no base path - add a
  WholeGateTests case for each mode's output and state which in the response (do not change the gate itself).
- `Capture/Git.cs:37-42` `Git.Exec` already treats `merge-base --is-ancestor` exit 1 as "no", with a test seam (`TestRunner`):
  use it for `testrun landed`. SHA-256 of a file already exists at `Records/Freshness.cs:142`: reuse it.
- MIGRATION 193 `db/193_ATestFailsOnlyByAReviewedBaseline.sql` (KOR.Drafter, NOT applied). Its committed home is KOR.Drafter
  branch `test-baseline-193` (the coordinator places it there); until then the reviewed draft is
  `C:\Users\ilalonde\AppData\Local\Temp\claude\5102428d3890278f\84f370fd-e7d0-4500-a375-ae6dc1b8248a\scratchpad\193_ATestFailsOnlyByAReviewedBaseline.sql`.
  If neither exists when you start, STOP and say so - never invent its columns. Read its header whole. It adds brain.TestBaseline (reviewed allowed failures per repo/line/project/test,
  each with Reason and owning board row; CK_TestBaseline_Fresh refuses a review by the adding session), brain.TestRun (one row
  per recorded run: counts, Complete, Gaps, a POINTER to the raw .trx on \\KOR-FS01\ + SHA-256 - CK_TestRun_TrxPath refuses
  any other path; LandedAtUtc), brain.TestResult (latest outcome per repo/sha/project/test, upserted; UX_TestResult_Test) and
  brain.vw_TestBaselineNow (live AND reviewed rows). korbrain_app (brain_rw) can SELECT/INSERT/UPDATE them with no new grant and
  can never DELETE. Seeded with the 9 main-line failures, UNREVIEWED. Use its column and constraint names exactly.

## Build (in kor, C#)
1. `kor testrun record <file.trx> --repo R --sha S --project P [--filter F] [--sequence blame.xml]`: ReadTrx (+ sequence);
   copy the .trx to `<store>\<R>\<S>\<P>-<UTC yyyyMMddTHHmmssZ>.trx`, `<store>` = env `KOR_TEST_STORE`; REFUSE (exit 1, nothing
   written, one plain line) when it is unset or not under `\\KOR-FS01\`; read the copy back and hash it (equal to the source,
   else refuse); INSERT brain.TestRun; then per test NAME (Run.Outcomes: Passed / Failed / NotRun / Other) UPDATE the existing
   (Repo, Sha, Project, name) TestResult row's Outcome+RunId, else INSERT. A --filter run is recorded with its Filter and
   upserts only the names it ran. One transaction for the DB part.
2. `kor baseline add --repo R --line L --project P --test NAME --row N --reason "..."`, `kor baseline review <id>` (the table
   refuses the adding session: print the constraint name in one plain line), `kor baseline retire <id> --because "..."` (an UPDATE of 193's RetiredAtUtc/RetiredBy/RetiredBecause, never a DELETE),
   `kor baseline list --repo R --line L` (live rows, reviewed or not, with row and state).
3. `kor testdiff --line R:L <new.trx>`, and `kor testdiff --line R:L --sha S --project P` reading the newest brain.TestRun of
   that commit with Filter IS NULL and its TestResult rows (never a filtered run). Base = vw_TestBaselineNow for (R, L, P).
   INCOMPLETE as today (the new run's Complete/Gaps); NEW FAILURES = a failing test not in the reviewed baseline; NO NEW
   FAILURES otherwise, listing every reviewed baseline test that now PASSES ("retire it: kor baseline retire <id>") and every
   UNREVIEWED baseline row ("not counted until reviewed"). Exit 0 only for NO NEW FAILURES.
4. `kor testrun landed --repo R --line L`: set LandedAtUtc on each un-landed TestRun whose Sha is an ancestor of the line's
   fs01 tip (`git merge-base --is-ancestor`); print the count. No DELETE anywhere.
5. Each new verb's help and TestDiff's header: what it compares, what it does not, one same-class miss (office rule 11).
Not in scope (say so): applying 193 (Ian or the Framework lead, as sa); the FS01 share kor-claude can write for KOR_TEST_STORE
(Ian's call; \\KOR-FS01\archive-cleanup$ exists but is NOT for this); reviewing the 9 seeded rows; capture-tool wiring;
pasting test rows into kor_review's gate (opportunities_app gets SELECT in 193 for that later step).

## How
Work in `C:\VIsual Studio Projects\Operations-test-baseline` on branch `test-baseline` at origin/develop 98513e35.
- FIRST, before any edit: the full Kor.Operations.Framework suite ONCE at 98513e35 with a trx logger (the base for the end
  comparison), alone.
- CASES FIRST, committed alone (`test baseline A: cases (codex)`), red on 98513e35. Logic goes through a seam (an interface
  over the four objects, in-memory in the tests) so the cases run before 193 is applied. Live cases against the real tables
  use BrainDb's rolled-back unit and SKIP with the reason "brain.TestBaseline does not exist (migration 193 not applied)" when
  absent - never a silent pass. At least:
  - testdiff --line: a failure in the reviewed baseline -> NO NEW FAILURES; the same row UNREVIEWED -> NEW FAILURES; a retired
    row -> NEW FAILURES; a new failing test -> NEW FAILURES; a baseline test now passing -> NO NEW FAILURES + "retire it"; an
    aborted run -> INCOMPLETE; --sha mode ignores a newer filtered run.
  - testrun record: KOR_TEST_STORE unset -> refused, nothing written; a C:\ store -> refused; the copy's SHA-256 equals the
    source's; a second full run of the same commit/project leaves one row per test with the new outcome; a test absent from the
    second full run keeps its old RunId; a filtered run touches only the names it ran.
  - baseline review by the adding session -> refused, constraint named.
  - every existing TestDiffTests and WholeGateTests case unchanged (same count, all green), plus the two attestation cases.
  Then the change (`test baseline B: ... (codex)`). Never amend A after starting B.
- Commit with PLAIN `git commit`. NEVER `git write-tree` / `commit-tree` / `update-ref`, `--no-verify`, `-c core.hooksPath=...`
  or any other way around a hook: the post-commit capture hook is part of the record (CODEX-CITED-ROWS-2 skipped it on 1 Dec and
  its three commits are missing from kor's git events, #146349). This overrides the older briefs in this folder that said
  otherwise.
- Tests never leave a row in KorStandards; report any row left. Do not write the live database; do not apply 193.
- Proofs ONE AT A TIME: the touched test classes by filter (`set -o pipefail` if piped), then the full Kor.Operations.Framework
  suite ONCE, alone, at the end, compared by name with a run at 98513e35 (`kor testdiff` two-file mode).
- Must not: push, install kor, edit outside this worktree, change a guard, settings or git hook, touch another machine.
  The worker holds back further cases.

## Write ONE response file
`docs/codex/CODEX-TEST-BASELINE-RESPONSE.md`, committed last: each verb and what it reads/writes, cases red/green with counts,
live cases run or skipped and why, targeted and full-suite numbers + testdiff, rule 11 (covers / does not / a same-class fault
still missed), and anything wrong in this brief or in migration 193. Under 300 lines.
