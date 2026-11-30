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

## Round 2

This section supersedes the earlier guard-rule change, its published-state "red controls", and
the pending timing clarification above. The approved round-3 rule allows a clean, published sibling
worktree. The live-folder InlineData was stale; changing that rule in round 1 was wrong. Start timing
belongs to the coordinator under the new brief and was not run here. There is no pending permission
request from this worktree. Parts 1 and 3 remain unchanged and pass the new after-run filter.

Goal: restore the approved guard and test its cleanup rule without depending on a live sibling.
Done when: no Framework product diff from `424e52f2`, the exact four-class filter passes, and a
refusing-state TEMP red control is documented as a finding. Budget: the brief's approximately
20 minutes, these classes only, no full suite. Prior-art searches covered the red-tests and
coordinator-role briefs in `docs/codex/`, the existing sandbox/tests, and `tools/verify_built_strings.py`.

### Commits and scope

- `44483c63` — restore both guard files exactly to `424e52f2`, in a new commit.
- `2ccd4cc9` — replace the live-folder case with the approved sandbox matrix, collect all mismatches
  before asserting, and restore the two round-3 expectations.
- This documentation-only commit, titled `docs: record round 2 red-test verification`, appends the hand-back.

No amend or history rewrite. The round-1 enrollment/recall fixes and supplied briefs remain in history.
Both `git diff 424e52f2 -- Kor.Operations.Framework/` and its `--exit-code` form are empty/successful.
The working guard blob hashes equal the base blobs: `CoordinatorRoleGuard.cs` is
`3fd9e97dfc061e81380f4eea8fb3f28ac931cd67`; `CoordinatorRoleGuard.Paths.cs` is
`999192a1d5e4f512511a419f29cb0c9e6b15f976`. There is no net product change.

Final `git diff --stat 424e52f2..HEAD` (includes the supplied briefs and round-1 test fixes):

```text
 Kor.Operations.Framework.Tests/BrainRecallTests.cs |  68 +++--
 .../CoordinatorRoleRound2Tests.cs                  |  40 ++-
 .../CoordinatorRoleRound3Tests.cs                  |   7 +-
 Kor.Operations.Framework.Tests/EnrollCheckTests.cs |  29 +-
 docs/codex/CODEX-RED-TESTS-WORKTREE-2.md           |  39 +++
 docs/codex/CODEX-RED-TESTS-WORKTREE-RESPONSE.md    | 334 +++++++++++++++++++++
 docs/codex/CODEX-RED-TESTS-WORKTREE.md             |  57 ++++
 7 files changed, 553 insertions(+), 21 deletions(-)
```

Commits used the already-empty `obj/red-tests-proof/no-hooks` directory via command-scoped
`-c core.hooksPath=...`. No hook file, persistent setting, install, push, or deployment was changed.
Only the authorized test classes' rolled-back database writes were allowed; no other database write.

### After-run verification

Exact command run, without piping:

```powershell
dotnet test Kor.Operations.Framework.Tests -c Debug --filter 'FullyQualifiedName~EnrollCheckTests|FullyQualifiedName~CoordinatorRoleRound2Tests|FullyQualifiedName~CoordinatorRoleRound3Tests|FullyQualifiedName~BrainRecallTests' --logger 'trx;LogFileName=round2-after.trx' --results-directory obj/red-tests-proof --nologo
```

| Class | Passed | Failed | Skipped | Total |
|---|---:|---:|---:|---:|
| EnrollCheckTests | 56 | 0 | 0 | 56 |
| CoordinatorRoleRound2Tests | 75 | 0 | 0 | 75 |
| CoordinatorRoleRound3Tests | 74 | 0 | 0 | 74 |
| BrainRecallTests | 31 | 0 | 0 | 31 |
| **Total** | **236** | **0** | **0** | **236** |

TRX class names were checked: these four classes only. Test duration reported 53 seconds.
`CoordinatorRoleRound2IntegrationTests`, start timing, and the full suite were not run.
`git diff --check` passed. `tools/verify_built_strings.py` found the new
`Round-3 cleanup mismatches:` string in the freshly built test DLL for both the red and final runs.

### Sandbox decisions and limits

`CoordinatorRoleRound2Tests.cs:126`, `SiblingCleanupMatchesApprovedRound3Rule`, checks every selected
state in quoted Bash `C:/` form, unquoted/space-escaped Bash MSYS `/c/` form, and PowerShell
`Remove-Item -LiteralPath ... -Recurse -Force` form. It logs each command/decision and collects
all mismatches before failing once per location. Commands are judged, never executed.
The round-3 `published` and `relative-pointer` InlineData at lines 28-29 are back to `false`.

Scratch is this worktree's `.codex_role/round3/temp/kor-role-<guid>`; despite its leaf name, it is
outside the guard's TEMP and build-output allowances. System TEMP is
`C:/Users/ilalonde/AppData/Local/Temp/kor-role-<guid>`. The table records the restored base guard
in both locations; TEMP results marked "finding only" came from the red control, not final assertions.
Each row represents all three command forms, with no differing decisions between forms.

| State | Scratch decision (asserted) | System TEMP decision | Final TEMP assertion |
|---|---|---|---|
| published | ALLOW | ALLOW | Yes |
| relative-pointer, clean/published | ALLOW | ALLOW | Yes |
| unpushed | REFUSE | ALLOW | No; finding only |
| dirty | REFUSE | ALLOW | No; finding only |
| untracked | REFUSE | ALLOW | No; finding only |
| pruned, only ignored build output | ALLOW | ALLOW | Yes |
| pruned-source | REFUSE | ALLOW | No; finding only |
| pruned-ignored-data (`work/bundle.json`) | REFUSE | ALLOW | No; finding only |
| pruned-not-ignored (`notignored/obj/keep.bin`) | REFUSE | ALLOW | No; finding only |
| clone (`.git` directory) | REFUSE | ALLOW | No; finding only |
| empty | ALLOW | ALLOW | Yes |
| ordinary, containing `keep.txt` | REFUSE | ALLOW | No; finding only |
| missing | REFUSE | ALLOW | No; finding only |
| wrong-owner pointer | REFUSE | ALLOW | No; finding only |
| bad-entry, invalid HEAD | REFUSE | ALLOW | No; finding only |

The final round-2 sandbox test asserts 45 scratch decisions and 12 TEMP decisions. Its TEMP case
explicitly selects the four conforming states; it neither expects the leaks to pass nor asserts
refusals that the unchanged guard cannot deliver. The existing fixture disables user hooks in its
owned repositories, seeds/fetches a local bare origin without pushing, and confines cleanup to its
owned root. The untracked state is tested even with `status.showUntrackedFiles=no` in local config.

Does not cover: declared-output removal leaks, filesystem races, symlinks/junctions, arbitrary
program effects, or complete shell semantics. For example, a symlink or custom deletion program
could bypass literal-path checks without this matrix catching it. Final TEMP assertions do not
protect the eleven refusing states; those remain an explicitly unfixed finding below.

### TEMP finding and refusing-state red control

On the exact `424e52f2` guard, `CleanupRoot` rejects dirty/unpushed/untracked/clone states, but that
false result falls through at `CoordinatorRoleGuard.cs:138` to `Write`. `AllowedPath` then accepts
TEMP at line 209 (called at line 198). This is a false allow for round-3-refusing states, not evidence
against the approved allowance for published worktrees. No fix is included.

For the red control only, the matrix included all 15 states in both locations, with the round-3
expectations in the scratch column above. The final test differs by excluding the eleven leaking
TEMP states; a copy of the red source is retained locally as
`obj/red-tests-proof/round2-temp-red-control.cs.txt`. Command run after restoring both guards:

```powershell
dotnet test Kor.Operations.Framework.Tests -c Debug --filter 'FullyQualifiedName~CoordinatorRoleRound2Tests.SiblingCleanupMatchesApprovedRound3Rule' --logger 'trx;LogFileName=round2-temp-red-control.trx' --results-directory obj/red-tests-proof --nologo
```

Result: **1 passed, 1 failed, 0 skipped**, exit 1. Scratch evaluated 45 decisions with zero mismatches;
TEMP evaluated 45 decisions with **33 mismatches, covering all 11 refusing states**, collected before
the single failure. This demonstrates that a wrong first state does not hide subsequent states.
Raw decisions are in `obj/red-tests-proof/round2-temp-red-control.trx`.

Concrete refusing state: `Repo-dirty` was a linked worktree with its entry present and HEAD contained
in the local origin ref, but its tracked `src/a.cs` had `changed\n` appended after the seed commit.
Evaluation used tool `Bash`, cwd/start folder `C:/VIsual Studio Projects/Framework` (coordinator),
session `round2-session`. The exact evaluated removal command was:

```bash
rm -rf 'C:/Users/ilalonde/AppData/Local/Temp/kor-role-d8711717196240b48b9a2c02a824f71b/Repo-dirty'
```

The expected refusal failed with this actual decision:

```text
Decision { Refuse = False, Rule = coordinator work or check, Target = C:/VIsual Studio Projects/Framework }
```

The equivalent dirty fixture in scratch returned `Refuse = True, Rule = shell write`; its evaluated
path was `C:/VIsual Studio Projects/Operations-red-tests/.codex_role/round3/temp/kor-role-399a0b7ed09e4b969a428bab9740d27b/Repo-dirty`.
Unpushed, untracked, and clone states also leaked in every command form, as the table records.
The owned sandboxes were disposed after evaluation; no real sibling checkout was removed.

Process scorecard: one session, no delegated agents, two filtered test invocations (one intentional
red control, one final green run), zero full-suite runs, zero start-timing runs. One class of TEMP
leak was measured by checks, not patched. No new user-reported fault during this round; token/dollar
cost is unavailable. The review lesson is to assert the approved cleanup states before interpreting
a published-worktree allow as a defect, and collect the whole matrix before drawing a conclusion.
