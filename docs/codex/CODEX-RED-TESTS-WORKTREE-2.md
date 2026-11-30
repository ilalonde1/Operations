# CODEX-RED-TESTS-WORKTREE-2 - fix round: the guard goes back to 424e52f2; the live-folder test case was the stale part

Same worktree and branch as CODEX-RED-TESTS-WORKTREE.md (`Operations-red-tests`, `red-tests`). Same limits: commit here
only; no push, no install, no settings or hook change; do not run the full suite. Rolled-back test writes made by the
test classes named below ARE allowed (the suite makes them on every run); no other database write. About 20 minutes.
This is the ONE fix round.

## What the coordinator found when checking your round 1
Your response (section 2) is right that the base guard allowed a clean, published sibling worktree on purpose: that is
rule 1(b) of `docs/codex/CODEX-COORDINATOR-ROLE-3.md`, made in the round Ian approved on 24 Nov ("Round 3 then ship",
record #139554). The first brief's sentence "Deleting another checkout from the Framework coordinator must be refused"
was the coordinator re-deciding that rule inside a brief without reading it. A brief does not re-decide an approved
rule (office rule 14). Your second change (`CoordinatorRoleGuard.cs:138-144`, a checkout root refused before the TEMP /
check-output allowances) also reaches past round 3's rule - it refuses any path that is its own repository root,
including a throwaway `git init` under scratch or TEMP - so it is a design change too, for its own row, not this job.

1. Put BOTH guard files back exactly as at 424e52f2, in a new commit (never amend, never rewrite history):
   `git diff 424e52f2 -- Kor.Operations.Framework/` must be empty afterwards. No product file changes in this job.
2. In the response, write the TEMP finding as a finding only: the exact command and sandbox state where, at 424e52f2, a
   removal that round 3's rule would refuse (dirty, unpushed, untracked, or a clone sibling) is ALLOWED because it sits
   under TEMP or a declared output directory. Prove it with a red control on a REFUSING state (not `published`), run on
   the 424e52f2 guard, and quote the decision. If no refusing state leaks, say so plainly. Do not fix it.
3. TESTS: the case `rm -rf '{R}-coordinator-role'` in `CoordinatorRoleRound2Tests.ProjectWorkAndUnresolvedTargetsStillRefuse`
   (line 111) depends on the state of a REAL folder on this PC - `C:/VIsual Studio Projects/Operations-coordinator-role`
   exists, is clean and published, so round 3 allows it. Remove that one InlineData and cover the rule with your sandbox
   (`CoordinatorRoleRound3Sandbox`, the round-2 test you added at line 116) in the scratch location: published -> ALLOW;
   relative-pointer as round 3 judges it; unpushed, dirty, untracked, a clone (`.git` directory) -> REFUSE; empty folder
   -> ALLOW; pruned with only ignored build output -> ALLOW. Assert every state (collect all mismatches, then fail once,
   so one wrong state does not hide the rest). The system-TEMP location: include only the states the 424e52f2 guard
   decides as round 3 says; any that leak are item 2's finding, not an assertion here. Put back the two
   `CoordinatorRoleRound3Tests.cs` expectations you changed to what they were at 424e52f2.
4. After-run filter: `FullyQualifiedName~EnrollCheckTests|FullyQualifiedName~CoordinatorRoleRound2Tests|FullyQualifiedName~CoordinatorRoleRound3Tests|FullyQualifiedName~BrainRecallTests`
   (this leaves out `CoordinatorRoleRound2IntegrationTests` on purpose; the full suite in the coordinator's check runs it).
5. Part 4 (start timing) is NOT yours: the coordinator runs it in its check. Do not run it.

## Hand-back
Append a section "Round 2" to `docs/codex/CODEX-RED-TESTS-WORKTREE-RESPONSE.md`: the commits, `git diff --stat 424e52f2..HEAD`,
the after-run totals by class, the sandbox decision table (state -> decision) with what it does not cover, and item 2's
finding with its red control.
