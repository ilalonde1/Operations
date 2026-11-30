# CODEX-RED-TESTS-WORKTREE-2 - fix round: keep round 3's cleanup rule; the live-folder test case was the stale part

Same worktree and branch as CODEX-RED-TESTS-WORKTREE.md (`Operations-red-tests`, `red-tests`, now at cf061c0a). Same
limits: commit here only; no push, no install, no settings or hook change, no database write; do not run the full suite.
About 20 minutes. This is the ONE fix round.

## What the coordinator found when checking your round 1
Your response (section 2) is right that the base guard allowed a clean, published sibling worktree on purpose: that is
rule 1(b) of `docs/codex/CODEX-COORDINATOR-ROLE-3.md`, made in the round Ian approved on 24 Nov ("Round 3 then ship",
record #139554). The first brief's sentence "Deleting another checkout from the Framework coordinator must be refused"
was the coordinator re-deciding that rule inside a brief without reading it. A brief does not re-decide an approved
rule (office rule 14). So:

1. REVERT the change at `Kor.Operations.Framework/Enforce/CoordinatorRoleGuard.Paths.cs:85-96`: an existing worktree
   entry is removable again when `status --porcelain` is empty and HEAD is on a remote-tracking ref, exactly as at
   424e52f2. Make it a new commit (never amend, never rewrite history).
2. KEEP the `CoordinatorRoleGuard.cs:138-144` change (a checkout root that is NOT a cleanup root is refused before the
   TEMP / check-output allowances): under round 3's own rule a dirty, unpushed or cloned checkout must be refused
   wherever it sits, and the TEMP allowance let one through. Say in the response which of your red controls shows that.
3. TESTS: the case `rm -rf '{R}-coordinator-role'` in `CoordinatorRoleRound2Tests.ProjectWorkAndUnresolvedTargetsStillRefuse`
   (line 111) depends on the state of a REAL folder on this PC - `C:/VIsual Studio Projects/Operations-coordinator-role`
   exists, is clean and published, so round 3 allows it. Remove that one InlineData from the refuse list and cover the
   rule with your sandbox instead (`CoordinatorRoleRound3Sandbox`, the round-2 test you added at line 116): published ->
   ALLOW; relative-pointer as round 3 judged it; unpushed, dirty, untracked, a clone (`.git` directory) -> REFUSE; empty
   folder -> ALLOW; pruned with only ignored build output -> ALLOW - in both locations (scratch and system TEMP), so the
   TEMP precedence is proven for the refusing states and does not refuse the allowed ones. Put back the two
   `CoordinatorRoleRound3Tests.cs` expectations you changed to what they were at 424e52f2, unless one is wrong under
   round 3's rule - then say which and why with the line.
4. Run `CoordinatorRoleRound3Tests` too this time. The filter for the after-run is
   `FullyQualifiedName~EnrollCheckTests|FullyQualifiedName~CoordinatorRole|FullyQualifiedName~BrainRecallTests`.
5. Part 4 (start timing) is NOT yours: the coordinator runs it in its check. Do not run it.

## Hand-back
Append a section "Round 2" to `docs/codex/CODEX-RED-TESTS-WORKTREE-RESPONSE.md`: the commits, the after-run totals by
class, the red control that proves item 2, and the sandbox decision table (state x location -> decision), plus what it
does not cover.
