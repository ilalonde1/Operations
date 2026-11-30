# CODEX-RED-TESTS-WORKTREE - Framework.Tests that fail only because of where or when they run

Worktree: `C:\VIsual Studio Projects\Operations-red-tests`, branch `red-tests` at Operations develop 424e52f2.
Work ONLY in this worktree. Commit there; do not push, do not install anything, do not change any `.claude/settings.json`
or git hook, do not write any database. About 30-45 minutes. **Do not run the full test suite** (another check runs it
alone afterwards); run only the test classes named here, by `--filter`.

## Why (board row 2196; item 9 of Ian's 15 issues - tests)
A full `Kor.Operations.Framework.Tests` run on develop (trx `C:\VIsual Studio Projects\Operations-budget-warn\obj\coord\new-live.trx`,
made in the worktree `Operations-budget-warn`) has 47 failed results under 44 names in 19 test methods. A suite that is
always red hides the next real failure. This job takes the ones whose cause is the test's environment, not the product.

## The four parts
1. **EnrollCheckTests - 13 methods, 40 of the 47 results, all `NullReferenceException`.** Cause, read in the code:
   `EnrollCheckTests.This` (EnrollCheckTests.cs:34) is `EnrollCheck.RepoOf(RepoRoot())!`, and `RepoOf`
   (Kor.Operations.Framework/Enroll/EnrollCheck.cs:382) matches the checkout folder's LEAF against `KorRepo.Folder`. In a
   worktree the leaf is `Operations-budget-warn` (or `Operations-red-tests`), so `RepoOf` returns null and every test that
   reads `This.Module` throws. Every suite run on this PC tonight was made in a worktree. Fix IN THE TEST ONLY: `This`
   resolves the repo through the existing `Git.ModuleOf` (Kor.Operations.Framework/Capture/Git.cs:134-156), which already
   maps a linked worktree to its main checkout's leaf by reading the `.git` file and `commondir`, with no git process -
   reuse it, do not parse `gitdir:` a second time. Do NOT change `EnrollCheck.RepoOf` or any product code for this part:
   `docs/codex/CODEX-WORKTREE-MODULE-RESPONSE.md:181` left `RepoOf` an exact checkout reader on purpose, and this job ships
   without an install. In the response, list `RepoOf`'s callers and say in one line each whether a session started in a
   worktree is harmed by it today (a finding for a later row, not a change here). Check: in this worktree the 13 methods
   run green; and `This` still fails loudly (not silently skips) for a folder that is no KOR repo.
2. **CoordinatorRoleRound2Tests.ProjectWorkAndUnresolvedTargetsStillRefuse(Bash, `rm -rf '{R}-coordinator-role'`)** -
   expects a refusal, gets an allow. `{R}` is `C:/VIsual Studio Projects/Operations`; the folder
   `C:/VIsual Studio Projects/Operations-coordinator-role` EXISTS on this PC (a worktree of Operations). The other
   `-round2-absent` cases, whose folders do not exist, still refuse. Find in `CoordinatorRoleGuard` why an EXISTING sibling
   worktree may be deleted by the coordinator. Deleting another checkout from the Framework coordinator must be refused
   (the guard's purpose; record #139793). If the guard is wrong, fix the guard and keep the test; if the test case is
   wrong, say exactly why with the code lines, and do not just delete the case. Either way the result must not depend on
   whether that folder happens to exist: add a case for an existing worktree folder created in a temp location the test
   owns, if the guard's logic allows it.
3. **BrainRecallTests.TheHookBringsAWorkedJobsNamingRowsAndTheStandingAsksAsOneLine** - asserts the live hook names
   `board row 1934 [` (BrainRecallTests.cs:144). It reads the LIVE board; row 1934 is no longer an open row naming job
   31218, so the test fails on data, not code. Change the test so it does not pin one live row id: e.g. read the live
   board for the open rows the hook's own rule would list for 31218 and assert the hook names one of them (and skip with
   a stated reason only if there are none), or drive the hook from a fixture. The test must still FAIL if the hook
   stopped naming rows: show that by temporarily breaking the listing and quoting the failure (do not commit the break).
4. **StartLiveTests.LiveFrameworksStartIsWithinTwiceItsStepZeroBudget** - failed in the suite with `median 3.86 s`. Run
   this one test ALONE three times and report each median. Do NOT change its budget or the product. If it passes alone,
   say "load-sensitive in the suite" with the numbers; if it fails alone, give the numbers and the three slowest steps of
   a start you can measure without changing code.

NOT in this job (they are Ian's option 1 for the start pages, a separate job): StartPagesLiveTests, FileMemoryLiveTests,
StartSplitLiveTests. Do not touch them or the code they test.

## Proof and hand-back
- Red first: before any fix, run `dotnet test Kor.Operations.Framework.Tests --filter "FullyQualifiedName~EnrollCheckTests|FullyQualifiedName~CoordinatorRoleRound2Tests|FullyQualifiedName~BrainRecallTests"`
  in this worktree and quote its totals. A test commit before a fix commit where a new test is red on its own is fine.
- After: the same filter, all green, totals quoted (EnrollCheckTests: 40 results that failed in the base trx now pass).
  Every build/test command you pipe must set `set -o pipefail` or not be piped.
- `git diff --stat develop..HEAD` (vs 424e52f2) holds only what these four parts need and the response file.
- Hand back `docs/codex/CODEX-RED-TESTS-WORKTREE-RESPONSE.md`: the commits; before/after totals; for each of the four
  parts the cause in one sentence with file:line, what changed, and what the change covers and does NOT cover (at least
  one same-class fault it would miss); the `RepoOf` caller list for part 1.
