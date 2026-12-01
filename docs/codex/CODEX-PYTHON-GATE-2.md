# CODEX-PYTHON-GATE-2 - fix round: the shared-resolver test

Same worktree, branch and limits as CODEX-PYTHON-GATE.md (`C:\VIsual Studio Projects\Operations-python-gate`, branch
`python-gate`, now at d992cd2d). Commit here; no push, no install, no settings change, no database write of your own,
**do not run the full test suite**. About 15 minutes. This is the ONE fix round for item 7.

## What the coordinator's second reader found
Full suite on your build: one failure only in the new run, failing again alone:
`WorktreeModuleTests.EveryKnownGuardRepoWriterUsesTheSharedResolver(file: "Program.Enforce.cs", sites: 3)` -
`Expected: 3, Actual: 2` (`Kor.Operations.Framework.Tests/WorktreeModuleTests.cs:229`, method at :235). Your commit
0a77b19f deleted one `var repo =` site in Program.Enforce.cs (old lines 152-153), because the guard now resolves the repo
itself (`DrafterPythonGuard.cs:139-141`: `Git.RepositoryFiles` -> `Git.ModuleOf(checkout.Top)` -> `EnrollCheck.Repos`).
Your filter (`~.DrafterPython|~.Enforce`) did not include WorktreeModuleTests. Everything else passed (6 of 6 held-back
cases, 103/103 filtered, +19.3 ms).

## The fix
Keep the test's purpose (row 2240: every GuardRefusal.Repo writer resolves through the shared resolver, never a worktree
leaf): change the Program.Enforce.cs expectation to the true count, AND add `("Enforce/DrafterPythonGuard.cs", 1)` (or
the test's equivalent form) so the guard's own `Git.ModuleOf` site is counted - read how the test counts sites first and
make the new row match that rule; if the guard's site is written in a form the test cannot count, say so and add a
direct assertion that the Refusal's repo comes from `Git.ModuleOf`. No production change unless the test shows a real
non-shared writer.

The real check for row 2240: a new `.py` inside a worktree whose leaf differs from its module (the `WorktreeModuleRepos`
fixture at WorktreeModuleTests.cs ~:256 already builds `KOR.Drafter-etabs`) must give a Refusal whose module reads
`KOR.Drafter`, never `KOR.Drafter-etabs`. Add that case; show it red by pointing the guard at the leaf name temporarily
(or say why it cannot be shown red), then restore.

## Proof and hand-back
- Red first for any new assertion (say which and how); then run `WorktreeModule*`, `DrafterPython*` and `Enforce*` in
  Release, no pipe; totals.
- Append "## Round 2" to `docs/codex/CODEX-PYTHON-GATE-RESPONSE.md` (the change with file:line, commits, totals). Commit.
