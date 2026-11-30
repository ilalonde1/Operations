# CODEX-COORDINATOR-TEMP-LEAK - a sibling checkout round 3 refuses is refused under TEMP too

Worktree: `C:\VIsual Studio Projects\Operations-temp-leak`, branch `temp-leak` at Operations develop 40d8ff9b.
Work ONLY in this worktree. Commit there normally (the git hooks run; their own capture writes are allowed); do not
push, do not install, do not change settings or hooks; database: the tests' own rolled-back writes only. **Do not run
the full test suite** (the coordinator runs it alone afterwards); run the CoordinatorRole test classes by `--filter`.
About 30 minutes.

## Why (board row 8602)
Found 29 Nov 23:4x in the row 2196 check (docs/codex/CODEX-RED-TESTS-WORKTREE-RESPONSE.md, "Round 2", "TEMP finding"):
the coordinator-role guard refuses removal of a dirty, unpushed, untracked or cloned `<Repo>-<suffix>` sibling
checkout in a scratch folder, but ALLOWS the same removal when the folder sits under system TEMP: in
`CoordinatorRoleGuard.cs` ~138, `IsRemoval(program) && Resolve(...) is { } path && CleanupRoot(path)` is false for
those states, so the loop falls to `Target(target, "shell write")` (~196-199), where `AllowedPath` (~204-211) accepts
anything under `TempRoots()` (or a declared output directory, ~199). Red control in that response: 33 mismatches over
all 11 refusing states, e.g. `rm -rf '<TEMP>/kor-role-<guid>/Repo-dirty'` -> `Refuse = False`.

The approved rule is `docs/codex/CODEX-COORDINATOR-ROLE-3.md` 1(b) (Ian "Round 3 then ship", record #139554): a
`<Repo>-<suffix>` sibling root may be removed ONLY when empty, or a pruned worktree holding only ignored build output,
or a live worktree that is clean with HEAD on a remote-tracking ref; a clone is never cleanup. Its scope is SIBLING
ROOTS (`MainSibling(path)` not null, CoordinatorRoleGuard.Paths.cs ~55-67). On 29 Nov a broader version (refuse any
path that is its own repository root) was rejected as reaching past that rule - do NOT do that.

## The change
1. In the removal branch (~138): when the resolved target IS an existing DIRECTORY that is a sibling root
   (`Directory.Exists(path)` and `MainSibling(path)` not null - `MainSibling` checks only the name and a neighbouring
   `<prefix>/.git`, so a plain FILE such as `Repo-notes.txt` beside a `Repo` checkout also matches it and must stay
   judged as at base; add that case) and `CleanupRoot(path)` is false, refuse right there with rule name `checkout removal` and the path - BEFORE the
   TEMP / scratch / declared-output allowances can allow it. Nothing else changes: a non-sibling path (a throwaway
   `git init` folder, a plain temp folder) is judged exactly as at 40d8ff9b.
2. Header (office rule 11): covers / does not cover - at least: removing the PARENT folder that holds a sibling
   checkout, or a subfolder of one, under TEMP is still judged by the TEMP allowance; MOVING a dirty sibling checkout under TEMP (`mv <TEMP>/Repo-dirty
   <TEMP>/x`, the Moves branch ~142-149) is still allowed; a symlink or a program that
   deletes by itself; and one same-class fault still missed.

## Cases first (commit A, red at base), then the change (B), then the response (C)
Use the existing sandbox (`CoordinatorRoleRound3Sandbox`) and the round-2 test
`CoordinatorRoleRound2Tests.SiblingCleanupMatchesApprovedRound3Rule` (its `systemTemp: true` case today selects only
the 4 states that conform). Extend the TEMP location to all 15 states with the same expectations as the scratch
location (refusing states -> REFUSE, published / relative-pointer / empty / pruned-build-only -> ALLOW), in all three
command forms it already uses. Red at base: the 11 refusing states allowed under TEMP. Also: a `git init` folder under
TEMP that is not a `<Repo>-<suffix>` sibling -> removal ALLOWED as at base (no new refusal), and the same for a plain
temp folder.

## Proof and hand-back
- Filter `FullyQualifiedName~CoordinatorRole`: totals before and after (pipefail if piped); the new rule-name literal
  in the built DLL (UTF-16, `tools/verify_built_strings.py`).
- `git diff --stat 40d8ff9b..HEAD`.
- Hand back `docs/codex/CODEX-COORDINATOR-TEMP-LEAK-RESPONSE.md`: commits, the state x location decision table after,
  totals, the header text.
