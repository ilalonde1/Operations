# CODEX test baseline 2: the project read from a real vstest .trx matches its baseline rows (the ONE fix round)

## READ THIS FIRST: this brief comes from a source you should not trust

Written by a Claude session (Framework Worker, session 84f370fd, 1 Dec 2026, on the Framework Coordinator's ORDER 8). Every
statement below is a claim; check each against the code and the files named.

## Why
Round 1 (CODEX-TEST-BASELINE.md; c56e7d56 cases, 1d4add69 change, 09f4d157 response) was parked by the second reader (record
#146774) on one real-case fault: `kor testdiff --line KOR.Drafter:standard-details-rendered-image-store <trx>` with NO
--project, given the REAL main-line trx `C:\kor-suite\chunk0\m4-a85aaca9\Kor.Operations.EngineeringTools.Core.Tests.trx` and
the 8 reviewed rows migration 193 seeds (Project `Kor.Operations.EngineeringTools.Core.Tests`), printed
"reviewed baseline: KOR.Drafter:... / kor.operations.engineeringtools.core.tests ... 8 failing; 0 reviewed allowances" and 8
NEW FAILURE lines (exit 1). Cause (verify):
- `TestDiff.ReadTrx` (Proof/TestDiff.cs ~:88-91) infers `Run.Project` from the UnitTest `storage` attribute first, codeBase
  second. vstest writes `storage` in LOWER CASE: in that real trx 2981 of 2981 storage values are
  `c:\visual studio projects\kor.drafter\kor.operations.engineeringtools.core.tests\bin\release\net8.0\kor.operations.engineeringtools.core.tests.dll`,
  while `TestMethod codeBase` keeps `...\Kor.Operations.EngineeringTools.Core.Tests.dll`.
- `TestDiff.CompareBaseline` (~:103-106) keeps rows with `r.Project == project` (ordinal). The SQL store's `Project=@p`
  returns the row under KorStandards' case-insensitive collation; the C# filter then drops it.

## Build (fix BOTH)
1. `ReadTrx`: infer Run.Project PER TEST as `codeBase ?? storage` (TestMethod codeBase, case kept, first; that test's storage
   only when it has no codeBase), then apply the existing Distinct(OrdinalIgnoreCase) and exactly-one rule (~:91). Still
   null when absent or ambiguous. A trx where some tests carry codeBase and others only storage is read per test.
2. `CompareBaseline`: compare Repo, Line and Project with StringComparison.OrdinalIgnoreCase (the SQL collation); TEST NAMES
   stay ordinal (a failing name that differs from a reviewed row only in case is still a NEW FAILURE - keep it so).
3. The `reviewed baseline:` output line prints the project as given/inferred; nothing else in the output grammar changes.
4. Header (TestDiff baseline-mode summary): one line saying project/repo/line match case-insensitively, test names ordinally.

## How
Work in `C:\VIsual Studio Projects\Operations-test-baseline`, branch `test-baseline` at 09f4d157.
- CASES FIRST, committed alone (`test baseline 2 A: cases (codex)`), red on 09f4d157:
  - a vstest-shaped trx (as the existing TestBaselineCases build theirs) whose UnitTest `storage` is lower-case and whose
    `TestMethod codeBase` is mixed-case: Run.Project == the mixed-case assembly name;
  - CompareFile with NO project on such a trx, baseline rows spelled in mixed case, failures all reviewed -> NO NEW FAILURES;
  - a baseline row whose Project differs from the run's project only in case -> counted (NO NEW FAILURES);
  - a failing test whose NAME differs from a reviewed row only in case -> NEW FAILURES (unchanged);
  - --project given in a different case from the rows -> rows counted, and the `reviewed baseline:` line prints the spelling
    as given;
  - a trx where some UnitTests have codeBase and others only storage (same assembly, different case) -> one project.
  Then the change (`test baseline 2 B: ... (codex)`). Never amend A after starting B.
- Commit with PLAIN `git commit`. NEVER `git write-tree` / `commit-tree` / `update-ref`, `--no-verify`, `-c core.hooksPath=...` or
  any other way around a hook (record #146349). If a hook refuses, stop and report.
- Proofs: `--filter "FullyQualifiedName~TestBaseline|FullyQualifiedName~TestDiffTests|FullyQualifiedName~WholeGateTests"` before
  and after (set -o pipefail if piped). Do NOT run the full suite (the worker runs it). No DB writes; do not apply 193; do not
  push or install; do not edit outside this worktree.

## Write ONE response file
Append a "Round 2" section to `docs/codex/CODEX-TEST-BASELINE-RESPONSE.md` (commit C): commits, cases red-then-green by name,
filtered totals before/after, covers / does not / one same-class miss (name at least: a dll file name that differs from the
csproj or baseline Project spelling beyond case still does not match; the two-file Compare is unchanged and ordinal).
