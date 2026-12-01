# CODEX-PLAN-STEPS-AT-START-2 - the one fix round: no git process per plan (board row 2072)

Worktree: `C:\VIsual Studio Projects\Operations-plan-steps`, branch `plan-steps` at c2b40c11 (your round 1: A 1b904bcb,
B c82411c0, C c2b40c11). Work ONLY in this worktree. Commit there; do not push, do not install kor, do not change
settings or hooks, do not write any database (SELECT only). About 15 minutes. Do NOT run the full test suite.

## Why
Round 1 is right in what it prints (the real reset plan: steps 2, 3, 5, 8 - 4 of 8) and failed its own timing gate,
as you reported: one plan adds 0.32 s to the board part of every session start. The cost is the git process -
`Git.Exec(..., "show", "HEAD:<path>")`, one per plan file - plus `Git.TopLevelFast`. A session start is already over
its time budget (`StartLiveTests.LiveFrameworksStartIsWithinTwiceItsStepZeroBudget` is red on base).

## The change - ONE thing
Read the plan file from the WORKING TREE, with a plain file read, and start no git process for a plan:
1. Replace round 1's `ReadHead` with a plain read: the repo's top folder from `Git.RepositoryFiles(dir)?.Top` (NOT
   `Git.TopLevelFast`, whose fallback starts git; `Program.Start.cs` 313 already finds the repo for the same folder -
   pass that in if it is simpler), then `File.ReadAllText` as UTF-8 behind a size check.
2. The path check stays EXACTLY round 1's (your line 70: a rooted path or any `..` is refused with `expected a
   repo-relative path#heading`). Add no second path rule.
3. A file over 1 MB is `!! PLAN NOT READ ... (file too large)`. Every reason loses its "at HEAD": `file missing`,
   `heading not found`, `no numbered steps` (your lines 76 and 94 too). The `git timed out` reason goes away with the
   process; a folder that is not in a repo says so.
4. Everything else of round 1 stays exactly as it is: the section and step grammar, the one row query in the board's
   read transaction, the line's text, the cache name, the refusals of the option, the byte-identical board without
   `--plan`.
This is a deliberate change of the round-1 brief's rule 2 (it said: read at HEAD). The trade is stated on purpose: a
plan edited and not yet committed is now what the start lists. Say so in the "does not cover" section, and add: a
junction or symlink inside the repo can point outside it and is followed.

## Cases first (commit A2), then the change (commit B2), then the response (commit C2)
- change round 1's throwaway-repo case: the plan committed, then edited in the working tree without a commit -> the
  EDITED text is what is read (red in A2, green in B2);
- round 1's rooted-path and `..` refusals stay green and unchanged;
- a file over 1 MB -> its line; a missing file -> `(file missing)`; no reason holds the words "at HEAD";
- a case that fails if any git process is started for a plan (use whatever seam round 1's tests already have for
  `Git.Exec`; if there is none, assert it through the timing below and say so);
- every other round-1 case stays green unchanged; list any you had to touch, with the reason.

## Proof and hand-back
- Run the same scoped test selection as round 1, at c2b40c11 and after. `set -o pipefail` or do not pipe dotnet.
- Timing, the same way as round 1 (20 fresh processes per group, fresh cache folder each, this worktree's build):
  no plan; one plan (`docs/RESET-PLAN.md#Steps, in order` with `--dir "C:/VIsual Studio Projects/Framework"`); two
  plans (add `docs/HANDOVER.md#IAN'S PLAN`). Report the three medians and the increments. The gate is 0.15 s for
  one plan. If it still fails, say so plainly, say where the time goes (measure the row query alone), and stop.
- Append a `## Round 2` section to `docs/codex/CODEX-PLAN-STEPS-AT-START-RESPONSE.md`: commits A2/B2/C2, cases
  red-then-green, test counts, the timing table, the two lines printed for the two real plans, and the updated
  covers / does not cover / still misses.
