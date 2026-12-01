# CODEX-START-HOOK-FAIL — response

Completed on `start-hook-fail` in `C:\VIsual Studio Projects\Operations-start-hook-fail`, 30 Nov 2026.
Start exceptions reaching `HookFailure` now emit SessionStart JSON naming the missing page, with exit 0.
Enrollment validates wired start arguments through the same library method as the CLI, without running a start.

## Commits

| Commit | Content |
|---|---|
| A — `2d32b847` | Cases first: silent hook failures, invalid enrollment options, successful output fixtures and validation parity contract. |
| B — `b7ca1904` | Shared option parser/validation, existing HookFailure extended, existing start JSON serialization shared, enrollment findings and test expectation updates. |
| C — this response commit | `docs: record start-hook failure evidence and limits`; HEAD at hand-back. Its resulting hash is supplied in the final reply. |

The checkout started at `f6b1aac3`, the brief-only commit immediately above `267bfdba`.
Before production edits, `git diff 267bfdba -- Kor.Operations.Framework Kor.Operations.Framework.Cli`
was empty: the red run used the specified baseline's production code. A was committed before production changes.

I searched `Program.cs`, `Program.Start.cs`, `Enroll/EnrollCheck.cs`, the existing Start/EnrollCheck/Freshness/
DeadlockRetry tests, `tools/`, and the previous start responses in `docs/codex/`. The existing parser, failure
handler, JSON serializer and enrollment tokenizer were the implementation points; no parallel CLI or tokenizer
was built. `CommandOptions` is the moved existing parser, with the CLI's internal `Options` retained as a facade.
This preserves global option consumption, repeated owners and last-value-wins behavior instead of maintaining
a separate start-only option vocabulary.

No push, installation, deployment, settings edit or hook-file edit was performed. Commits used
`git -c core.hooksPath=NUL commit ...` as a command-local override: the existing post-commit hook invokes
`capture-git`, which would violate the brief's prohibition on database writes. No persistent Git setting changed.
Manual probes used read-only verbs or failed validation before reads; tests used their existing transaction paths.

## Cases and red/green evidence

| Case | Before B | Final |
|---|---|---|
| Hook start with `--ownr` | RED: output was empty, JSON parse failed | GREEN: exact FAILED/MISSING context, SessionStart envelope, exit 0, empty stderr and logged reason |
| Hook start with `--part bogus` | RED: output was empty, JSON parse failed | GREEN: same contract, with the invalid part/reason |
| Valid nonempty records hook fixture | GREEN on unchanged production code | GREEN: UTF-8 output bytes match the captured pre-fix JSON template; only the read clock and executable path are runtime inputs |
| Valid records page past its content | GREEN: exactly zero bytes, no error/log | GREEN: byte-identical zero-byte output |
| Fresh hook failure | GREEN: exact existing line | GREEN: byte-identical line |
| Enroll-check hook exception | GREEN: exact existing line | GREEN: byte-identical line |
| Settings with an extra `--ownr` start | RED: zero additional findings instead of one | GREEN: exactly one additional finding naming `--ownr` |
| Settings with an extra `--part all --hook` start | RED: zero additional findings instead of one | GREEN: exactly one additional finding naming `--part` |
| Good settings plus a valid extra start | GREEN: unchanged findings | GREEN: unchanged findings |
| Old/new validation on identical argument lists | RED: library validator did not exist (test compiled and failed its contract assertion) | GREEN: 111 argument arrays × two hook modes = 222 comparisons |

Thus **A has five new red tests**: four behavioral failures and the missing shared-validator contract.
The parity check now carries a frozen copy of both the `267bfdba` parser and validation checks, independent of
the moved production parser. It also compares positional/named arguments, repeated owners and repeated values.
Cases cover unknown `--x` words, unknown-looking values consumed by known options, every global valued option,
missing/repeated owners, plans/tags/index rules, hook/text/all combinations, whole-number overflow, signs,
whitespace, missing numbers, page bounds and error precedence.

During B, two additional cases first failed with `ArgumentOutOfRangeException`: settings containing a negative
`--pages` count for memory or records. Both are green after excluding starts already rejected by validation
from the page-coverage arithmetic. Their original reason remains an enrollment finding.
An additional post-validation stdin failure test verifies escaped quotes, flattened newlines, exit 0 and the
same JSON envelope; it also exercises options preceding the dispatch verb. This case was added in B and is
not counted among A's red tests.

## Test commands and counts

Only Debug builds of Framework/CLI/Framework.Tests and the authorized test classes were used.
No full solution/project test suite, `kor testdiff`, piped dotnet command, or Release build was run.

The class-filtered command (executed before, during and after the change; the logger filename identifies the run):

```powershell
dotnet test "Kor.Operations.Framework.Tests/Kor.Operations.Framework.Tests.csproj" -c Debug -nologo --filter "FullyQualifiedName~Kor.Operations.Framework.Tests.Start|FullyQualifiedName~Kor.Operations.Framework.Tests.EnrollCheck|FullyQualifiedName~Kor.Operations.Framework.Tests.Freshness|FullyQualifiedName~Kor.Operations.Framework.Tests.DeadlockRetry" --logger "trx;LogFileName=start-hook-final.trx" --results-directory "Kor.Operations.Framework.Tests/bin/TestResults"
```

| Run / TRX file | Passed | Failed | Skipped | Total |
|---|---:|---:|---:|---:|
| `start-hook-before.trx`, baseline production plus initial cases | 304 | 7 | 0 | 311 |
| `start-hook-golden-before.trx`, successful fixtures before A | 2 | 0 | 0 | 2 |
| `start-hook-after.trx`, first implementation | 309 | 3 | 0 | 312 |
| `start-hook-negative-pages-red.trx`, additional negative-page gate before its fix | 0 | 2 | 0 | 2 |
| `start-hook-final.trx`, final B sources | **313** | **2** | **0** | **315** |

The second baseline run overlaps one test from the first and adds the nonempty golden, so A contains 312 unique
cases across those runs: 305 pass, five new failures, two baseline failures. The first implementation's third
failure was the old retired-pages expectation listed below. TRX files remain in the ignored local
`Kor.Operations.Framework.Tests/bin/TestResults/` directory.

The two final failures were both observed before any production change, and their test bodies remain unchanged:

- `StartSplitLiveTests.LiveTheSidePartsPrintSessionStartJsonWithinBudgetAndWriteNothing`: the four live memory
  pages do not contain the asserted `LEGACY MEMORY (` heading, before and after.
- `StartLiveTests.LiveFrameworksStartIsWithinTwiceItsStepZeroBudget`: the live Framework load/render exceeds
  its 2.82-second threshold. Baseline median 6.73 s; final median 6.39 s. This is distinct from the enrollment
  timing measured below.

All **34 FreshnessTests** and **four DeadlockRetryTests** passed before and after. Their files have no diff,
including `LiveTheFreshHookSaysCouldNotCheckOnAnyErrorAndLogsIt` and
`WhenTheRetryAlsoFailsTheFreshHookStillExitsZeroWithOneLine`.
The new failure class is 6/6 green; successful fixtures are 2/2 green. Builds completed without new warnings/errors.
`git diff --check` passed. The built `kor.dll` also contains the UTF-16 literal
`This start page is MISSING from this session.`

### Existing tests whose expectations changed

Four existing test methods explicitly encoded behavior that this brief replaces; eight individual cases are affected:

1. `StartTests.HookWithTextIsRefusedQuietlyAndExitsZero` → `HookWithTextReportsMissingPageAndExitsZero`:
   silence becomes SessionStart JSON naming the missing page; refusal/log/exit behavior is preserved.
2. `StartTests.HookAllPartsIsRefusedQuietlyAndExitsZero` → `HookAllPartsReportsMissingPageAndExitsZero`:
   the same intentional output change for `--part all --hook`.
3. `StartSplitTests.MemoryIndexFlagIsRefusedOnEveryOtherPartBeforeAnyRead` (five cases): hook output now
   contains the missing-page JSON; the plain-mode refusal and logged error assertions are retained.
4. `StartRetirementTests.EnrollIgnoresRetiredPagesWiring` → `EnrollReportsRetiredPagesAsAnInvalidStart`:
   `--part pages` remains retired, but enrollment must now report the same invalid part that start refuses.

## Built-executable probes

These commands were executed exactly from this worktree, including a repeat against the final built sources:

```powershell
echo '{}' | & '.\Kor.Operations.Framework.Cli\bin\Debug\net8.0-windows\kor.exe' start --module Framework --part board --ownr Framework --hook
echo '{}' | & '.\Kor.Operations.Framework.Cli\bin\Debug\net8.0-windows\kor.exe' start --module Framework --part bogus --hook
```

Both exit 0. The first prints:

```json
{"hookSpecificOutput":{"hookEventName":"SessionStart","additionalContext":"!! kor start --part board FAILED - unknown option \u0027--ownr\u0027 (logged). This start page is MISSING from this session."}}
```

The second prints:

```json
{"hookSpecificOutput":{"hookEventName":"SessionStart","additionalContext":"!! kor start --part bogus FAILED - --part is record, state, memory, records, board or all, not \u0027bogus\u0027 (logged). This start page is MISSING from this session."}}
```

The real enrolled repos were probed with:

```powershell
$exe = Join-Path $PWD 'Kor.Operations.Framework.Cli/bin/Debug/net8.0-windows/kor.exe'
foreach ($repo in @('Framework','Operations','KOR.Drafter','KOR.RevitTools','NetworkOps','KOR Inspections Bookings','KOR Website')) {
    & $exe enroll-check --dir (Join-Path 'C:/VIsual Studio Projects' $repo)
    "exit=$LASTEXITCODE"
}
```

| Repo | Enrollment result |
|---|---|
| Framework | ok, exit 0 |
| Operations | ok, exit 0 |
| KOR.Drafter | FAIL, exit 1: existing missing PreToolUse `kor start-docs --doc ... --hook` |
| KOR.RevitTools | ok, exit 0 |
| NetworkOps | ok, exit 0 |
| KOR Inspections Bookings | ok, exit 0 |
| KOR Website | ok, exit 0 |

The KOR.Drafter finding was already present in the before-build probe. Its copies check passes.
The affected file is `C:/VIsual Studio Projects/KOR.Drafter/.claude/settings.json`; the missing entry has no line
to cite. Its existing start commands are at lines 14, 20, 26 and 32. No invalid live start-option finding was
reported in any of the seven repos, and no live file was changed.

## Enrollment timing

The same Debug executable path was measured before and after implementation, with 20 sequential process runs
in each sample and no test run active. Each run invoked:

```powershell
& $exe enroll-check --all --dir 'C:/VIsual Studio Projects/Operations'
```

`Stopwatch` covered process startup, output capture and completion. The median is the mean of sorted samples
10 and 11. Both samples include the unchanged KOR.Drafter finding and the copies check.

| Version | Runs | Median |
|---|---:|---:|
| Before, production code identical to `267bfdba` | 20 | 2.012291 s |
| After, B sources | 20 | 1.859293 s |
| Difference | | **-0.152997 s** |

There is **no measured increase over 0.1 seconds**. These are live filesystem/database timings and vary with load.
Raw milliseconds, in run order:

```text
before: 3256.7350, 2052.8605, 2009.2355, 1898.9450, 1990.2444,
        2139.1641, 2015.3456, 2181.1609, 2127.3157, 2127.0615,
        1900.3371, 2239.1923, 2209.8906, 1801.7724, 2141.4763,
        2009.2040, 2008.8009, 1790.9632, 1846.3360, 1896.4252
after:  2020.4074, 1756.0064, 1792.8687, 1991.1461, 1762.4877,
        1905.2227, 1862.6259, 1924.8128, 2164.4729, 1764.9393,
        1790.4217, 2086.0187, 2040.6537, 1689.0445, 1855.9607,
        1828.9758, 1945.6682, 1655.2597, 1971.7945, 1788.8760
```

## Coverage, limits, and a same-class miss (office rule 11)

**Covered:** exceptions reaching the existing start hook failure handler become visible, valid SessionStart JSON
with a single-line, redacted reason, a missing-page warning and exit 0. Start's pre-read checks have one library
implementation. Enrollment applies it to every `start` call recognized by the existing `KorCalls`/`SplitArgs`
parser, using that call's `--hook` flag. Successful fixture serialization and the other two failure lines remain
unchanged. The successful nonempty fixture covers one empty-records page, not every possible start payload.

**Not covered:** a start line that parses but whose database read fails is reported only at session start.
Unhandled exceptions use the new FAILED/MISSING output; failures already handled inside `StartPart` retain
its existing UNREADABLE/cache or PART LATE output. Enrollment does not execute starts or establish database
availability, valid board data, successful rendering, or later board-specific checks such as an empty `--tag`.
The validator deliberately preserves the original global parser's accepted options rather than introducing a
new per-verb allowlist. User/local settings, shell expansion, actual executable availability, timeout/termination,
and whether the hook fires remain outside this change. The narrow authorized test run does not establish the
health of unrun test classes; the coordinator owns that full-suite run.

**Same-class fault still missed:** a hook entry that never runs kor at all, such as a mistyped directory in the
path to `kor.exe`. Its argument text can pass enrollment while process launch fails, and `HookFailure` cannot
run in a process that never started. A separately valid entry can also satisfy required-hook coverage while
another unrecognized/mistyped executable entry silently disappears.

Process evidence: one worktree/session; zero full-suite runs; five intended initial red checks plus two baseline
failures distinguished mechanically, and two additional negative-page failures reproduced before their fix.
No user decision or additional permission was needed. Token/currency usage was not available for a cost score.
