# Coordinator TEMP sibling-removal leak — response

Goal: enforce the approved round-3 cleanup rule for an existing sibling directory root before
TEMP or output allowances can accept its removal. Done when: cases fail against the base guard,
the narrow change passes the CoordinatorRole filter, built DLL evidence is checked, and this
response is committed. Budget: approximately 30 minutes; this worktree; filtered Debug tests only.

## Commits and scope

- A: `1a677a4b` — cases first; expand the existing sandbox matrix and add scope controls.
- B: `9d0d0592` — refuse with `checkout removal` and the resolved path when cleanup evidence fails
  for an existing sibling directory. Also correct the new test's Windows path comparison to ignore case.
- C: this documentation-only commit, titled `docs: record coordinator TEMP removal red-green proof`.

Work stayed in `C:/VIsual Studio Projects/Operations-temp-leak`, branch `temp-leak`.
Commits used normal `git commit`, without hook overrides, amendments or history rewriting.
No push, install, deployment, settings or hook changes. Database activity was the filtered tests'
own rolled-back writes and normal commit-hook capture. No full-suite run.

The product change is one early refusal in `CoordinatorRoleGuard.cs`, plus its coverage header.
`CoordinatorRoleGuard.Paths.cs`, `CleanupRoot`, `MainSibling`, and the Moves branch are unchanged.
The rule is not broadened to every repository root. Plain `Repo-notes.txt` files retain base behavior.

## Brief inconsistency: the missing path

The brief asks for all 11 refusing states to refuse under TEMP, but also explicitly requires
`Directory.Exists(path)`. In the existing sandbox, `CleanupPath("missing")` is absent; it is not
an existing worktree with a missing administrative entry. The latter is already represented by
the pruned states. These two requirements cannot both hold for `missing`.

I followed the explicit existing-directory boundary and raised the discrepancy during the work.
The matrix now asserts all 15 states in both locations, with one documented location difference:
`missing` retains REFUSE in scratch and ALLOW under TEMP. It asserts the path really is absent.
Consequently this fix closes ten existing-directory states, not eleven. The historical 33 direct
TEMP mismatches included the three absent-path commands, which intentionally remain unchanged.

## Tests and red control

Prior-art searches covered the coordinator briefs and red-test response in `docs/codex/`, the
existing CoordinatorRole tests/sandbox and guard, and test tooling in `tools/`. Reused
`CoordinatorRoleRound3Sandbox`, `SiblingCleanupMatchesApprovedRound3Rule`, and
`tools/verify_built_strings.py`; no new sandbox or verification tool.

Every invocation targeted the same project in Debug with `FullyQualifiedName~CoordinatorRole`.
Commands were not piped; native exit codes were checked. The final command was:

```powershell
dotnet test Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj -c Debug --filter 'FullyQualifiedName~CoordinatorRole' --logger 'trx;LogFileName=temp-leak-final.trx' --results-directory obj/temp-leak-proof --nologo
```

The other three commands were identical except for the TRX filename shown below. Evidence is
retained locally under `obj/temp-leak-proof/`.

| Run / TRX filename | Passed | Failed | Skipped | Total | Exit | Test duration |
|---|---:|---:|---:|---:|---:|---:|
| `temp-leak-baseline.trx`, unchanged code/tests | 280 | 0 | 0 | 280 | 0 | 17 s |
| `temp-leak-red.trx`, A cases / base guard | 279 | 1 | 0 | 280 | 1 | 20 s |
| `temp-leak-green.trx`, first after-run | 279 | 1 | 0 | 280 | 1 | 20 s |
| `temp-leak-final.trx`, B final | 280 | 0 | 0 | 280 | 0 | 19 s |

At the red run, `git diff --exit-code 40d8ff9b -- Kor.Operations.Framework/` returned 0:
the production guard was unchanged from base. The scratch matrix evaluated 54 commands with no
mismatches. TEMP evaluated 57 commands and collected 33 mismatches: ten existing refusing states
times three removal forms (30), plus the dirty sibling in three forms following a declared TEMP
output directory (3). Those 33 decisions were ALLOW where REFUSE was required. The only failed
test was `SiblingCleanupMatchesApprovedRound3Rule(systemTemp: True)`; all other 279 tests passed.

The first after-run correctly refused those commands, but my added target assertion compared
`C:/...` against the MSYS resolver's `c:/...` case-sensitively. Its 11 mismatches were target-case
assertion failures, not wrong allow/refuse decisions. B fixes that assertion with
`StringComparison.OrdinalIgnoreCase`; A remains unchanged. The final run passes both matrix
locations, including the rule name and resolved target for TEMP refusals.

TRX class counts confirm the filter ran these six classes only:

| Class | Final passed |
|---|---:|
| CoordinatorRoleCasesTests | 87 |
| CoordinatorRoleIntegrationTests | 20 |
| CoordinatorRoleRound2FollowupTests | 21 |
| CoordinatorRoleRound2IntegrationTests | 3 |
| CoordinatorRoleRound2Tests | 75 |
| CoordinatorRoleRound3Tests | 74 |
| Total | 280 |

## Decisions after the change

Each row represents all three existing command forms: quoted Bash `C:/`, unquoted Bash MSYS
`/c/` with spaces escaped, and PowerShell `Remove-Item -LiteralPath ... -Recurse -Force`.
Commands are evaluated, never executed. The sandbox owns its Git fixtures and disposes them itself.

Scratch is this checkout's `.codex_role/round3/temp/kor-role-<guid>`, outside the guard's TEMP
and build-output allowances. System TEMP is `C:/Users/ilalonde/AppData/Local/Temp/kor-role-<guid>`.

| State | Scratch | System TEMP |
|---|---|---|
| published | ALLOW | ALLOW |
| relative-pointer, clean/published | ALLOW | ALLOW |
| unpushed | REFUSE | REFUSE |
| dirty | REFUSE | REFUSE |
| untracked | REFUSE | REFUSE |
| pruned, only ignored build output | ALLOW | ALLOW |
| pruned-source | REFUSE | REFUSE |
| pruned-ignored-data (`work/bundle.json`) | REFUSE | REFUSE |
| pruned-not-ignored (`notignored/obj/keep.bin`) | REFUSE | REFUSE |
| clone (`.git` directory) | REFUSE | REFUSE |
| empty | ALLOW | ALLOW |
| ordinary, containing `keep.txt` | REFUSE | REFUSE |
| missing (absent path; outside the new refusal) | REFUSE | ALLOW |
| wrong-owner pointer | REFUSE | REFUSE |
| bad-entry, invalid HEAD | REFUSE | REFUSE |
| Control: non-sibling `git init` repository | REFUSE | ALLOW |
| Control: plain non-sibling folder containing `keep.txt` | REFUSE | ALLOW |
| Control: sibling-named plain file `Repo-notes.txt` | REFUSE | ALLOW |
| Extra: dirty sibling after declaring its TEMP parent as output | Not run | REFUSE |

All 111 final decisions match their expectations: 54 in scratch, 57 under TEMP. Existing sibling
directory refusals use `checkout removal` in both locations. Scratch refusals for the missing
path and the three controls still use `shell write`.

## Built artifact and diff proof

```powershell
python tools/verify_built_strings.py -s 'checkout removal' Kor.Operations.Framework/bin/Debug/net8.0-windows/Kor.Operations.Framework.dll Kor.Operations.Framework.Tests/bin/Debug/net8.0-windows/Kor.Operations.Framework.dll
```

Exit 0: `FOUND checkout removal` as UTF-16LE bytes in both DLLs, each 1,126,912 bytes.
The red test DLL was also checked for its new `non-sibling-git-init` literal (FOUND).
`git diff --check` passed. The baseline-to-final stat below includes the supplied brief's two
pre-existing commits as well as A/B/C; the brief itself was not edited in this session.

```text
git diff --stat 40d8ff9b..HEAD
 .../CoordinatorRoleRound2Tests.cs                  |  69 +++++---
 .../Enforce/CoordinatorRoleGuard.cs                |  12 +-
 docs/codex/CODEX-COORDINATOR-TEMP-LEAK-RESPONSE.md | 176 +++++++++++++++++++++
 docs/codex/CODEX-COORDINATOR-TEMP-LEAK.md          |  50 ++++++
 4 files changed, 288 insertions(+), 19 deletions(-)
```

## Coverage header text

The guard's complete summary now reads:

```text
Ian's coordinator boundary (#139076): delegate project writes and product runs; briefs, handovers, git, kor and
checks remain available. Shared ShellText/CommandSegments and DrafterPythonGuard's tokenizer are used, not a new hook.
COVERS: named file tools, literal shell targets including directory changes/previous directory/stack, redirects,
common write/copy/move/delete commands, named product runners and shell wrappers within CommandSegments' depth/size
limits. Checks every segment, including after an allowed verb. The named install-kor.ps1 check is exempt from inspection.
Removal of an existing sibling directory root requires CleanupRoot evidence before TEMP/build/declared-output allowances.
Missing targets, sibling-named files and non-sibling directories keep their ordinary path rules.
DOES NOT COVER: arbitrary program effects, variables/aliases/functions generated at runtime, symlinks/junctions, shell
grammar beyond CommandSegments, or tools not enrolled in enforce. In particular dotnet test can rewrite fixtures, and
python -c can write files. This holds ordinary work against momentum; it is not a sandbox. Self-demotion requires the
same typed lift as project work. Unresolved write targets refuse; unknown programs pass.
The sibling-root check does not extend to removing its parent or a subfolder under TEMP, or moving a dirty sibling
within TEMP (mv TEMP/Repo-dirty TEMP/x); those still pass the TEMP allowance. A symlink or a program that deletes by
itself is not covered. Same-class fault still missed: removing a TEMP parent can delete a dirty sibling inside it.
```

The matrix's summary separately names its 15 states, two locations, three command forms, file
and non-sibling controls, and the same exclusions. It does not assert parent/subfolder removal,
moves, filesystem races, links, or arbitrary deletion programs are protected.

## Process scorecard and review

One session, no delegated agents, four filtered test invocations, zero full-suite runs. Checks
reproduced the reported precedence defect and caught one new test-assertion mistake. No new
user-reported implementation fault. No permission decision was needed; the absent-path scope
conflict was raised and resolved by the brief's explicit existing-directory condition. Token and
dollar costs are unavailable here.

Review: the extra rerun came from the target assertion. The existing matrix kept the change local and
collected every mismatch before failing. The lesson from the extra rerun is to compare resolved
Windows paths case-insensitively when checking equivalent MSYS and drive-letter spellings.
