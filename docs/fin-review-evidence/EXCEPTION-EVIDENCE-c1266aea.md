# Push-exception evidence for c1266aea748a9c4ca878e8fc7bc4f2884643f997 (tests for the round 2 breaker's nine findings) - written 22 Dec 2026 by an Operations fix worker (board row 10464)

Why this file exists: the commit's message says its tests were "red on fdf25f99 (10 of 11)". The exception checker
(kor_review confirm-exceptions) cannot run tests, so the red run's own output is committed beside this file. The form
follows KOR.Drafter dee686c3 (brain record 146339): the raw .trx, and what to read in it.

## 1. The red run - read the .trx beside this file

File: `rev4-red-c1266aea.trx` (unedited, written by `dotnet test`; sha256
7755d0de89fbea830b41b85b0c24bdb6cdd6d8ee8e9d6923ea70c65ee78f61ee). `rev4-red-c1266aea.txt` is the console output of the
same run, with the wrapper's first and last lines.

The run was made again on 22 Dec 2026 at 11:27-11:28 by the Operations lead, not by the session that wrote c1266aea
and not by the writer of this file: a scratch worktree at fdf25f99e5719aac62710797f1d2efc73315158e (the code before the
nine fixes; an ancestor of c1266aea, 9 commits before it, where Round2BreakerFixTests.cs does not exist) with the test
file of c1266aea put in. Command, as the .txt records it:

    dotnet test Kor.Operations.App/Kor.Transmittals.App.Tests/Kor.Operations.App.Tests.csproj --nologo -v q --filter FullyQualifiedName~Round2BreakerFixTests --logger "trx;LogFileName=rev4-red-c1266aea.trx"

Read in the .trx: 11 UnitTestResult elements, 10 with outcome="Failed" and 1 with outcome="Passed"
(`ResultSummary`/`Counters`: total 11, failed 10, passed 1), and `Times` start 2026-12-22T11:27:42, finish 11:28:00.

Failed (10):

- B1B5_ACachedSnapshot_IsNotReusedAtOtherRates
- B1B5_AfterRecalculate_PmToolsRereads_AndTheRatesBoxShowsTheRatesInUse
- B2_HoursRemaining_NamesTheScopeInForce_NotAllActiveProjects(key: "PmTools_DraftHoursRemaining")
- B2_HoursRemaining_NamesTheScopeInForce_NotAllActiveProjects(key: "PmTools_EngHoursRemaining")
- B3_AnExportOfAFilteredList_SaysTheFilterAndBothCounts
- B4_ACopiedScopedTile_NamesTheScopeOfItsFigure
- B6_ARangeWithTheUnfinishedMonth_SaysSo_WithTheDate_AndIsNeverCalledWholeMonths
- B7_TheGlDrill_NamesTheLedgerRowsThePostedLineDoesNotHoldYet
- B8B4_DuringAScopeSwitch_TheSummaryTabShowsNothingOfTheScopeBefore_AndNothingIsCopied
- B9_BilledPnl_AMonthNotBegunIsBlank_AndNoPercentOnAPriorMonthOfZeroOrLess

Passed (1): B1B5_AFailedRecalculate_LeavesPmToolsAtTheEarlierRates - the eleventh, which the commit message names as
the guard that is right before and after.

## 2. What ties the run to the commit's test file

The stack traces in the .trx name lines of Round2BreakerFixTests.cs. Read against
`git show c1266aea:Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/Round2BreakerFixTests.cs` they are that
file's: line 37 (in 3 traces) is `Assert.True(m != null, $"{type.Name}.{name}({args.Length} arguments) is not there");`
and line 51 is `Assert.True(p != null, $"{target.GetType().Name}.{name} is not there");` - the "member the fix adds is
not there" red state the commit message describes. The file at c1266aea has 10 test methods; one is a theory of 2
cases: 11 results.

## 3. What this does not show

The green run with the fixes (the message's "green with the fixes") is not in this folder. The worktree the run was
made in is gone; that it stood at fdf25f99 is the .txt's own "head fdf25f99" line, written by the run wrapper.
