# Red tests in a worktree — response

Worktree: `C:\VIsual Studio Projects\Operations-red-tests`, branch `red-tests`. Parts 1–3 are fixed;
part 4 is pending the database-write clarification below. No full suite, push, install, settings edit,
hook-file edit, or database write was performed.

Goal: remove the three environment-dependent failures and classify the start timing failure. Done when:
the requested filtered tests pass, the two negative controls fail, and three isolated timing medians
are recorded. Budget in the brief: about 30–45 minutes, these named test classes only.

## Commits and scope

- `15bef62f` — test-only worktree enrollment resolution, owned-worktree deletion regression and guard
  correction, fixture-driven job recall with process-wide index access serialized.
- `bb8c13a9` — make checkout-root refusal precede the general TEMP/output allowance; run the
  owned-worktree regression both inside the worktree's scratch directory and under system TEMP.
- This response is committed separately after the fixes.

The starting HEAD was `dbf87f52`, with two brief-only commits (`94198cc7`, `dbf87f52`) after `424e52f2`.
The local `develop` ref was already `7713e44b`, not `424e52f2`. I ran the literal requested
`git diff --stat develop..HEAD`; even before my changes it contained 39 files from branch divergence.
I did not rewrite either branch to hide that. The meaningful task comparisons are
`git diff --stat 424e52f2..HEAD` (includes the supplied brief) and
`git diff --stat dbf87f52..HEAD` (this session's changes).

Only the three target test files, the shared coordinator sandbox/expectations in
`CoordinatorRoleRound3Tests.cs`, the two `CoordinatorRoleGuard` files, and this response change.
`EnrollCheck.RepoOf`, `Git.ModuleOf`, recall product code, the timing test/budget, and the excluded
start-page/file-memory/split tests and their product code are unchanged.

The installed post-commit hook invokes `kor capture-git`, which writes to the database. Local commits
therefore use a command-scoped `-c core.hooksPath=obj/red-tests-proof/no-hooks` pointing at an empty
owned directory. No hook file or persistent repository setting was changed.

## Evidence

All builds/tests use Debug and the Framework test project. No build/test command is piped.
The before/after command is:

```powershell
dotnet test Kor.Operations.Framework.Tests -c Debug --filter "FullyQualifiedName~EnrollCheckTests|FullyQualifiedName~CoordinatorRoleRound2Tests|FullyQualifiedName~BrainRecallTests" --logger "trx;LogFileName=before.trx" --results-directory obj/red-tests-proof --nologo
```

The final invocation changes the TRX filename to `after-final.trx`. Raw evidence is in ignored
`obj/red-tests-proof/` in this worktree.

| Run | Passed | Failed | Skipped | Total |
|---|---:|---:|---:|---:|
| Before any fix, `before.trx` | 117 | 42 | 0 | 159 |
| New owned-worktree gate on original guard, `coordinator-red.trx` | 0 | 1 | 0 | 1 |
| Focused fixes, `fixes-targeted.trx` | 132 | 0 | 0 | 132 |
| Naming-row listing temporarily suppressed, `recall-mutation-red.trx` | 0 | 1 | 0 | 1 |
| Restored listing, requested filter, `after.trx` | 162 | 0 | 0 | 162 |
| TEMP regression before precedence fix, `coordinator-temp-red.trx` | 1 | 1 | 0 | 2 |
| Final requested filter, `after-final.trx` | 163 | 0 | 0 | 163 |

Baseline breakdown: EnrollCheck 14 passed / 40 failed (54 total), CoordinatorRoleRound2 73 / 1
(74 total), BrainRecall 30 / 1 (31 total). The 40 enrollment failures are exactly 13 distinct
methods. The final filter adds two unknown-folder cases and two owned-worktree locations. Final
class totals are EnrollCheck 56/56, CoordinatorRoleRound2 76/76, BrainRecall 31/31.

Only the named classes were run. `CoordinatorRoleRound3Tests` itself was not run; its two obsolete
allow expectations were corrected, and all 15 cleanup states in its shared sandbox were exercised
by the new Round2 test in three shell/path forms and two locations (90 decisions).

`git diff --check` passed. `tools/verify_built_strings.py` verified the test DLL contains
`No enrolled KOR repo` and `kor-recall-job-fixture-`, and the Framework DLL contains `checkout removal`.

## 1. Enrollment

Cause: the base `EnrollCheckTests.cs:34` dereferenced `EnrollCheck.RepoOf(RepoRoot())!`, while
`Kor.Operations.Framework/Enroll/EnrollCheck.cs:382` matches only the checkout leaf; the worktree
leaf is `Operations-red-tests`, not an enrolled folder.

Change: `EnrollCheckTests.cs:34–61` resolves the identity with the existing `Git.ModuleOf`, matches
`EnrollCheck.Repos`, and asserts with the directory/module in the failure message. No second
`gitdir:` parser and no product change. Two owned unknown-folder cases, with and without Git,
assert that resolution throws an assertion rather than returning null or skipping.

Covers: this real linked worktree, all 40 formerly failing results across the 13 methods, and loud
failure for unknown repository names. Does not cover corrupt or unreadable worktree metadata;
for example, a damaged `commondir` can still prevent enrollment identity resolution. It also does
not repair the production enrollment command's exact-leaf behavior.

`RepoOf` caller census (`rg -n -F 'RepoOf' --glob '*.cs'`, before and after):

- **Test caller, base `EnrollCheckTests.cs:34`:** harmed tests launched in a worktree (40 null-reference
  failures); replaced here with the `Git.ModuleOf` lookup, so this caller is gone.
- **Production caller, `Kor.Operations.Framework.Cli/Program.Enroll.cs:41`, `EnrollCheckVerb`:** still
  harmed for an ordinary enrollment call from a differently named worktree; it throws the “not one
  of the KOR repos” error, and hook mode reports `COULD NOT CHECK` instead of checking enrollment.
  `--all` bypasses this caller and inspects named siblings. This is a later-row finding, unchanged here.

There were two call sites at baseline and one after; the remaining `EnrollCheck.cs:382` occurrence
is the declaration, not another caller.

## 2. Coordinator checkout deletion

Cause: base `CoordinatorRoleGuard.Paths.cs:88–96` deliberately allowed a live sibling worktree when
Git status was clean and a remote-tracking ref contained HEAD; the general TEMP allowance could
also allow that checkout after the cleanup exception was removed.

This was the earlier round-3 brief's explicit rule (`CODEX-COORDINATOR-ROLE-3.md:17–25`), not a
misparsed command. The current brief supersedes that rule: another checkout is project work even
when clean/published. The original `{R}-coordinator-role` refusal case is retained.

Change: `CoordinatorRoleGuard.Paths.cs:88` refuses an existing worktree entry; empty sibling folders
and already-pruned, ignored build-only remnants retain their cleanup exception.
`CoordinatorRoleGuard.cs:138–144` refuses checkout-root removal before the TEMP/output allowances.
`CoordinatorRoleRound2Tests.cs:116` exercises the real sandbox in the worktree's scratch location
and system TEMP; the shared fixture creates local-only worktrees/remotes and verifies every cleanup
target stays under its owned root. Shell deletion strings are judged, never executed.

Both red controls reported:

```text
published / Bash: Decision { Refuse = False, Rule = coordinator work or check, Target = C:/VIsual Studio Projects/Framework }
```

Covers: published/relative-pointer/unpushed/dirty/untracked worktrees, clones, malformed/pruned
metadata, empty/ordinary/missing siblings, and retained pruned-build cleanup; quoted Bash, MSYS
paths, and PowerShell. Does not establish full shell semantics or filesystem-race safety. A custom
program or symlink deleting the checkout can still evade this literal-path guard. No real checkout
was deleted, and this change is not installed.

## 3. Job recall

Cause: base `BrainRecallTests.cs:144` required live `board row 1934 [` although the row was no longer
in the hook's eligible naming list; baseline output failed precisely on that substring.

Change: `BrainRecallTests.cs:142` saves a three-row local recall index and invokes the real hook using
`KOR_RECALL_INDEX`: one naming row for each of jobs 31218 and 31180, plus one standing ask. It checks
the right row, absence of the other job/standing row, the exact standing count, once-per-session
suppression, and the second job's own row. Word-ranking postings cannot accidentally supply the
expected listing. The environment is restored in `finally`; the class joins the existing serialized
collection because this variable is process-wide (also used by its pre-existing rebuild test).

Mutation proof: temporarily removed only the naming-row append at
`Kor.Operations.Framework/Recall/JobAsks.cs:108`, leaving the header intact, rebuilt and ran only
this test. It failed:

```text
Assert.Contains() Failure: Sub-string not found
Not found: "board row 1 ["
Failed: 1, Passed: 0, Skipped: 0, Total: 1
```

The append was restored before the green filter; `JobAsks.cs` has no committed diff.

Covers the fixture-to-index-file-to-hook listing and session ledger. Does not cover SQL index
construction or live board eligibility: a SQL predicate that omits an eligible open row would be
missed by this fixture. The other live BrainRecall tests still run; no data was seeded or changed.

## 4. Start timing — clarification pending

The provided suite evidence reports median 3.86 s; I have not reproduced it or classified it as
load-sensitive. The unchanged test at `StartTests.cs:690` takes five samples, calls
`ModuleState.Load` at line 702, and asserts median < 2.82 s at line 709.

The requested test conflicts with “do not write any database”: `ModuleState.cs:138–140` calls
`Record`, which calls `Freshness.Write` at line 202 and may record query checks. Its
`BrainDb.OpenRolledBack()` prevents commits but still executes SQL writes. I asked whether this
specific test's rolled-back writes are authorized and continued parts 1–3. No reply has arrived yet.
The test, budget, and start product code are unchanged. Three isolated medians and, if needed,
slow-step measurements remain outstanding; no read-only substitute is presented as that test.

Coverage limit even once authorized: an isolated five-sample median tests that run's latency, not
suite interference, cold-start tails, or page correctness. It could miss a slowdown that occurs
only while another test holds locks. Existing `StartTrace` (`KOR_START_TRACE`) can measure steps
without changing code if an isolated run fails.

## Process notes

Prior-art searches covered `docs/codex/`, `tools/`, Framework enrollment/recall/guard code and its
tests. Reused `Git.ModuleOf`, `CoordinatorRoleRound3Sandbox`, `BrainRecall.Save`, `KOR_RECALL_INDEX`,
the existing serialized collection, and `tools/verify_built_strings.py`; no new production tool.
One session, no delegated agents, zero full-suite runs. Checks caught the reported failures and
the TEMP precedence gap; no new user-reported implementation fault. Token/dollar cost is not
available from this workspace. The timing permission conflict is the one pending user decision.
