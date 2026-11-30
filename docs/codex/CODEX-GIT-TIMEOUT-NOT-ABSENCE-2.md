# CODEX-GIT-TIMEOUT-NOT-ABSENCE-2 - fix round: keep Git.TopLevel(dir)'s contract for the callers the audit did not cover

Same worktree, branch and limits as CODEX-GIT-TIMEOUT-NOT-ABSENCE.md (`Operations-git-timeout`, `git-timeout`, now at
0f9ad751): commit normally, no push, no install, no settings change, no database write of your own, **do not run the
full test suite** (the coordinator's full run of round 1 is in `obj/coord/gt-live.trx` / `obj/gt-live.log` when it
finishes - read its failures, if any, before you start). This is the ONE fix round. About 40 minutes.

## What the coordinator's check found (review rows 4187-4190 approved, with these MINORs judged real)
1. `Git.TopLevel(dir)` (one argument, Git.cs ~120) used to return null on ANY git failure. It now THROWS
   `CouldNotCheck` unless stderr is one of two exact English strings. Its callers that the audit did not list (it
   audited `Git.Run` callers only) never expected a throw: `GitCapture.cs:38` and `:69` (the capture hooks - a hook
   must never fail because git did; Git.cs's own header says so), `Freshness.cs:66` and `:115` (session start, every
   repo; `:115` builds a message inside a string with no try), `RepoLocator.Find` `:19`/`:26` via `TopLevelFast`,
   `EnrollCheck.WorktreeModule` `:74`, `Program.Enroll` `:23`. Also, an exact stderr match is fragile (a git with
   another message wording or language, "parent up to mount point", etc. turns a real non-repo into a throw).
2. `RepoLocator`'s header still says "anything else is null"; `EnrollCheck.HooksDir` (~340) is `string?` but can no
   longer return null, and a real non-repo now gets "could not check" instead of "no git hooks folder (not a git repo)".
3. `RecordStoreGitTests.MalformedSuccessIsUnknown` (~106-113) never asserts `fault.Hits > 0`.
4. The response lists `Git.Run` callers (15 of 33) but not `Git.TopLevel`'s, though its contract changed.

## The change
1. Restore `Git.TopLevel(dir)` (one argument) and `TopLevelFast` to the base contract: a string or null, never a
   throw. Put the three-way answer in a separately named method (e.g. `TopLevelChecked(dir, path, rev)`) and call it
   ONLY from the places that would otherwise write or print an absence claim - `RecordStore.At`/`Verify` and any other
   caller your round-1 table changed for that reason. List `TopLevel`/`TopLevelFast` callers X of Y with which form
   each now uses and why.
2. Non-repo detection in the checked form: treat git's "not a git repository" answer as absence by a robust test
   (exit 128 AND stderr CONTAINS "not a git repository", case-insensitive, or the directory has no `.git` up its
   parent chain), not two exact strings; anything else is unknown. Keep "this operation must be run in a work tree".
3. Fix 2 and 3 above (header wording; `HooksDir` back to returning the old finding for a real non-repo; the missing
   `Hits > 0` assert).
4. Cases (red first where they are new): a real non-repo folder (a temp folder with no `.git`) through `GitCapture`,
   `Freshness`, `RepoLocator.Find`, `EnrollCheck.HooksDir` -> the same result as at base 07c8c6cf (null / skip /
   the old finding), no exception; a forced timeout on `TopLevel(dir)` -> null as at base (no throw); a forced timeout
   on `TopLevelChecked` -> could-not-check; a non-repo with a different stderr wording (injected) -> checked form says
   absent, not unknown.

## Proof and hand-back
- The filtered classes (the round-1 filter plus `FreshnessTests`, the capture tests (`Capture*Tests`, `GitCapture*`),
  `EnrollCheckTests`, `StartStateTests`): totals before and after. No piped build/test without pipefail.
- `git diff --stat 07c8c6cf..HEAD` and `git diff 07c8c6cf..HEAD -- Kor.Operations.Framework/Capture/GitCapture.cs
  Kor.Operations.Framework/Records/Freshness.cs Kor.Operations.Framework/Records/RepoLocator.cs` (expected empty or
  comment-only - say).
- Append "Round 2" to the response: commits, the TopLevel caller table, totals, covers / does not cover.
