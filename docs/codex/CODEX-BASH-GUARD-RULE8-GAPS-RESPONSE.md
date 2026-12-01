# Bash guard rule 8 gaps: response

Implemented in commit `3dcaaaa50087a29401399e44faf2e4a6e40fd285` on `bash-guard-gaps`, in the requested worktree. This response is committed separately after the test change.

Only `preflight_cases()` changed. It now copies `GUARD` into a temporary `Operations/tools` directory with no sibling KOR.Drafter six-set file, supplies the existing `present` PDF fixtures and the same hermetic payload/environment as `verdict()`, and checks both the denial and its reason. The reason must contain the absent six-set path and contain no `.pdf`. An outer `finally` removes all four temporary folders with `shutil.rmtree(..., ignore_errors=True)`, including on setup/probe failures.

Searched the existing guard test for `preflight_cases`, `mkdtemp`, `TemporaryDirectory`, and `shutil`, and searched `docs/codex` for the bash guard brief and prior responses. The existing `verdict()` already sets `KOR_GUARD_PROCS` to an empty JSON process list, with isolated `LOCALAPPDATA` and an absent `KOR_GUARD_SLOT`. Finding 2 was already closed on 19 November; no change was needed there.

## Before and after

Command: `python -I tools/claude_bash_guard_test.py`.

Baseline rerun before editing, at starting HEAD `15f30d48`, exit 0:

```text
345 of 345 as expected
```

After the change, exit 0:

```text
ok   deny  deny  | full Core run, only the six-set file missing (fail closed)
346 of 346 as expected
```

These are Python guard tests: the `dotnet` strings are payloads passed to the guard, not executed builds/tests. No C# suite or full solution build/test was run.

## Mutation proof

Ran the entire `preflight_cases()` against a scratch mutant, with only the `except OSError` branch's `missing.append(SIX_SETS)` replaced by `pass`. The scratch layout includes a copy of the real six-set source file for the existing probes. The new probe then copies that same mutant into its own layout without the six-set file. Thus all old and new command probes execute the mutant. The scratch files were removed and were not committed.

Command (PowerShell, from the worktree):

```powershell
@'
import importlib.util
import shutil
import sys
import tempfile
from pathlib import Path

sys.dont_write_bytecode = True
repo = Path.cwd()
spec = importlib.util.spec_from_file_location("guard_tests", repo / "tools/claude_bash_guard_test.py")
suite = importlib.util.module_from_spec(spec)
spec.loader.exec_module(suite)
original_guard = Path(suite.GUARD)
source = original_guard.read_text(encoding="utf-8")
branch = "    except OSError:\n        missing.append(SIX_SETS)"
assert source.count(branch) == 1
six_relative = Path("KOR.Drafter/Kor.Operations.EngineeringTools.Core.Tests/Intake/SixSetsBuildAsBankedTests.cs")
with tempfile.TemporaryDirectory(prefix="rule8-mutation-", dir=repo) as folder:
    scratch = Path(folder)
    mutant = scratch / "Operations/tools/claude_bash_guard.py"
    mutant.parent.mkdir(parents=True)
    mutant.write_text(source.replace(branch, "    except OSError:\n        pass"), encoding="utf-8")
    six_fixture = scratch / six_relative
    six_fixture.parent.mkdir(parents=True)
    shutil.copyfile(original_guard.parents[2] / six_relative, six_fixture)
    suite.GUARD = str(mutant)
    rows = suite.preflight_cases()
    failed = [(label, expected, got) for label, expected, got in rows if got != expected]
    for label, expected, got in rows:
        mark = "ok  " if got == expected else "FAIL"
        print(f"{mark} {expected:5} {got:5} | {label}")
    assert len(rows) == 8
    assert failed == [("full Core run, only the six-set file missing (fail closed)", "deny", "allow")], failed
    print(f"{len(rows) - len(failed)} of {len(rows)} preflight cases as expected (mutant)")
suite.TEST_TEMP.cleanup()
sys.exit(1 if failed else 0)
'@ | python -I -
$mutationExit = $LASTEXITCODE
Write-Output "Mutation test exit: $mutationExit (expected 1)"
exit $mutationExit
```

Actual output, exit 1 as expected:

```text
ok   some  some  | six-set sources found in KOR.Drafter file: 6
ok   allow allow | full Core run, all inputs present (KOR.Drafter six-set file)
ok   deny  deny  | full Core run, mirror empty
ok   deny  deny  | SixSets filter, mirror empty
ok   allow allow | fast filter, mirror empty
ok   deny  deny  | App engineering suite, unfiltered
ok   allow allow | App engineering suite, filtered
FAIL deny  allow | full Core run, only the six-set file missing (fail closed)
7 of 8 preflight cases as expected (mutant)
Mutation test exit: 1 (expected 1)
```

The two old mirror-empty denial probes still pass with the fail-closed append removed: missing STICK PDFs suffice to deny. The new case fails on that mutation alone.

## Temporary folder count

Counted immediate child directories matching `%TEMP%\tmp*`, the default `mkdtemp()` naming pattern used by all four preflight folders. The count includes pre-existing folders; no existing folders were removed. This surrounded the after-change Python test run reported above.

Command:

```powershell
$guardFoldersBefore = @(Get-ChildItem -LiteralPath $env:TEMP -Directory -Filter 'tmp*' -Force -ErrorAction Stop).Count
Write-Output "TEMP tmp* folders before: $guardFoldersBefore"
$guardOutput = python -I tools/claude_bash_guard_test.py
$guardExit = $LASTEXITCODE
$guardOutput | Select-String -Pattern 'FAIL|only the six-set|of .* as expected'
$guardFoldersAfter = @(Get-ChildItem -LiteralPath $env:TEMP -Directory -Filter 'tmp*' -Force -ErrorAction Stop).Count
Write-Output "TEMP tmp* folders after: $guardFoldersAfter"
Write-Output "Guard test exit: $guardExit"
if ($guardFoldersAfter -gt $guardFoldersBefore) { throw 'TEMP tmp* folder count grew' }
exit $guardExit
```

Count/exit lines, exit 0:

```text
TEMP tmp* folders before: 3407
TEMP tmp* folders after: 3407
Guard test exit: 0
```

## Coverage and scope

The new case proves the guard fails closed when the six-set file is absent; it does not prove a six-set file that exists but names moved sources is handled correctly. It checks the absent file's complete path in the deny reason and rejects a denial naming any PDF, with the existing STICK and mirror fixtures present. It does not exercise other unreadability causes such as permission errors, validate PDF contents/hashes, or cover slow-test inputs outside rule 8.

`git diff --check` passed. An AST comparison against the starting test confirmed every definition outside `preflight_cases()` is unchanged. `git diff --exit-code 424e52f2 -- tools/claude_bash_guard.py` passed with no output. The final diff from `424e52f2` is limited to the test, the already-committed brief, and this response.

The installed post-commit hook invokes `kor.exe capture-git` to write a KorStandards event. To obey the explicit no-database-write instruction, local commits were created with `git write-tree`, `git commit-tree`, and `git update-ref`; no hooks or settings were changed. Nothing was pushed or installed, and no database was written.
