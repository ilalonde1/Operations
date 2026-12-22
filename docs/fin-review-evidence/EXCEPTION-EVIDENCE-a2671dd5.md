# Push-exception evidence for a2671dd5f656b1bc5c9eb5d594829bf3ccdeca21 (Round3WordsTests: the tests of K1, K2, Q6, C6, C9 and Q8) - written 22 Dec 2026 by an Operations fix worker (board row 10464)

Why this file exists: the commit's message says each of its tests was "red before its fix". Its test file does not
compile on its parent (it was written after the six fixes and uses later members), so that run cannot be made. What
can be shown is the other direction: with a fix taken out of today's code, that fix's tests fail. The exception
checker cannot run tests, so the runs' own output is committed beside this file.

## 1. The runs - read `a2671dd5-fix-out-runs.txt` beside this file

Made 22 Dec 2026, 11:59-12:03, in a scratch worktree at 2e672adef4edf3b7bcd111c89deaf4ddd38ac431 (branch
fin-r18-review; Round3WordsTests.cs there is a2671dd5's file with later additions). For each fix in turn: the fix was
taken out, its tests were run by name, the output was kept, and the fix was put back (the worktree was clean before the
next). The log holds, per fix, the `git diff HEAD` of what was taken out and then the unedited `dotnet test` output.
Command, with X the fix's letter and number:

    dotnet test Kor.Operations.App/Kor.Transmittals.App.Tests/Kor.Operations.App.Tests.csproj --filter "FullyQualifiedName~Round3WordsTests.X_" --nologo -v q --logger "console;verbosity=normal"

Result: 6 of 6 fixes seen failing; 11 of 11 tests failed, 0 passed (the log has 11 lines that begin "  Failed " and
none that begin "  Passed ").

| Fix | Fixing commit | Taken out | Tests failed |
|-----|---------------|-----------|--------------|
| K1 | 7f37f836 | the line that sets the month row's AmountRaw | 1 of 1: expected 250000, actual 0 |
| K2 | 22f95a82 | the reread loop and the "budgets shown here are still at" sentence | 2 of 2 |
| Q6 | 50009bea | the second net row, the dividend line's drill rule, the Billed note, "account 4500" in the Billed definitions | 5 of 5 |
| C6 | 84a34bdd | MonthsCovered on the year rows and the coverage sentence of the count line | 1 of 1: expected 2, actual 12 |
| C9 | 8f2592ff | `git revert` of the commit, with the two constants later code needs kept as stubs | 1 of 1 |
| Q8 | 3f2a5191 | `git revert` of the commit, whole | 1 of 1: FinancialCaveats.ArIncludesGstShort is not there |

The opt-in live probe in the same file (Live_Q6_..., a report, not a test of a fix) was not run.

## 2. What this does not show

- It is not the run the commit message speaks of (the tests on the code before each fix). It shows each test depends on
  its fix today.
- `git revert` of 4 of the 6 fixing commits conflicts with later work, and a fifth (C9) does not compile reverted, so
  K1, K2, Q6 and C6 were taken out by hand: the lines that do the fix's work, shown in the log, not every line of the
  commit. For Q6 (16 files) four pieces were taken out, at least one behind each of its 5 tests; a test of Q6 was not
  shown to fail for every piece of Q6 it asserts.
- No test passed with its fix out, so none was strengthened.
