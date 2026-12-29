# KOR Financials against Deltek

**The version staff use, released on 24 December 2026, was checked against live Deltek that day before it went out. Every Financials and
Analytics figure on our list that can be checked against Deltek, and is in use, matched it.** Of the 197 kinds of figure in our dictionary,
170 are proved against live Deltek, 27 rest on a stated reason, and none differs. That result, and what it does not prove, is under
"The result at 7af5085a, the released version".

The sections before that one are the earlier results, in the order they were made. The first is the result of 22 December.

## The result of 22 December 2026

**On 22 December every Financials and Analytics figure on our list that can be checked against Deltek, and is in use, matched it.** Of the
197 kinds of figure in our dictionary, 170 are proved against live Deltek, 27 rest on a stated reason, and none differs.
That version was not the one released. What was not proved then is listed below.

This section replaces the result of 21 December. That document is kept whole further down, under "Before the fixes (21 December)".
Its count of 469 out of 652, and a count of 785 used on the morning of 22 December, are out of date.

"The passing run" below means the comparison with live Deltek at commit 9500eb41, run from 14:52 to 15:00 on 22 December.

## The result

| Kinds of figure | Count | Source |
|---|---:|---|
| Proved against Deltek | 170 | passing run |
| Accepted on a stated reason | 27 | passing run; accepted by Ian on 22 December |
| Differ from Deltek | 0 | passing run |
| **All** | **197** | passing run |

One kind of figure can appear on several screens, or for several companies or years. Each appearance is a separate comparison:

| Comparisons | Count | Source |
|---|---:|---|
| Match | 1,230 | passing run |
| Differ (Collections, paused) | 2 | passing run |
| Cannot be proved from Deltek (Collections, paused) | 2 | passing run |
| Nothing to show on either side | 2 | passing run |
| **All** | **1,236** | passing run |

**Why "0 differ" and "2 differ" are both true:** the 2 comparisons that differ are on the paused Collections screen, and none of the
197 kinds of figure depends on that screen.

- **The 2 that differ** are the original and the outstanding amounts of invoices in Collections. They come from the older program still
  on the server. The new version's own list of the same invoices matches Deltek on all 365 (passing run).
- **The 2 that cannot be proved** count Collections cases that are not in Deltek, so there is nothing to compare them with (passing run).
- **The 2 with nothing to show** are both on the staff performance list: "possible earlier ID" and "time corrections". Both sides were
  compared, and neither has a row today (passing run).

**Deltek did not change during the passing run.** The row counts and totals of nine Deltek tables were read before and after, and were
the same (passing run). An earlier run at the same commit was refused for one reason only: Deltek changed while it was being read. In that run
too, 170 were proved and none differed (project log, 22 December, 14:51).

## The 27 that rest on a reason

Ian accepted these on 22 December (decision record of that day). The groups are from the review record of 21 and 22 December; the passing run
lists the same 27.

| Why Deltek cannot prove it | Count |
|---|---:|
| It is held in KOR's Business Development database, not in Deltek | 16 |
| It is a choice, a switch or a button, not a figure | 6 |
| It is a weekly history that KOR saves and Deltek does not keep. Today's figure is proved; past weeks cannot be | 2 |
| It shows no figure | 2 |
| It is a badge about the US dollar rate, which is a KOR setting | 1 |
| **All** | **27** |

## The secondary figures

Fourteen groups of smaller figures had not been compared before: details behind a total, averages, dates and lists
(review record, 21 and 22 December). They were compared with live Deltek for the first time on the morning of 22 December.

| First comparison, 22 December | Analytics, Clients, Forecast, Partner | Overview, project page, Executive, P&L, Staff, Workload, Inspections | All |
|---|---:|---:|---:|
| Match | 127 | 178 | 305 |
| Differ | 9 | 3 | 12 |
| Nothing to show on either side | 2 | 0 | 2 |
| **Compared** | **138** | **181** | **319** |

Source: the two comparison records of 22 December (10:33 and 10:31).

**The 12 that differed had four causes** (comparison records and fix list, 22 December):

- Lists of similar jobs, 6 figures: jobs with equal fees came in no fixed order, and a fee exactly on the limit was dropped. Fixed.
- Jobs marked as earning a low rate, 1 figure: 159 were marked and 169 should have been. Fixed; the passing run has 169 on both sides.
- The drafter view of the Workload Meeting, 3 figures: it read too many days, so it counted 77 drafters where Deltek had 66. Fixed.
- Average months to the first bill, for project managers and for drafting managers, 2 figures: the number stayed and the wording was
  corrected. It skips an invoice dated before the job opened, and the text now says so. The check was changed to follow the corrected wording.

**The fix list had 19 items, not 12, because it counts something else.** Five items dealt with the 12 differing figures. The other 14 were labels,
notes and blanks that could mislead, and one change that applied the first grading rule below to the lists of similar jobs. All 19 were done
(fix list and project log, 22 December).

All 319 are now part of the standing comparison, and all of them passed in the passing run: 317 match, and the same 2 have nothing to show.

## Three grading rules

Ian approved these on 22 December (decision record of that day). Deltek's timesheets start on 1 January 2019 but its billing starts earlier,
so a job with work before that date has all its billing and only part of its hours.

1. **Dollars per hour leaves those jobs out.** This covers 308 of 2,239 jobs (passing run).
2. **For project and drafting managers, estimating is graded by the percent missed, not by the hours missed.** For example, missing by 10 hours on a 100-hour estimate counts the same
   as missing by 100 hours on a 1,000-hour estimate.
3. **The estimating and delivery grades leave the same jobs out,** because their hours are incomplete.

Those jobs still count in every total (the rule's wording in the program at 9500eb41).

The grade for a person's own work changed again on 23 and 24 December. The rule in the released version is under "The staff grade" below.

## The software tests

These check the program itself. They ran from 14:32 to 14:51 on 22 December at commit 9500eb41, before the passing run.

| Tests | Passed | Failed | Skipped | All |
|---|---:|---:|---:|---:|
| Operations app | 2,340 | 1 | 53 | 2,394 |
| Server | 164 | 0 | 0 | 164 |
| Development tools | 4,450 | 3 | 0 | 4,453 |
| File service | 104 | 0 | 0 | 104 |
| **All** | **7,058** | **4** | **53** | **7,115** |

Source: the full test run of 22 December, 14:32 to 14:51. None of the four failures tests a Financials figure:

- `IntelReadServiceTests.IntelReadService_orgWithIntel_returnsBundle`: Business Development notes on a company. A known failure.
- `EphemeralReadGuardTests.NoRunPathReadsAScratchpadApprovalsFileOrTranscript`: a rule about our own development files. A known failure.
- `StartSplitLiveTests.LiveTheStatePartHoldsTheHandoversStateNowWholeAsGitShowsIt`, for KOR.RevitTools: another project's handover notes.
  A known failure.
- `BoardTagLiveTests.LiveTagOnlyReadsEveryOwnersTaggedRowsAndNamesNoOwner`: our own task board. It failed in the full run and passed when run alone
  at 15:00 on the same commit.

## What is not proved

- **Collections and Compensation.** Both are paused and off the screens. The 4 open Collections comparisons above are part of this.
- **The 27 figures on a stated reason,** including the past weeks of the two weekly histories.
- **The headline figures and the score tables of 21 December.** The tables in the document below, and in the review record of 21 and 22 December, were
  measured before the fixes of 22 December and were not read again at 9500eb41. Do not use them as today's figures.
- **Figures nobody listed.** The list of secondary figures was made by eye, so one may have been missed (review record).
- **Deltek's own entries.** A match means that our figure agrees with what Deltek holds. It does not mean that every entry in Deltek is right.
- **Every way a release should be stopped.** A release must be refused when the comparison does not pass. On 22 December it was seen to refuse in four cases:
  the live comparison was not switched on; an earlier package was to be reused and was not there; two comparisons were not reached; and Deltek changed
  during the read. Two more cases, a made-up difference and Deltek being unreachable, were not shown that day at each of the three release steps.
- **The version staff used on 22 December.** These results are for the new version at 9500eb41. It was not released, and the server was not updated, when this was written.
  The released version has its own result, further down.

## The US dollar rate change

**All figures from "The result of 22 December 2026" down to here were measured before this change, in the passing run at 9500eb41. The figures in this section were
measured after it, at commit af7c9ed9.** The figures above use 1.36 Canadian dollars for one US dollar, except on the partner pages, which use
1.378457 on the 2026 page and 1.3985 on the 2025 page (passing run, and the rate comparison of 22 December).

The change makes every screen convert US dollars by one rule: each year at its own rate, from two tables that KOR keeps. It was pushed
at 19:00 on 22 December as commit af7c9ed9 (project log).

"The second run" below means the release check and the full tests at af7c9ed9 on the evening of 22 December: the comparison with live Deltek
inside the release check from 18:23 to 18:34, then the full tests from 18:34 to 18:59.

### The result at af7c9ed9

| Kinds of figure | Count | Source |
|---|---:|---|
| Proved against Deltek | 170 | second run |
| Accepted on a stated reason | 27 | second run |
| Differ from Deltek | 0 | second run |
| **All** | **197** | second run |

| Comparisons | Count | Source |
|---|---:|---|
| Match | 1,236 | second run |
| Differ (Collections, paused) | 2 | second run |
| Cannot be proved from Deltek (Collections, paused) | 2 | second run |
| Nothing to show on either side | 2 | second run |
| **All** | **1,242** | second run |

The release check passed and built the package into a test folder, not onto the server (second run). The 2 that differ, the 2 that cannot be
proved and the 2 with nothing to show are the same six as in the passing run. There are 1,242 comparisons where the passing run had 1,236;
which six were added was not read for this section.

**Deltek did not change during the second run** (the comparison's own log, 18:33).

### The software tests at af7c9ed9

| Tests | Passed | Failed | Skipped | All |
|---|---:|---:|---:|---:|
| Operations app | 2,433 | 1 | 53 | 2,487 |
| Server | 164 | 0 | 0 | 164 |
| Development tools | 4,450 | 3 | 0 | 4,453 |
| File service | 127 | 0 | 0 | 127 |
| **All** | **7,174** | **4** | **53** | **7,231** |

Source: the full test run of 22 December, 18:34 to 18:59. The run's logs give the names of the four failures and not their messages. None of
the four tests a Financials figure:

- `IntelReadServiceTests.IntelReadService_orgWithIntel_returnsBundle`: Business Development notes on a company. It also failed at 9500eb41 (above).
- `EphemeralReadGuardTests.NoRunPathReadsAScratchpadApprovalsFileOrTranscript`: a rule about our own development files. It also failed at 9500eb41.
- `StartSplitLiveTests.LiveTheStatePartHoldsTheHandoversStateNowWholeAsGitShowsIt`, for KOR.RevitTools: another project's handover notes.
  It also failed at 9500eb41.
- `StartLiveTests.LiveFrameworksStartIsWithinTwiceItsStepZeroBudget`: a time limit on the start of our own development tools. It failed in the
  full run and passed when run alone at 18:59 on the same commit, in 13 seconds.

**An earlier run found one real fault, and it was fixed.** The same check and tests ran first at commit 38da30bf, from 17:20 to 18:03. The
comparison with Deltek passed there too: 170 proved, 27 on a reason, none differing, and 1,236 of 1,242 comparisons matched (that run's
release check). A separate comparison at the same commit, from 17:09 to 17:19, gave the same counts and recorded that Deltek did not change
during the read (comparison record, 17:19). The full tests failed on one thing that was ours: a small helper used only by tests had been left open to the whole
program, and the test that looks for such leftovers caught it. Commit af7c9ed9 moved the helper into the tests, and that test passed in the
second run. Five development-tool tests also failed in the earlier run and passed in the second; they were not looked into.

### What the second run does not prove

- **The screens with stored rates.** The two rate tables are made by the script `db/KorTransmittals/017_FxRates.sql`. It had not been run. So the
  second run proves the screens with no stored rates only: every year converted at the configured rates, which the comparison's
  own log gives as 1.36 for 2026 and for 2025. The script's own note names one figure that moves even so: on the 2026 partner page the 2025
  rows now convert at the 2025 rate, 1.3985, and not at the 2026 one, so the two partner pages agree on 2025 (accepted by the lead on
  22 December). The case with rates in the tables has not been compared with Deltek.
- **The fetch of rates on the server.** The Bank of Canada's daily rates had been fetched from one PC and never from the server (project log,
  22 December, 17:01).
- **The three windows that split a total by year.** The Billings detail, the Clients page's client detail and the job detail each split a
  US dollar total by the year invoiced. None of the three had been looked at on screen (the rate work's log, 17:07).
- **One rate per client load.** Loading one client reads the rate three times: for the project total, the job list and the receivables. If
  the tables change between the reads, or one read fails, one screen can hold two rates. Not fixed (the rate work's log, 17:07).
- **Anything after af7c9ed9.** The second run measured af7c9ed9. It did not measure the fix of audit finding D06 (hours and labour cost by
  labour code), which was made after it, nor the commit that joins this document to that work. Those need their own run.

## The result at 2fbbc96a

*Written 23 December 2026.* Commit 2fbbc96a holds everything above and four more pieces of work: the marks on the assumptions, and board rows
10571, 10572 and 10574. It was pushed on 22 December at 23:45 (board rows 10571 and 10572).

"The third run" below means the release check at 2fbbc96a on 22 December from 23:10 to 23:22, which holds the comparison with live Deltek
(release-run.log), and the full tests after it, from 23:22 to 23:44 (merged-full.txt).

| Kinds of figure | Count | Source |
|---|---:|---|
| Proved against Deltek | 170 | third run |
| Accepted on a stated reason | 27 | third run |
| Differ from Deltek | 0 | third run |
| **All** | **197** | third run |

| Comparisons | Count | Source |
|---|---:|---|
| Match | 1,275 | third run |
| Differ (Collections, paused) | 2 | third run |
| Cannot be proved from Deltek (Collections, paused) | 2 | third run |
| Nothing to show on either side | 2 | third run |
| **All** | **1,281** | third run |

**The release check passed, and one of its 14 live tests failed.** 13 passed. The one that failed, `S7_Collections`, covers the paused Collections
screen, and the check allows it: the 2 comparisons that differ are the same two as above, from the older program still on the server.
The check built the package into a test folder, not onto the server. Deltek did not change during the read (the comparison's own log).

There are 1,281 comparisons where the second run had 1,242. The 39 more are the 22 groups added by row 10574 (below), and all 39 match
(the comparison's own log).

### The software tests at 2fbbc96a

| Tests | Passed | Failed | Skipped | All |
|---|---:|---:|---:|---:|
| Operations app | 2,517 | 1 | 53 | 2,571 |
| Server | 164 | 0 | 0 | 164 |
| Development tools | 4,450 | 3 | 0 | 4,453 |
| File service | 127 | 0 | 0 | 127 |
| **All** | **7,258** | **4** | **53** | **7,315** |

None of the four failures tests a Financials figure. Three also failed at 9500eb41 and at af7c9ed9 (above): `IntelReadServiceTests` (board row 10410),
`EphemeralReadGuardTests` and `StartSplitLiveTests` for KOR.RevitTools (board row 10655). The fourth is new in this run:
`ApprovalStoreTests.TypedUuidIsRecordedOnceEvenAfterCacheLossAndLineMovement`, a test of our own development tools. Row 10655 records that it
passes when run alone and that its cause has not been traced.

### The assumptions are marked on the screens

Eight things that the figures rest on are not yet confirmed by accounting. Each is now said, as an assumption, where its figure is explained: in the
definition, the caption or tooltip, the P&L workbook and the assistant's data, as far as each applies (`FinancialCaveats.cs`; the test
`AssumptionsNotConfirmedTests`). The marks are words. No figure changed for them.

1. The GL P&L puts 11 labour costing accounts under Total Revenue, as Deltek's statement layout does.
2. A job's supplier cost includes what is booked to the job on overhead accounts, and the job also carries overhead at the firm's rate.
3. A credit on the Other Income accounts counts as income.
4. The 2025 US dollar rate of 1.3985 was worked out from the accounting team's 2025 figures.
5. Over all companies, the whole of account 4500 is left out of Net Income as the dividend from KOR's own US company.
6. Old invoices that are open in the ledger only are not counted as owed.
7. Operating cash includes account 1120.
8. Expenses and Net Income are shown before the adjustments the accountants make outside Deltek.

Row 10572 marked two more: the overhead rate of 1.65, not yet confirmed by accounting, and leaving out of Total Clients the clients with no fee, billing or
open receivable, not yet confirmed by the partners.

### What the three board rows changed

- **Row 10571, words and labels.** 16 items: 13 fixed, 3 already right. No figure changed: each is a word, a heading or how a text is drawn
  (`row10571-words-red-green-2026-12-22.txt`).
- **Row 10572, the rules behind figures.** 10 items: 3 fixed, 3 fixed before and checked, 2 ruled by Ian, 1 with no fault that could be named, and 1 assumed
  and marked, which is the overhead rate (`row10572-rules-outcomes.txt`). What moved on the screens:
  - Staff Utilization counts a new hire's weeks in working days, not calendar days. A person hired on a Monday who works 75 hours by the second
    Friday now reads 100%, where it read 117%. When the hire date leaves no week for the hours, the average is a dash.
  - The Overview shows a dash, not 0%, for hours used on a job with no budget: 6 of the 60 jobs on the hot list when counted on 22 December.
  - While the client list is searched, the count line says that the tiles still count every client.
  - The overhead rate is still 1.65. At the 1.10 a reviewer read from the books, profit on a year of work would be about 1,183,450 higher.
- **Row 10574, the secondary figures one by one.** 533 figures of the 14 groups were listed from the program: 444 were already compared, 64 are made on
  the screen from compared figures, and 25 had no comparison (`KOR-Financials-Secondary-Figures-One-By-One-2026-12-22.md`). Of the 25, 20 now have a
  comparison, 2 are made from a figure now compared, and 3 rest on a stated reason. That document says the 20 had not yet run live. They ran in the third
  run, and all match. Row 10574 also showed from the ledger rows that the sum of account 1205 over all periods is the account's balance
  (`row10574-account-1205-2026-12-22.txt`).

### The 3 reasons for texts on the screens

Ian accepted these three on 29 December 2026. They are not among the 27 he accepted before, and the release check does not count them
(`ScreenFigureReasons.cs`):

| Text on the screen | Why it is not compared with Deltek |
|---|---|
| The Overview's note naming the US dollar rate in use | Deltek does not hold the rate: it is a KOR setting |
| The project page's note naming the rate a US job was converted at | The same reason |
| The Forecast's notice about its history | It is a notice about the read; the months and amounts it warns of are compared |

### What the third run does not prove

- **The screens with stored US dollar rates.** The two rate tables did not exist. The comparison's own log says that it proves the case of empty
  tables only, with 1.36 for 2026 and for 2025. The runs from 23 December on used stored rates (the next section).
- **Collections.** The screen is paused. Its 4 open comparisons and its failed live test are named above.
- **The 27 figures on a stated reason, and the 3 texts above.** The 3 are not in the count of 27.
- **That an assumption is right.** The marks say what is assumed. They do not test it.
- **How the screens look.** The comparison reads the figures behind the screens. It does not look at a screen or at a note on it.
- **Anything after 2fbbc96a.** Later commits need their own run.

## The result at 7af5085a, the released version

*Written 29 December 2026.* Commit 7af5085a is the version released on 24 December as V44 (app version 2026.12.24.3). "The release run" below
means the release check at that commit on 24 December, which ended at 14:28.

The logs of that run, of the seven runs of 23 December and of the full tests are kept in KOR's archive on KOR-FS01, in
`IT\archive\2026-12-29\Operations-fin-proof-logs`.

| Kinds of figure | Count | Source |
|---|---:|---|
| Proved against Deltek | 170 | release run |
| Accepted on a stated reason | 27 | release run |
| Differ from Deltek | 0 | release run |
| **All** | **197** | release run |

| Comparisons | Count | Source |
|---|---:|---|
| Match | 1,289 | release run |
| Differ (Collections, paused) | 2 | release run |
| Cannot be proved from Deltek (Collections, paused) | 2 | release run |
| Nothing to show on either side | 3 | release run |
| **All** | **1,296** | release run |

- **The 2 that differ and the 2 that cannot be proved** are the same four Collections comparisons as in the earlier runs. The screen is paused.
  One of the 14 live tests failed for that reason, `S7_Collections`, and the check allows it. The other 13 passed.
- **The 3 with nothing to show** are on the staff performance list: "possible earlier ID", "time corrections", and the trend between two saved
  quarters. The check accepts an empty result for these three only, and only while the fuller list each is drawn from matched
  (`ProofRegistry.MayBeEmpty`).
- **Deltek did not change during the read.** All 1,292 comparisons that had to settle did so on the first read.
- **The package is tied to the result.** The check recorded the commit and the fingerprint of the program file in the package it had just built
  (V44.proved.json).

### US dollar rates

This run used stored rates on both sides: 2,489 daily rates of the Bank of Canada and 1 final yearly rate, for 2025. This is what the run at
2fbbc96a could not prove.

One assumption is new: a US dollar amount that belongs to no year in Deltek is converted at this year's rate. The partners have not confirmed
it, and the program says so where it applies (`FinancialCaveats.cs`).

### The staff grade

Ian changed the grade for a person's own work on 23 and 24 December. In the released version:

- A typical person scores 75. The billable part moves the score by 0.8 points for each point above or below typical, and the value of work by
  1.2 points. That is twice as far as before.
- The value of work counts every job since 2020, and an older job counts less.
- Days when the office was closed for Christmas are time off for everyone.
- A saved grade carries the number of the rule that made it, now 4. Quarters saved under different rules are not compared.

The comparison works out these grades on its own side from Deltek and states the rule itself. It proves that the grade follows the rule. It does
not prove that the rule is a better measure of a person: the study made for it did not show that.

### The runs between 2fbbc96a and the release

| Commit | Run, 23 December | Outcome | Why |
|---|---|---|---|
| 892d6389 | ended 13:42 | Refused | One Analytics comparison differed, invoices by month: a US dollar amount with no year |
| 5d680377 | ended 14:12 | Refused | Two comparisons of saved grades differed: an old copy of the app saved this quarter's grades during the run |
| 43a4345a | ended 14:36 | Refused | Deltek changed during the read, and three comparisons of GL statement lines differed |
| 43a4345a | ended 14:47 | Refused | Deltek changed during the read again, timesheets among it: 158 comparisons differed and one was not reached |
| c85d2be4 | ended 15:35 | Passed | The check now reads again whatever moved (next section) |
| d36e00cb | ended 23:10 | Passed | |
| 529a51f7 | ended 23:47 | Passed | 1,289 of 1,296 match, as in the release run |

In the first three, all 170 kinds of figure were still proved. In the fourth, 149 were.

### The software tests

The last full run was at 529a51f7, on 23 December:

| Tests | Passed | Failed | Skipped | All |
|---|---:|---:|---:|---:|
| Operations app | 2,961 | 3 | 58 | 3,022 |
| Server | 171 | 0 | 0 | 171 |
| Development tools | 4,464 | 3 | 0 | 4,467 |
| File service | 133 | 0 | 0 | 133 |
| **All** | **7,729** | **6** | **58** | **7,793** |

Three of the six failures were known before (board rows 10410 and 10655). The other three passed when run alone: `BoardWaitTests`, and the Clients
job table at two sizes. The release check was running at the same time (board row 10707).

There was no full run at 7af5085a itself. The tests of Financials and of the project tools were run one commit earlier, at 634cc337: 1,830 passed,
none failed, and 56 that need live data were skipped (the commit's own record).

### What the release run does not prove

- **Collections and Compensation.** Both are paused and off the screens.
- **The 27 figures and the 3 texts on a stated reason.** Ian accepted all 30.
- **That an assumption is right.** The program says what is assumed, and the run does not test it.
- **How the screens look.** People looked at the screens in five separate looks. The last was before the changes to the grade of 24 December.
- **Deltek's own entries.** A match means that our figure agrees with what Deltek holds.
- **The answers of the assistant on the server.** The server still runs a version from October, with older grading rules.
- **Anything after 7af5085a.** A later version needs its own run.

## How the release check reads a Deltek that is in use

*Written 23 December 2026.* Until 23 December the check refused a whole run when any of nine Deltek tables moved while it was read, whether
or not a figure moved. Deltek is in use all day (Ian, 23 December), so that rule is gone. The rule now, for each comparison:

1. Deltek's tables, KOR's own rates and the saved grades are read before and after the app's figures, and our side is calculated from each read.
2. A comparison is settled when the app equals our figure and both reads give that same figure. A posting that touches no figure changes nothing.
3. Any other comparison is read again, up to 3 times: only the parts of the app that hold it, in short batches, with the tables read directly
   before and after each batch. A figure that never moved and differs again on its first read again is refused there.
4. A comparison that is not settled differs, whatever its last values are, and the check refuses and names it with what moved.

The check prints the tables that moved, the comparisons read again and how many times. A result file that does not say how each comparison
was settled is refused, as every file from before 23 December is. The two paused Collections comparisons are read once, as before.

A line of the GL statement whose ledger rows do not add up to the posted line at any posting run is now worked out on our side too, line by
line. Until 23 December our side expected none. Such a line is in Deltek itself: the check prints each one with its amount and does not
refuse for it, and it refuses an app that hides one or shows one that is not there.

What the check still cannot see: an amount put in and taken out again between two reads.

# Before the fixes (21 December)

Everything below is the document of 21 December, unchanged. It describes the state before the fixes.

# KOR Financials and Analytics: every shown figure proved against Deltek

21 December 2026, live read at 17:32. Branch fin-r5-recon, base 3a462db8. Board row 10464.
Tests: `Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof`. Nothing was written to Deltek or to any KOR database.

## Result

| Result | Figures |
|---|---|
| MATCHES | 469 |
| DIFFERS | 159 |
| CANNOT BE PROVED FROM DELTEK | 10 |
| NOT REACHED | 14 |
| **All (Y)** | **652** |

The figures are **not ready for the partners**. The 159 differences come from six causes (P1 to P6), each with a small fix.
A "figure" is one shown number, or one whole grid column or chart, in one scope (hot list, all active, one org, one year or one
period). For a grid column every row was compared: row count, sum and largest single gap.

## How it was done

- Our side: plain SELECTs of 23 single Deltek tables, no joins, no app SQL. Every rule is then applied in memory from the written
  definitions and Ian's rulings (`Independent*.cs`). The app's side: the services and view models the screens use (`AppFigures.cs`).
- Both sides were read in the same run. Counts and sums of nine tables were read before and after: Deltek did not change meanwhile.
- Billing is tested on the settled basis: LedgerAR invoices on accounts 4001, 4003, 4210, 4220 and 4240.
- Tolerance: half a cent, half a hundredth of an hour, exact for counts, 0.0000005 for ratios. Text shown to the dollar is tested to
  the half dollar. Nothing else is rounded.
- USD to CAD: 1.36 everywhere, except Partner Financials: 1.378457 for 2026 and 1.3985 for 2025.
- The first comparison, written straight from the published formulas, matched on 598 of 598. That proved only that the app does what its
  formulas say. Reaching the same totals by a second route (the ledgers, the general ledger, Deltek's own Billed column) then
  showed that some formulas are wrong. The results below are against the second route.
- The check was then tested by changing four numbers in a copy of the raw data (100.00 on one invoice, 10.00 on one open balance, 1 hour, 5.00 in the
  general ledger): 87 more figures failed, in all the places those numbers reach.

## What differs, and the smallest fix

**P1. "Billed" counts some money twice (app is wrong).** The app adds, line by line, BilledFee, or Revenue where BilledFee is 0, and then
adds "invoiced but not yet posted". When Deltek moves billing from one phase to another, one phase holds the Revenue and the other the
BilledFee, and both are counted. Job 31113-02 shows 14,675.00; its invoices are 10,000.00.
All active: app 19,140,485.39, invoices 19,121,678.43, 18,806.96 too high on 19 of 781 jobs. Hot list: 500.00 too high on 1 job. All client jobs
ever: 74,678,380.80 against 74,524,110.29. Fix: use Deltek's own PRSummaryMain.Billed column alone. It equals the invoices to the cent in 57 of
the last 60 months (the other three are off by 18, 300 and 2,400) and in every month of 2025 and 2026.

**P2. Billed P&L expenses (app is wrong).** January to November 2026:

| | App | Deltek | |
|---|---|---|---|
| CAD | 3,131,557.40 | 3,146,641.75 | leaves out expense lines booked through LedgerAR, mostly 18,759.69 of foreign tax withheld (7995) |
| USA (USD) | 262,646.62 | 237,453.96 | counts second copies that Deltek marks "do not post" (SkipGL = Y) |
| All orgs (CAD) | 3,488,756.80 | 3,469,579.14 | |
| Net income, All orgs | 1,020,811.97 | 1,041,349.70 | |

With the fix our figure equals the general ledger to the cent for both orgs. Fix: read all four ledgers and leave out SkipGL = 'Y'. The same mark is on
the 2026 payroll lines with no org, so it also gives a proper reason for the rule that leaves those out.

**P3. GL P&L and the Net Income tile leave out California income tax (Deltek's report table is incomplete).** Account 7955 is on no line of Income
Statement table 1500. Net Income tile: app 1,268,702.09, general ledger 1,220,725.37 (47,976.72 too high). GL P&L, December 2025 to November 2026, All orgs:
874,455.31 against 801,547.07; USA: -53,009.11 against -106,618.11 USD. CAD matches. Fix: Daler adds 7955 to table 1500 in Deltek, and the
app shows a line for any account that is on no line.

**P4. Jobs billed only by the hour have a fee of 0 (needs a decision).** 107 active jobs have no fee in Deltek but have billed 997,925.62 CAD (hot list
361,661.00). The app counts their billing but no fee, so Total Fees, Total Unbilled and Backlog are too low by that much. The dictionary says
Total Fees includes hourly work; the Backlog formula counts it only on tasks below a phase. All active Backlog: app 12,750,673.81; with P1 and P4 corrected
13,767,406.39. Largest: 60058-24, 181,297.38. Fix: where a job has no fee, its fee is what it has billed. Ian or Daler to confirm.

**P5. Two texts are wrong.** The Billed dictionary says account 4500 "does not exist at KOR". It is Dividend Income: 375,193.84 in January to November 2026,
in the GL P&L and in no line of the Billed P&L. And every amount called "issued but not yet posted" is in a month that is already posted (see below).

**P6. Collections runs on the old server.** The installed MCP server (17 October) shows a wrong Original amount on 29 of 366 open invoices (2,720,864.87
in all, against 2,226,564.90) and leaves out one invoice of 1,500.00. This branch's query is right on 366 of 366. Fix: the MCP update already agreed.

## The known open point: "invoiced but not yet posted"

- 286,998.42 on 374 jobs in all (297,002.98 CAD); 13,384.90 on 39 active jobs (14,455.58 CAD); 1,793.43 CAD on the hot list.
- **All of it is in months already posted. No job has an unposted month today.** In 1,161 of 1,263 cases Deltek's Billed column already equals the
  invoice; the gap is mostly reimbursable expenses (account 4220).
- It moves Fee Billed, Unbilled, % Billed, Multiplier, Margin, Profit and Billed/Hours on the Overview; Backlog and Billings To Date; the Clients grid; Forecast
  backlog; Fee remaining in PM Capacity; the Workload Meeting; and the fee credited in Analytics. No Delivery Risk level moves.
- Staff grades: it moves 1 of 20, Andréa Neuviale 71 to 72 without it. The full P1 fix moves 3 instead: Mark Bakhtavar 72 to 71, Rory Beirne 74 to 73,
  James DesRoches 77 to 76.

## Daler's deck (May Financial Performance.pdf)

- Billing totals match to the cent for all five months, CAD and USD, and so do the partners' months, except for one move: job 31130-01 (6,950.00 in January and
  again in February) was John Markulin's in the deck and is Omar's now. The screen groups by today's partner, so history moves when a job changes hands.
- Cash month-ends do not match, and both differences are known: the deck is accounts 1110 and 1170 at 1.378457; the app adds 1120 (Ian's ruling) and uses 1.36.
  May: deck 151,822.46, app 163,508.13. Our own sum on the deck's basis matches it within 4 cents.
- Expenses and net income do not match the deck, because the accountants (DMCL) adjust outside Deltek. That is not an app fault. The deck's Total Income is also
  376,163.57 above its own billings for January to May; Deltek's dividend account holds 375,193.84 for those months.

## Words that mean two things

| Word | Meanings |
|---|---|
| Revenue | Billed P&L: invoices, 4,506,725.58 for January to November. GL P&L: account 4xxx less direct and indirect labour, plus job cost variance, dividends and gains, 4,887,546.19. Executive "Earned": posted fee, with the P1 double count |
| Expenses | Billed P&L includes labour; the GL P&L has labour inside Revenue |
| Net Income | Billed All orgs 1,020,811.97, GL 1,452,471.18, the same 11 months. Causes: dividends, P2, P3 and small items |
| Backlog | Executive 12,750,674 nets jobs billed above their fee; Forecast 13,802,181 counts them as 0 |
| CAD equivalent | 1.36, but 1.378457 in Partner Financials: 2026 billings are 4,506,726 on one screen and 4,513,281 on the other (Partner includes December) |
| AR Outstanding | Executive 2,209,022.09, all numbers. Clients 2,190,012.52, client jobs only. Analytics 2,005,940.04, jobs with hours and a fee. Executive trend: end of November, jobs in scope |
| Billable % / Utilization | Executive 81.6%: active staff, 30 days. Analytics 78.7%: everyone, all years. Performance Summary: BD at half, leave out. Staff Utilization %: all hours worked over 37.5 a week |
| Margin | Overview: billed less timesheet cost, suppliers and overhead. Analytics: billed less hours at today's cost rate, no suppliers or overhead. Clients: as the Overview; timesheet cost (labor codes 10 to 60, up to today) plus the labour posted before 2019 |
| Past due | No open invoice has a due date, so every "past due" age is days since the invoice date |
| Over budget | Overview and Executive: above 100% of the budget. PM and DM scores: above 135% |

## Data quality in Deltek, for Daler

| What | Amount |
|---|---|
| Open invoices with no due date | 409 of 409 lines, 2,209,022.09 CAD |
| Open invoices more than a year old | 104, 1,033,818.50 CAD. Job 31103-01 holds 501,886.89 in its four largest |
| Receivables account 1200.00 (CAD) above the open invoices | 2,094,629.09 against 2,046,944.09: 47,685.00. The USD account agrees. The gap changes every month |
| Allowance for doubtful accounts in the GL, shown on no screen | 1,000,000.00 CAD and 209,166.21 USD |
| Open balances on staff, partner and intercompany numbers, inside AR Outstanding | 10 numbers, 19,009.57 |
| Active jobs with unbilled fee and no time, invoice or opening in 24 months, inside Backlog | 26, 1,887,102.47 CAD |
| Active jobs with no partner or no project manager | 312 of 781; none has a fee or billing, 59 have hours |
| Active jobs with no fee, billing or hours | 283 of 781: they only raise the count of active projects |
| Active jobs billed above their fee | 24, 53,581.88 CAD |
| Account 7955 on no line of table 1500 | 62,609.00 USD, December 2025 to December 2026 |
| Possible duplicate invoice | 30823-01, 00040820 and 00041065, both 1,680.00, 1 July 2025 |
| Invoice in credit | XICAR-CA 00002357, -17.11 |
| Receivable changes that do not add up to the open invoices | 31138-01 by 13,072.50, 30912-01 by -7,773.40 |
| Time dated after today | 38 lines, 75 hours, none on client jobs: holidays and vacation |
| Active jobs with no open date / no client | 42 / 1 |
| Active jobs with drafting hours and no drafting manager | 82 |

## CANNOT BE PROVED FROM DELTEK (10)

| Figure | Why | Who can settle it |
|---|---|---|
| Collections: number of cases (1), active cases (0), legal amounts | Kept in KOR's own database | Whoever runs the cases |
| Executive: AR in collections, regular AR | Split by those cases; zero today | The same |
| Clients: AR in collections, and its 90+ part | The same | The same |
| Overview: weekly portfolio trend. Executive: critical count trend | Counts KOR saved each week; Deltek keeps no history of them | Nobody can rebuild them |
| Workload Meeting: prioritised totals | Priorities are set in the meeting | Jim |

## NOT REACHED (14)

1. Staff Utilization trend arrow. 2. Staff Utilization status word. 3. Partner trend arrow. 4. Clients: tenure, last activity and largest project. 5. Executive: oldest invoice date. 6. Executive trend
texts (top unbilled project, top collection risk). 7. Workload Meeting: next due and past not completed. 8. Workload Meeting: grouping by drafting manager and by drafter. 9. Budgets by the Peers method (not the default). 10. Analytics: peer
medians and percentiles in the detail panel. 11. Analytics: 12-week and yearly billable trend. 12. Project detail window. 13. Staff hours detail window. 14. P&L drill windows (existing
live tests compare them only with the app itself).

Out of the brief's scope: the Fee Bands, Construction Type and YoY Trend tabs of Analytics. Also not looked at: whether the XAML puts each figure under the right label.

## Every figure

A score, budget or forecast is a **KOR method**, not a Deltek figure: its inputs are proved and the published formula was worked again for every person and job. "Sum of n rows" is the
sum of the column, used to compare; it is not always a figure that means something by itself.

### Overview

| Figure | Definition | App | Deltek | Result |
|---|---|---|---|---|
| All active / % Fee Unbilled | Total Unbilled / Total Fees | 0.3998 | 0.4186 | DIFFERS: 1 of 1, cause P1 and P4 |
| All active / Total Fee Billed | Invoiced to date on the scope's jobs, USD at 1.36 | 19140485.39 | 19121678.43 | DIFFERS: 1 of 1, cause P1 |
| All active / Total Fee Billed, posted part | Deltek's posted billing on the scope's jobs, USD at 1.36 | 19126029.81 | 19123554.84 | DIFFERS: 1 of 1, cause P1 |
| All active / Total Fees | Contract fee plus hourly billing, USD at 1.36 | 31891159.20 | 32889084.82 | DIFFERS: 1 of 1, cause P4 |
| All active / Total Unbilled | Total Fees less Total Fee Billed | 12750673.81 | 13767406.39 | DIFFERS: 1 of 1, cause P1 and P4 |
| All active / grid % Billed (sum of 781 rows) | Billed / total fee | 166.9653 | 273.7589 | DIFFERS: 126 of 781, cause P1 and P4 |
| All active / grid Billed/Hours (sum of 781 rows) | Billed / hours on all eight codes, job's currency | 96469.53 | 95790.97 | DIFFERS: 19 of 781, cause P1 |
| All active / grid Fee Billed (sum of 781 rows) | Invoiced to date, job's currency | 18114192.65 | 18095385.69 | DIFFERS: 19 of 781, cause P1 |
| All active / grid Fee/Hours (sum of 781 rows) | Total fee / (engineering + drafting hours), job's currency | 1043132.91 | 1068644.36 | DIFFERS: 103 of 781, cause P4 |
| All active / grid Margin (sum of 781 rows) | Profit / billed | 45.7058 | 44.7396 | DIFFERS: 19 of 781, cause P1 |
| All active / grid Multiplier (sum of 781 rows) | Billed / timesheet cost of codes 10 to 60 | 1676.7443 | 1667.2221 | DIFFERS: 19 of 781, cause P1 |
| All active / grid Profit (sum of 781 rows) | Billed less labour, suppliers and overhead at 1.65 x labour | -2576782.69 | -2595589.65 | DIFFERS: 19 of 781, cause P1 |
| All active / grid Total Fee (sum of 781 rows) | Contract fee plus hourly billing, job's currency | 30684043.20 | 31596608.75 | DIFFERS: 107 of 781, cause P4 |
| Hot list / % Fee Unbilled | Total Unbilled / Total Fees | 0.4113 | 0.4409 | DIFFERS: 1 of 1, cause P1 and P4 |
| Hot list / Total Fee Billed | Invoiced to date on the scope's jobs, USD at 1.36 | 4032837.35 | 4032337.35 | DIFFERS: 1 of 1, cause P1 |
| Hot list / Total Fee Billed, posted part | Deltek's posted billing on the scope's jobs, USD at 1.36 | 4031043.91 | 4032337.35 | DIFFERS: 1 of 1, cause P1 |
| Hot list / Total Fees | Contract fee plus hourly billing, USD at 1.36 | 6850125.00 | 7211786.00 | DIFFERS: 1 of 1, cause P4 |
| Hot list / Total Unbilled | Total Fees less Total Fee Billed | 2817287.65 | 3179448.66 | DIFFERS: 1 of 1, cause P1 and P4 |
| Hot list / grid % Billed (sum of 60 rows) | Billed / total fee | 26.2539 | 31.2508 | DIFFERS: 6 of 60, cause P1 and P4 |
| Hot list / grid Billed/Hours (sum of 60 rows) | Billed / hours on all eight codes, job's currency | 14013.02 | 14012.85 | DIFFERS: 1 of 60, cause P1 |
| Hot list / grid Fee Billed (sum of 60 rows) | Invoiced to date, job's currency | 3670656.15 | 3670156.15 | DIFFERS: 1 of 60, cause P1 |
| Hot list / grid Fee/Hours (sum of 60 rows) | Total fee / (engineering + drafting hours), job's currency | 190322.55 | 191343.04 | DIFFERS: 5 of 60, cause P4 |
| Hot list / grid Margin (sum of 60 rows) | Profit / billed | -1.8530 | -1.8610 | DIFFERS: 1 of 60, cause P1 |
| Hot list / grid Multiplier (sum of 60 rows) | Billed / timesheet cost of codes 10 to 60 | 243.4064 | 243.4025 | DIFFERS: 1 of 60, cause P1 |
| Hot list / grid Profit (sum of 60 rows) | Billed less labour, suppliers and overhead at 1.65 x labour | 121844.48 | 121344.48 | DIFFERS: 1 of 60, cause P1 |
| Hot list / grid Total Fee (sum of 60 rows) | Contract fee plus hourly billing, job's currency | 6463125.00 | 6785300.63 | DIFFERS: 5 of 60, cause P4 |

### Executive

| Figure | Definition | App | Deltek | Result |
|---|---|---|---|---|
| All active / Backlog as shown | Fee less billed, jobs in scope | 12750674.00 | 13767406.39 | DIFFERS: 1 of 1, cause P1 and P4 |
| All active / Backlog by job (sum of 363 rows) | Fee less billed, each job | 12750673.81 | 13767406.39 | DIFFERS: 126 of 363, cause P1 and P4 |
| All active / Billings To Date as shown | Invoiced to date, jobs in scope | 19140485.00 | 19121678.43 | DIFFERS: 1 of 1, cause P1 |
| All active / Billings by job (sum of 368 rows) | Invoiced to date, each job | 19140485.39 | 19121678.43 | DIFFERS: 19 of 368, cause P1 |
| All active / Billings by job, share (sum of 368 rows) | Job's share of the billings | 1.0000 | 1.0000 | DIFFERS: 204 of 368, cause P1 |
| Hot list / Backlog as shown | Fee less billed, jobs in scope | 2817288.00 | 3179448.66 | DIFFERS: 1 of 1, cause P1 and P4 |
| Hot list / Backlog by job (sum of 59 rows) | Fee less billed, each job | 2817287.65 | 3179448.66 | DIFFERS: 6 of 59, cause P1 and P4 |
| Hot list / Billings To Date as shown | Invoiced to date, jobs in scope | 4032837.00 | 4032337.35 | DIFFERS: 1 of 1, cause P1 |
| Hot list / Billings by job (sum of 56 rows) | Invoiced to date, each job | 4032837.35 | 4032337.35 | DIFFERS: 1 of 56, cause P1 |
| Hot list / Billings by job, share (sum of 56 rows) | Job's share of the billings | 1.0000 | 1.0000 | DIFFERS: 37 of 56, cause P1 |
| firm-wide / Net Income 12 months | GL income less expenses, last 12 posted months | 1268702.09 | 1220725.37 | DIFFERS: 1 of 1, cause P3 |
| firm-wide / Net Income 12 months, expenses | GL statement expense section, last 12 posted months | 3642226.20 | 3690202.92 | DIFFERS: 1 of 1, cause P3 |
| firm-wide / Net Income as shown | The tile's text | 1268702.00 | 1220725.37 | DIFFERS: 1 of 1, cause P3 |

### Billed P&L

| Figure | Definition | App | Deltek | Result |
|---|---|---|---|---|
| All orgs / Expenses by account and month (sum of 1034 rows) | Ledger entries on 5xxx to 7xxx, 8200, 8300 (not 7290, 7970) that Deltek posts to the GL | 3488756.80 | 3469579.14 | DIFFERS: 59 of 1045, cause P2 |
| All orgs / Net Income by month (sum of 11 rows) | Revenue + other income less expenses | 1020811.97 | 1041349.70 | DIFFERS: 11 of 11, cause P2 |
| All orgs / Other Income by account and month (sum of 22 rows) | Ledger entries on 8xxx (not 8200, 8300) and 7970, credits positive | 2843.19 | 4203.25 | DIFFERS: 11 of 33, cause P2 |
| All orgs / Total Expenses by month (sum of 11 rows) | Expenses by accounting month | 3488756.80 | 3469579.14 | DIFFERS: 11 of 11, cause P2 |
| All orgs / Total Other Income by month (sum of 11 rows) | Other income by accounting month | 2843.19 | 4203.25 | DIFFERS: 1 of 11, cause P2 |
| All orgs / card Expenses | Range total | 3488756.80 | 3469579.14 | DIFFERS: 1 of 1, cause P2 |
| All orgs / card Net Income | Range total | 1020811.97 | 1041349.70 | DIFFERS: 1 of 1, cause P2 |
| All orgs / card Net Margin | Net income / revenue | 0.2265 | 0.2311 | DIFFERS: 1 of 1, cause P2 |
| All orgs / column Current (sum of 105 rows) | Latest month | 1626048.42 | 1626099.42 | DIFFERS: 5 of 107, cause P2 |
| All orgs / column MoM (sum of 105 rows) | Current less prior | 137332.91 | 137704.06 | DIFFERS: 11 of 107, cause P2 |
| All orgs / column MoMPct (sum of 105 rows) | Change / prior month | 18.5008 | 20.5938 | DIFFERS: 10 of 107, cause P2 |
| All orgs / column PctOfRevenue (sum of 105 rows) | Current / revenue of the month | 3.6811 | 3.6812 | DIFFERS: 5 of 107, cause P2 |
| All orgs / column Prior (sum of 105 rows) | The month before | 1488715.51 | 1488395.36 | DIFFERS: 11 of 107, cause P2 |
| All orgs / column TTM (sum of 105 rows) | 12 months to the latest month | 0.00 | 0.00 | DIFFERS: 2 of 107, cause P2 |
| All orgs / column YTD (sum of 105 rows) | January to the latest month | 17017463.12 | 17002365.63 | DIFFERS: 16 of 107, cause P2 |
| CAD / Expenses by account and month (sum of 1012 rows) | Ledger entries on 5xxx to 7xxx, 8200, 8300 (not 7290, 7970) that Deltek posts to the GL | 3131557.40 | 3146641.75 | DIFFERS: 13 of 1023, cause P2 |
| CAD / Net Income by month (sum of 11 rows) | Revenue + other income less expenses | 870466.43 | 856742.14 | DIFFERS: 4 of 11, cause P2 |
| CAD / Other Income by account and month (sum of 22 rows) | Ledger entries on 8xxx (not 8200, 8300) and 7970, credits positive | 2843.19 | 4203.25 | DIFFERS: 11 of 33, cause P2 |
| CAD / Total Expenses by month (sum of 11 rows) | Expenses by accounting month | 3131557.40 | 3146641.75 | DIFFERS: 4 of 11, cause P2 |
| CAD / Total Other Income by month (sum of 11 rows) | Other income by accounting month | 2843.19 | 4203.25 | DIFFERS: 1 of 11, cause P2 |
| CAD / card Expenses | Range total | 3131557.40 | 3146641.75 | DIFFERS: 1 of 1, cause P2 |
| CAD / card Net Income | Range total | 870466.43 | 856742.14 | DIFFERS: 1 of 1, cause P2 |
| CAD / card Net Margin | Net income / revenue | 0.2177 | 0.2142 | DIFFERS: 1 of 1, cause P2 |
| CAD / column Current (sum of 103 rows) | Latest month | 1533688.13 | 1533688.13 | DIFFERS: 2 of 105, cause P2 |
| CAD / column MoM (sum of 103 rows) | Current less prior | 200795.42 | 197714.77 | DIFFERS: 6 of 105, cause P2 |
| CAD / column MoMPct (sum of 103 rows) | Change / prior month | 20.6389 | 19.6101 | DIFFERS: 6 of 105, cause P2 |
| CAD / column PctOfRevenue (sum of 103 rows) | Current / revenue of the month | 3.7015 | 3.7015 | DIFFERS: 2 of 105, cause P2 |
| CAD / column Prior (sum of 103 rows) | The month before | 1332892.71 | 1335973.36 | DIFFERS: 6 of 105, cause P2 |
| CAD / column TTM (sum of 103 rows) | 12 months to the latest month | 0.00 | 0.00 | DIFFERS: 2 of 105, cause P2 |
| CAD / column YTD (sum of 103 rows) | January to the latest month | 15137628.89 | 15156793.42 | DIFFERS: 7 of 105, cause P2 |
| USA / Expenses by account and month (sum of 176 rows) | Ledger entries on 5xxx to 7xxx, 8200, 8300 (not 7290, 7970) that Deltek posts to the GL | 262646.62 | 237453.96 | DIFFERS: 46 of 176, cause P2 |
| USA / Net Income by month (sum of 11 rows) | Revenue + other income less expenses | 110548.19 | 135740.85 | DIFFERS: 11 of 11, cause P2 |
| USA / Total Expenses by month (sum of 11 rows) | Expenses by accounting month | 262646.62 | 237453.96 | DIFFERS: 11 of 11, cause P2 |
| USA / card Expenses | Range total | 262646.62 | 237453.96 | DIFFERS: 1 of 1, cause P2 |
| USA / card Net Income | Range total | 110548.19 | 135740.85 | DIFFERS: 1 of 1, cause P2 |
| USA / card Net Margin | Net income / revenue | 0.2962 | 0.3637 | DIFFERS: 1 of 1, cause P2 |
| USA / column Current (sum of 23 rows) | Latest month | 67911.98 | 67949.48 | DIFFERS: 3 of 23, cause P2 |
| USA / column MoM (sum of 23 rows) | Current less prior | -46663.61 | -44125.52 | DIFFERS: 7 of 23, cause P2 |
| USA / column MoMPct (sum of 23 rows) | Change / prior month | -6.2300 | -5.2939 | DIFFERS: 3 of 23, cause P2 |
| USA / column PctOfRevenue (sum of 23 rows) | Current / revenue of the month | 3.3720 | 3.3739 | DIFFERS: 3 of 23, cause P2 |
| USA / column Prior (sum of 23 rows) | The month before | 114575.59 | 112075.00 | DIFFERS: 7 of 23, cause P2 |
| USA / column YTD (sum of 23 rows) | January to the latest month | 1382231.05 | 1357038.39 | DIFFERS: 11 of 23, cause P2 |

### GL P&L

| Figure | Definition | App | Deltek | Result |
|---|---|---|---|---|
| All orgs / Net Income by month (sum of 12 rows) | Income plus expenses, by month | 874455.31 | 801547.07 | DIFFERS: 4 of 12, cause P3 |
| All orgs / Total Expenses by month (sum of 12 rows) | GL statement expense sections (types 5 to 7) | -4439690.62 | -4512598.86 | DIFFERS: 4 of 12, cause P3 |
| All orgs / card Expenses | Range total | 4439690.62 | 4512598.86 | DIFFERS: 1 of 1, cause P3 |
| All orgs / card Net Income | Range total | 874455.31 | 801547.07 | DIFFERS: 1 of 1, cause P3 |
| All orgs / card Net Margin | Net income / revenue | 0.1646 | 0.1508 | DIFFERS: 1 of 1, cause P3 |
| All orgs / column TTM (sum of 36 rows) | 12 months to the latest month | 2623365.94 | 2477549.46 | DIFFERS: 2 of 36, cause P3 |
| All orgs / column YTD (sum of 36 rows) | January to the latest month | 4357413.53 | 4285940.09 | DIFFERS: 2 of 36, cause P3 |
| USA / Net Income by month (sum of 12 rows) | Income plus expenses, by month | -53009.11 | -106618.11 | DIFFERS: 4 of 12, cause P3 |
| USA / Total Expenses by month (sum of 12 rows) | GL statement expense sections (types 5 to 7) | -351614.79 | -405223.79 | DIFFERS: 4 of 12, cause P3 |
| USA / card Expenses | Range total | 351614.79 | 405223.79 | DIFFERS: 1 of 1, cause P3 |
| USA / card Net Income | Range total | -53009.11 | -106618.11 | DIFFERS: 1 of 1, cause P3 |
| USA / card Net Margin | Net income / revenue | -0.1775 | -0.3571 | DIFFERS: 1 of 1, cause P3 |
| USA / column TTM (sum of 36 rows) | 12 months to the latest month | -159027.33 | -266245.33 | DIFFERS: 2 of 36, cause P3 |
| USA / column YTD (sum of 36 rows) | January to the latest month | 486053.55 | 433499.55 | DIFFERS: 2 of 36, cause P3 |

### Clients

| Figure | Definition | App | Deltek | Result |
|---|---|---|---|---|
| Clients | Clients with at least one job | 1138 | 1137 | DIFFERS: 1 of 1, cause P1 |
| Lifetime Billed | Invoiced on every client job ever, CAD | 74678380.80 | 74524110.29 | DIFFERS: 1 of 1, cause P1 |
| Lifetime Fee | Fees of every client job ever, CAD | 109689795.51 | 117747735.35 | DIFFERS: 1 of 1, cause P4 |
| Repeat clients % | Clients with two jobs or more / clients | 0.4148 | 0.4142 | DIFFERS: 1 of 1, cause P1 |
| Top client % of total | Largest client's share of lifetime fee | 0.0378 | 0.0355 | DIFFERS: 1 of 1, cause P4 |
| Top client fee | Largest client's lifetime fee | 4142614.39 | 4182843.89 | DIFFERS: 1 of 1, cause P4 |
| client's jobs, Billed (sum of 4160 rows) | Each job's invoices, CAD | 74678380.80 | 74524110.29 | DIFFERS: 299 of 4160, cause P1 |
| client's jobs, Outstanding (sum of 4160 rows) | Each job's open invoices billed to this client | 2190012.52 | 2190012.52 | DIFFERS: 4 of 4160, cause P1 |
| client's jobs, Total Fee (sum of 4160 rows) | Each job's fee, CAD | 109689795.51 | 117747735.35 | DIFFERS: 1311 of 4160, cause P4 |
| grid % Billed (sum of 1140 rows) | Billed / total fee | 844.4501 | 925.8817 | DIFFERS: 515 of 1140, cause P1 and P4 |
| grid Active projects (sum of 1140 rows) | The client's jobs with status Active | 601 | 601 | DIFFERS: 1 of 1140, cause P1 |
| grid Average fee (sum of 1140 rows) | Lifetime fee / jobs | 55472395.87 | 57400821.54 | DIFFERS: 429 of 1140, cause P4 |
| grid Billed (sum of 1140 rows) | Invoiced on all the client's jobs, CAD | 74678380.80 | 74524110.29 | DIFFERS: 212 of 1140, cause P1 |
| grid Lifetime Fee (sum of 1140 rows) | Fees of all the client's jobs, CAD | 109689795.51 | 117747735.35 | DIFFERS: 429 of 1140, cause P4 |
| grid Margin (sum of 1140 rows) | Client profit / billed | -1061.0175 | -1061.9236 | DIFFERS: 212 of 1140, cause P1 |
| grid Multiplier (sum of 1140 rows) | Billed / timesheet cost of labor codes 10 to 60 up to today, plus the labour posted before 2019 | 10508.0713 | 10474.7433 | DIFFERS: 211 of 1140, cause P1 |
| grid Outstanding 90+ (sum of 1140 rows) | Open invoices billed to the client, over 90 days old | 1399208.78 | 1399208.78 | DIFFERS: 1 of 1140, cause P1 |
| grid Outstanding (sum of 1140 rows) | Open invoices billed to the client | 2190012.52 | 2190012.52 | DIFFERS: 1 of 1140, cause P1 |
| grid Profit (sum of 1140 rows) | Billed less labour, suppliers and overhead at 1.65 x labour | 968958.18 | 814916.00 | DIFFERS: 212 of 1140, cause P1 |
| grid Projects (sum of 1140 rows) | Jobs whose client this is (most recent invoice's client, else the job's) | 4156 | 4152 | DIFFERS: 1 of 1140, cause P1 |

### Forecast

| Figure | Definition | App | Deltek | Result |
|---|---|---|---|---|
| All active / Backlog | Fee less billed, jobs billed above their fee counted as 0 | 13802181.31 | 13820083.41 | DIFFERS: 1 of 1, cause P1 |
| All active / Months of runway, KOR method | KOR method: backlog / monthly pace (all active only) | 35.0876 | 35.1249 | DIFFERS: 1 of 1, cause P1 |
| All active / Next 12 months, KOR method | KOR method: 12 projected months | 4428052.01 | 4420746.73 | DIFFERS: 1 of 1, cause P1 |
| All active / Next 3 months, KOR method | KOR method: first 3 projected months | 1181952.38 | 1180789.56 | DIFFERS: 1 of 1, cause P1 |
| All active / Trailing 12 months | Client invoices, 12 latest complete months | 4876355.48 | 4873870.58 | DIFFERS: 1 of 1, cause P1 |
| All active / Trailing 3 months | Client invoices, 3 latest complete months | 1192413.63 | 1192648.55 | DIFFERS: 1 of 1, cause P1 |
| All active / chart, months billed (sum of 24 rows) | Client invoices by month, 24 months, CAD | 10068547.98 | 10058124.83 | DIFFERS: 21 of 24, cause P1 |
| All active / chart, months projected, KOR method (sum of 12 rows) | KOR method: pace + trend x season, 12 months ahead | 4428052.01 | 4420746.73 | DIFFERS: 12 of 12, cause P1 |
| Hot list / Backlog | Fee less billed, jobs billed above their fee counted as 0 | 3184735.66 | 3185235.66 | DIFFERS: 1 of 1, cause P1 |
| Hot list / Next 12 months, KOR method | KOR method: 12 projected months | 4428052.01 | 4420746.73 | DIFFERS: 1 of 1, cause P1 |
| Hot list / Next 3 months, KOR method | KOR method: first 3 projected months | 1181952.38 | 1180789.56 | DIFFERS: 1 of 1, cause P1 |
| Hot list / Trailing 12 months | Client invoices, 12 latest complete months | 4876355.48 | 4873870.58 | DIFFERS: 1 of 1, cause P1 |
| Hot list / Trailing 3 months | Client invoices, 3 latest complete months | 1192413.63 | 1192648.55 | DIFFERS: 1 of 1, cause P1 |
| Hot list / chart, months billed (sum of 24 rows) | Client invoices by month, 24 months, CAD | 10068547.98 | 10058124.83 | DIFFERS: 21 of 24, cause P1 |
| Hot list / chart, months projected, KOR method (sum of 12 rows) | KOR method: pace + trend x season, 12 months ahead | 4428052.01 | 4420746.73 | DIFFERS: 12 of 12, cause P1 |

### Collections

| Figure | Definition | App | Deltek | Result |
|---|---|---|---|---|
| installed server / Original (sum of 365 rows) | Amount issued on the invoice (LedgerAR) | 2720864.87 | 2226564.90 | DIFFERS: 30 of 366, cause P6 |
| installed server / Outstanding (sum of 365 rows) | Open balance of each invoice still owed | 2164636.20 | 2166136.20 | DIFFERS: 1 of 366, cause P6 |

### PM Capacity

| Figure | Definition | App | Deltek | Result |
|---|---|---|---|---|
| All active / Fee remaining | Fee less billed, all jobs in scope, CAD | 12750673.81 | 13767406.39 | DIFFERS: 1 of 1, cause P1 and P4 |
| Hot list / Fee remaining | Fee less billed, all jobs in scope, CAD | 2817287.65 | 3179448.66 | DIFFERS: 1 of 1, cause P1 and P4 |

### Workload Meeting

| Figure | Definition | App | Deltek | Result |
|---|---|---|---|---|
| All active / PM group fee (sum of 13 rows) | Fees of the manager's jobs, CAD | 31891159.20 | 32889084.82 | DIFFERS: 8 of 13, cause P4 |
| All active / PM group unbilled (sum of 13 rows) | Fee less billed, the manager's jobs | 12750673.81 | 13767406.39 | DIFFERS: 9 of 13, cause P1 and P4 |
| All active / job % billed (sum of 781 rows) | Billed / fee | 166.9653 | 273.7589 | DIFFERS: 126 of 781, cause P1 and P4 |
| All active / job Billed / cost (sum of 781 rows) | Billed / labour cost | 1675.5015 | 1665.9793 | DIFFERS: 19 of 781, cause P1 |
| All active / job Billed / earned (sum of 781 rows) | Billed / earned | 451.9295 | 449.3631 | DIFFERS: 19 of 781, cause P1 |
| All active / job Billed per hour (sum of 781 rows) | Billed / hours on all eight codes, CAD | 98486.15 | 97807.59 | DIFFERS: 19 of 781, cause P1 |
| All active / job Fee (sum of 781 rows) | Contract fee plus hourly billing, CAD | 31891159.20 | 32889084.82 | DIFFERS: 107 of 781, cause P4 |
| All active / job Fee per hour (sum of 781 rows) | Fee / (engineering + drafting hours), CAD | 1047537.81 | 1073574.63 | DIFFERS: 103 of 781, cause P4 |
| All active / job Original fee (sum of 781 rows) | Contract fee plus hourly billing, less the extras (phases starting with X), CAD | 29474308.01 | 30472233.63 | DIFFERS: 107 of 781, cause P4 |
| Hot list / PM group fee (sum of 9 rows) | Fees of the manager's jobs, CAD | 6850125.00 | 7211786.00 | DIFFERS: 1 of 9, cause P4 |
| Hot list / PM group unbilled (sum of 9 rows) | Fee less billed, the manager's jobs | 2817287.65 | 3179448.66 | DIFFERS: 2 of 9, cause P1 and P4 |
| Hot list / job % billed (sum of 60 rows) | Billed / fee | 26.2539 | 31.2508 | DIFFERS: 6 of 60, cause P1 and P4 |
| Hot list / job Billed / cost (sum of 60 rows) | Billed / labour cost | 243.4064 | 243.4025 | DIFFERS: 1 of 60, cause P1 |
| Hot list / job Billed / earned (sum of 60 rows) | Billed / earned | 64.9992 | 64.9979 | DIFFERS: 1 of 60, cause P1 |
| Hot list / job Billed per hour (sum of 60 rows) | Billed / hours on all eight codes, CAD | 14272.27 | 14272.10 | DIFFERS: 1 of 60, cause P1 |
| Hot list / job Fee (sum of 60 rows) | Contract fee plus hourly billing, CAD | 6850125.00 | 7211786.00 | DIFFERS: 5 of 60, cause P4 |
| Hot list / job Fee per hour (sum of 60 rows) | Fee / (engineering + drafting hours), CAD | 190539.91 | 191634.83 | DIFFERS: 5 of 60, cause P4 |
| Hot list / job Original fee (sum of 60 rows) | Contract fee plus hourly billing, less the extras (phases starting with X), CAD | 6220500.00 | 6582161.00 | DIFFERS: 5 of 60, cause P4 |

### Analytics

| Figure | Definition | App | Deltek | Result |
|---|---|---|---|---|
| DM Summary / % Billed (sum of 14 rows) | Billed / fee | 11.1902 | 11.1767 | DIFFERS: 11 of 14, cause P1 |
| PM Summary / % Billed (sum of 16 rows) | Billed / fee | 12.5240 | 12.5010 | DIFFERS: 12 of 16, cause P1 |
| Performance Summary / Fee credited (sum of 20 rows) | Hours in 24 months x each job's billed per production hour | 9913710.15 | 9895406.51 | DIFFERS: 20 of 20, cause P1 |
| Performance Summary / Score, KOR method (sum of 20 rows) | KOR method: published formula, worked again for every person | 1483 | 1480 | DIFFERS: 3 of 20, cause P1 |
| Performance Summary / Value index, KOR method (sum of 20 rows) | KOR method: effect on billed per hour, teammates held constant | 18.8872 | 18.8969 | DIFFERS: 20 of 20, cause P1 |
| project totals / every job, Billed (sum of 10019 rows) | Each job, all 10,019 client jobs | 74678380.80 | 74524110.29 | DIFFERS: 296 of 10019, cause P1 |
| project totals / every job, Margin (posted billing less cost) (sum of 10019 rows) | Posted billing less that cost | 18096385.32 | 18285250.23 | DIFFERS: 418 of 10019, cause P1 |

### Overview

| Figure | Definition | App | Deltek | Result |
|---|---|---|---|---|
| All active / % Hours Spent | Engineering + checking + drafting hours, rejected lines out | 0.7983 | 0.7983 | MATCHES |
| All active / At Risk count | Jobs at this Delivery Risk level (KOR method on proved inputs) | 41 | 41 | MATCHES |
| All active / Critical count | Jobs at this Delivery Risk level (KOR method on proved inputs) | 66 | 66 | MATCHES |
| All active / High Confidence count | Jobs at this Delivery Risk level (KOR method on proved inputs) | 154 | 154 | MATCHES |
| All active / Hours Budgeted | KOR method: fee / 185 per hour, split by 474 and 655 | 172384.64 | 172384.64 | MATCHES |
| All active / Hours Remaining | Hours Budgeted less Hours Spent | 34769.14 | 34769.14 | MATCHES |
| All active / Hours Spent | Engineering + checking + drafting hours, rejected lines out | 137615.50 | 137615.50 | MATCHES |
| All active / Projects | Active client jobs in the scope (status A; no 99, 9+letter or letter numbers) | 781 | 781 | MATCHES |
| All active / Risk Exposure fee | Total fee of the jobs rated Critical | 7350650.19 | 7350650.19 | MATCHES |
| All active / Team Days Remaining | Hours Remaining / 7.5 / 35 | 132.45 | 132.45 | MATCHES |
| All active / Watch count | Jobs at this Delivery Risk level (KOR method on proved inputs) | 33 | 33 | MATCHES |
| All active / capacity Delivery Risk level (sum of 781 rows) | KOR method: hours used % less billed % (over 50 points Critical, over 15 At Risk) | 2517 | 2517 | MATCHES |
| All active / capacity Draft % used (sum of 781 rows) | Drafting hours / drafting budget | 217.6844 | 217.6844 | MATCHES |
| All active / capacity Draft remaining (sum of 781 rows) | Drafting budget less drafting hours | 14478.07 | 14478.07 | MATCHES |
| All active / capacity Draft risk status (sum of 781 rows) | Over budget, At risk (under 15% left), Healthy, No budget: drafting | 1870 | 1870 | MATCHES |
| All active / capacity Eng % used (sum of 781 rows) | Engineering hours / engineering budget | 216.2730 | 216.2730 | MATCHES |
| All active / capacity Eng remaining (sum of 781 rows) | Engineering budget less engineering hours | 20291.08 | 20291.08 | MATCHES |
| All active / capacity Eng risk status (sum of 781 rows) | Over budget, At risk (under 15% left), Healthy, No budget: engineering | 1855 | 1855 | MATCHES |
| All active / grid # Insp (sum of 781 rows) | Days with inspection time (code 40), to today | 4919 | 4919 | MATCHES |
| All active / grid # Insp last month (sum of 781 rows) | Days with inspection time last calendar month | 173 | 173 | MATCHES |
| All active / grid Draft % (sum of 781 rows) | Drafting hours / budget | 217.6844 | 217.6844 | MATCHES |
| All active / grid Draft Budget (sum of 781 rows) | KOR method: drafting share of fee / 185 | 72374.07 | 72374.07 | MATCHES |
| All active / grid Draft hours (sum of 781 rows) | Timesheet hours on code 20 | 57896.00 | 57896.00 | MATCHES |
| All active / grid Eng % (sum of 781 rows) | Engineering hours / budget | 216.2730 | 216.2730 | MATCHES |
| All active / grid Eng Budget (sum of 781 rows) | KOR method: engineering share of fee / 185 | 100010.58 | 100010.58 | MATCHES |
| All active / grid Eng hours (sum of 781 rows) | Timesheet hours on codes 10 and 30 | 79719.50 | 79719.50 | MATCHES |
| All active / grid Insp hours (sum of 781 rows) | Timesheet hours on code 40 | 8258.50 | 8258.50 | MATCHES |
| All active / grid Sub Cost (sum of 781 rows) | Supplier invoices on the job (apDetail) | 682441.97 | 682441.97 | MATCHES |
| Hot list / % Hours Spent | Engineering + checking + drafting hours, rejected lines out | 0.7036 | 0.7036 | MATCHES |
| Hot list / At Risk count | Jobs at this Delivery Risk level (KOR method on proved inputs) | 10 | 10 | MATCHES |
| Hot list / Critical count | Jobs at this Delivery Risk level (KOR method on proved inputs) | 10 | 10 | MATCHES |
| Hot list / High Confidence count | Jobs at this Delivery Risk level (KOR method on proved inputs) | 25 | 25 | MATCHES |
| Hot list / Hours Budgeted | KOR method: fee / 185 per hour, split by 474 and 655 | 37027.70 | 37027.70 | MATCHES |
| Hot list / Hours Remaining | Hours Budgeted less Hours Spent | 10976.20 | 10976.20 | MATCHES |
| Hot list / Hours Spent | Engineering + checking + drafting hours, rejected lines out | 26051.50 | 26051.50 | MATCHES |
| Hot list / Projects | Active client jobs in the scope (status A; no 99, 9+letter or letter numbers) | 60 | 60 | MATCHES |
| Hot list / Risk Exposure fee | Total fee of the jobs rated Critical | 640150.00 | 640150.00 | MATCHES |
| Hot list / Team Days Remaining | Hours Remaining / 7.5 / 35 | 41.81 | 41.81 | MATCHES |
| Hot list / Watch count | Jobs at this Delivery Risk level (KOR method on proved inputs) | 9 | 9 | MATCHES |
| Hot list / capacity Delivery Risk level (sum of 60 rows) | KOR method: hours used % less billed % (over 50 points Critical, over 15 At Risk) | 127 | 127 | MATCHES |
| Hot list / capacity Draft % used (sum of 60 rows) | Drafting hours / drafting budget | 39.6809 | 39.6809 | MATCHES |
| Hot list / capacity Draft remaining (sum of 60 rows) | Drafting budget less drafting hours | 4344.73 | 4344.73 | MATCHES |
| Hot list / capacity Draft risk status (sum of 60 rows) | Over budget, At risk (under 15% left), Healthy, No budget: drafting | 98 | 98 | MATCHES |
| Hot list / capacity Eng % used (sum of 60 rows) | Engineering hours / engineering budget | 37.4971 | 37.4971 | MATCHES |
| Hot list / capacity Eng remaining (sum of 60 rows) | Engineering budget less engineering hours | 6631.47 | 6631.47 | MATCHES |
| Hot list / capacity Eng risk status (sum of 60 rows) | Over budget, At risk (under 15% left), Healthy, No budget: engineering | 94 | 94 | MATCHES |
| Hot list / grid # Insp (sum of 60 rows) | Days with inspection time (code 40), to today | 166 | 166 | MATCHES |
| Hot list / grid # Insp last month (sum of 60 rows) | Days with inspection time last calendar month | 12 | 12 | MATCHES |
| Hot list / grid Draft % (sum of 60 rows) | Drafting hours / budget | 39.6809 | 39.6809 | MATCHES |
| Hot list / grid Draft Budget (sum of 60 rows) | KOR method: drafting share of fee / 185 | 15545.73 | 15545.73 | MATCHES |
| Hot list / grid Draft hours (sum of 60 rows) | Timesheet hours on code 20 | 11201.00 | 11201.00 | MATCHES |
| Hot list / grid Eng % (sum of 60 rows) | Engineering hours / budget | 37.4971 | 37.4971 | MATCHES |
| Hot list / grid Eng Budget (sum of 60 rows) | KOR method: engineering share of fee / 185 | 21481.97 | 21481.97 | MATCHES |
| Hot list / grid Eng hours (sum of 60 rows) | Timesheet hours on codes 10 and 30 | 14850.50 | 14850.50 | MATCHES |
| Hot list / grid Insp hours (sum of 60 rows) | Timesheet hours on code 40 | 287.50 | 287.50 | MATCHES |
| Hot list / grid Sub Cost (sum of 60 rows) | Supplier invoices on the job (apDetail) | 11880.26 | 11880.26 | MATCHES |

### Executive

| Figure | Definition | App | Deltek | Result |
|---|---|---|---|---|
| All active / AR Outstanding (Recent Months) as shown | Receivables at the end of the last closed month, jobs in scope | 1684884.00 | 1684884.14 | MATCHES |
| All active / AR of the jobs in scope | Open invoices today, jobs in scope | 1359461.79 | 1359461.79 | MATCHES |
| All active / AR trend (sum of 12 rows) | Running total of Deltek's AR changes, 12 month-ends | 20068448.77 | 20068448.77 | MATCHES |
| All active / Alert Billing Lagging Burn, jobs listed | Jobs passing that test on their own | 105 | 105 | MATCHES |
| All active / Alert Billing Lagging Burn, shown or not | Shown when hours used % is 15 points ahead of billed %, from 60% | 1 | 1 | MATCHES |
| All active / Alert Projects Over Budget | Active jobs with more engineering hours than the engineering budget | 87 | 87 | MATCHES |
| All active / Collection exposure | AR of the jobs in scope / invoiced in the last 3 periods | 1.2201 | 1.2201 | MATCHES |
| All active / Earned by job, last 3 periods (sum of 169 rows) | Deltek posted fee (BilledFee, else Revenue), each job | 1113990.48 | 1113990.48 | MATCHES |
| All active / Earned trend (sum of 12 rows) | The same, last 12 closed months | 4356130.48 | 4356130.48 | MATCHES |
| All active / Earned, last 3 periods | Deltek posted fee (BilledFee, else Revenue), jobs in scope | 1113990.48 | 1113990.48 | MATCHES |
| All active / Earned, latest period | Deltek posted fee (BilledFee, else Revenue), jobs in scope | 429165.64 | 429165.64 | MATCHES |
| All active / Invoiced by job, last 3 periods (sum of 169 rows) | Deltek Billed column, each job | 1114225.40 | 1114225.40 | MATCHES |
| All active / Invoiced trend (sum of 12 rows) | The same, last 12 closed months | 4353585.41 | 4353585.41 | MATCHES |
| All active / Invoiced, last 3 periods | Deltek Billed column, jobs in scope | 1114225.40 | 1114225.40 | MATCHES |
| All active / Invoiced, latest period | Deltek Billed column, jobs in scope | 429202.82 | 429202.82 | MATCHES |
| All active / Latest period | Last closed month with postings | 202611 | 202611 | MATCHES |
| All active / Over budget by job, hours over (sum of 87 rows) | Engineering hours above the budget | 21919.59 | 21919.59 | MATCHES |
| All active / Portfolio Delivery Risk | Jobs rated Critical or At Risk | 107 | 107 | MATCHES |
| All active / Projects Over Budget | Active jobs with more engineering hours than the engineering budget | 87 | 87 | MATCHES |
| All active / Real-time invoiced since the latest period | Invoices dated in later periods, jobs in scope | -360.00 | -360.00 | MATCHES |
| All active / Unbilled gap, last 3 periods | Earned less invoiced | -234.92 | -234.92 | MATCHES |
| Hot list / AR Outstanding (Recent Months) as shown | Receivables at the end of the last closed month, jobs in scope | 726326.00 | 726326.42 | MATCHES |
| Hot list / AR of the jobs in scope | Open invoices today, jobs in scope | 593283.92 | 593283.92 | MATCHES |
| Hot list / AR trend (sum of 12 rows) | Running total of Deltek's AR changes, 12 month-ends | 6478668.61 | 6478668.61 | MATCHES |
| Hot list / Alert Billing Lagging Burn, jobs listed | Jobs passing that test on their own | 0 | 0 | MATCHES |
| Hot list / Alert Billing Lagging Burn, shown or not | Shown when hours used % is 15 points ahead of billed %, from 60% | 0 | 0 | MATCHES |
| Hot list / Alert Projects Over Budget | Active jobs with more engineering hours than the engineering budget | 14 | 14 | MATCHES |
| Hot list / Collection exposure | AR of the jobs in scope / invoiced in the last 3 periods | 0.9404 | 0.9404 | MATCHES |
| Hot list / Earned by job, last 3 periods (sum of 40 rows) | Deltek posted fee (BilledFee, else Revenue), each job | 630694.48 | 630694.48 | MATCHES |
| Hot list / Earned trend (sum of 12 rows) | The same, last 12 closed months | 1811428.35 | 1811428.35 | MATCHES |
| Hot list / Earned, last 3 periods | Deltek posted fee (BilledFee, else Revenue), jobs in scope | 630694.48 | 630694.48 | MATCHES |
| Hot list / Earned, latest period | Deltek posted fee (BilledFee, else Revenue), jobs in scope | 285381.68 | 285381.68 | MATCHES |
| Hot list / Invoiced by job, last 3 periods (sum of 40 rows) | Deltek Billed column, each job | 630892.22 | 630892.22 | MATCHES |
| Hot list / Invoiced trend (sum of 12 rows) | The same, last 12 closed months | 1811951.62 | 1811951.62 | MATCHES |
| Hot list / Invoiced, last 3 periods | Deltek Billed column, jobs in scope | 630892.22 | 630892.22 | MATCHES |
| Hot list / Invoiced, latest period | Deltek Billed column, jobs in scope | 285381.68 | 285381.68 | MATCHES |
| Hot list / Latest period | Last closed month with postings | 202611 | 202611 | MATCHES |
| Hot list / Over budget by job, hours over (sum of 14 rows) | Engineering hours above the budget | 2208.24 | 2208.24 | MATCHES |
| Hot list / Portfolio Delivery Risk | Jobs rated Critical or At Risk | 20 | 20 | MATCHES |
| Hot list / Projects Over Budget | Active jobs with more engineering hours than the engineering budget | 14 | 14 | MATCHES |
| Hot list / Real-time invoiced since the latest period | Invoices dated in later periods, jobs in scope | 17100.00 | 17100.00 | MATCHES |
| Hot list / Unbilled gap, last 3 periods | Earned less invoiced | -197.74 | -197.74 | MATCHES |
| firm-wide / AR Outstanding | All open invoice balances, USD jobs at 1.36 | 2209022.09 | 2209022.09 | MATCHES |
| firm-wide / AR Outstanding as shown | All open invoice balances, USD jobs at 1.36 | 2209022.00 | 2209022.09 | MATCHES |
| firm-wide / AR by invoice (sum of 374 rows) | Open balance of each invoice, CAD | 2209022.09 | 2209022.09 | MATCHES |
| firm-wide / AR by job, 0-30 (sum of 201 rows) | The same, by age from the due date, else the invoice date | 437861.95 | 437861.95 | MATCHES |
| firm-wide / AR by job, 31-60 (sum of 201 rows) | The same, by age from the due date, else the invoice date | 212080.04 | 212080.04 | MATCHES |
| firm-wide / AR by job, 61-90 (sum of 201 rows) | The same, by age from the due date, else the invoice date | 140861.75 | 140861.75 | MATCHES |
| firm-wide / AR by job, 90+ (sum of 201 rows) | The same, by age from the due date, else the invoice date | 1418218.35 | 1418218.35 | MATCHES |
| firm-wide / AR by job, total (sum of 201 rows) | Open invoices of the job, CAD | 2209022.09 | 2209022.09 | MATCHES |
| firm-wide / AR over 60 days | Open invoices more than 60 days old, firm-wide | 1559080.10 | 1559080.10 | MATCHES |
| firm-wide / AR over 60 days as shown | Open invoices more than 60 days old, firm-wide | 1559080.00 | 1559080.10 | MATCHES |
| firm-wide / AR, CAD jobs | Open invoices on CAD jobs | 2046944.09 | 2046944.09 | MATCHES |
| firm-wide / AR, USD jobs | Open invoices on USD jobs, USD | 119175.00 | 119175.00 | MATCHES |
| firm-wide / Alert AR over 60 days | Open invoices more than 60 days old, firm-wide | 1559080.00 | 1559080.10 | MATCHES |
| firm-wide / Cash Position | 1110 + 1120 + 1170 at 1.36 | 279881.25 | 279881.25 | MATCHES |
| firm-wide / Cash Position as shown | 1110 + 1120 + 1170 at 1.36 | 279881.00 | 279881.25 | MATCHES |
| firm-wide / Cash by account (sum of 3 rows) | 1110, 1120, 1170: GL summary plus later ledger lines to today | 216871.25 | 216871.25 | MATCHES |
| firm-wide / Cash month-ends (sum of 12 rows) | GL summary balance at each month end, CAD at 1.36 | 2460087.88 | 2460087.88 | MATCHES |
| firm-wide / Cash, CAD accounts | 1110 + 1120 | 41843.47 | 41843.47 | MATCHES |
| firm-wide / Cash, USD accounts | 1170, in USD | 175027.78 | 175027.78 | MATCHES |
| firm-wide / Cash, not yet in the summary | Ledger lines of the last 3 periods not in the GL summary | 14437.50 | 14437.50 | MATCHES |
| firm-wide / Days Sales Outstanding | AR Outstanding / 12-month revenue x 365 | 164.4711 | 164.4711 | MATCHES |
| firm-wide / Direct labour cost, 12 months | Timesheet cost on client jobs, codes other than 70 and 80, same months | 2151727.62 | 2151727.62 | MATCHES |
| firm-wide / Labor Margin as shown | Net service revenue less direct labour cost | 2750611.00 | 2750610.97 | MATCHES |
| firm-wide / Liquidity as shown | Cash Position + AR Outstanding | 2488903.00 | 2488903.34 | MATCHES |
| firm-wide / Net Income 12 months, revenue | GL statement income sections, last 12 posted months | 4910928.28 | 4910928.28 | MATCHES |
| firm-wide / Net Multiplier | Net service revenue / direct labour cost | 2.2783 | 2.2783 | MATCHES |
| firm-wide / Net Multiplier as shown | Net service revenue / direct labour cost | 2.28 | 2.28 | MATCHES |
| firm-wide / Net service revenue, 12 months | Invoices of the 12 whole months before this one | 4902338.58 | 4902338.58 | MATCHES |
| firm-wide / Utilization | Billable hours / all hours, active staff, the 30 days before today | 0.8161 | 0.8161 | MATCHES |
| firm-wide / Utilization as shown | Billable hours / all hours, active staff, the 30 days before today | 0.8160 | 0.8161 | MATCHES |
| firm-wide / Utilization billable hours | Hours on client jobs other than codes 70 and 80, last 30 days | 2567.50 | 2567.50 | MATCHES |
| firm-wide / Utilization by job, billable (sum of 161 rows) | The same, by job | 2567.50 | 2567.50 | MATCHES |
| firm-wide / Utilization by job, total (sum of 161 rows) | The same, by job | 3146.00 | 3146.00 | MATCHES |
| firm-wide / Utilization total hours | All hours of active staff, last 30 days | 3146.00 | 3146.00 | MATCHES |

### Billed P&L

| Figure | Definition | App | Deltek | Result |
|---|---|---|---|---|
| All orgs / Revenue by account and month (sum of 55 rows) | Invoices on 4001, 4003, 4210, 4220, 4240 | 4506725.58 | 4506725.58 | MATCHES |
| All orgs / Total Revenue by month (sum of 11 rows) | Invoices by accounting month | 4506725.58 | 4506725.58 | MATCHES |
| All orgs / card Revenue | Range total | 4506725.58 | 4506725.58 | MATCHES |
| All orgs / reconciliation, difference | Billed less posted | 0.00 | 0.00 | MATCHES |
| All orgs / reconciliation, posted | The same revenue accounts in the GL summary | 4506725.58 | 4506725.58 | MATCHES |
| BCC / Net Income by month (sum of 11 rows) | Revenue + other income less expenses | 0.00 | 0.00 | MATCHES |
| BCC / Total Expenses by month (sum of 11 rows) | Expenses by accounting month | 0.00 | 0.00 | MATCHES |
| BCC / Total Other Income by month (sum of 11 rows) | Other income by accounting month | 0.00 | 0.00 | MATCHES |
| BCC / Total Revenue by month (sum of 11 rows) | Invoices by accounting month | 0.00 | 0.00 | MATCHES |
| BCC / card Expenses | Range total | 0.00 | 0.00 | MATCHES |
| BCC / card Net Income | Range total | 0.00 | 0.00 | MATCHES |
| BCC / card Net Margin | Net income / revenue | 0.0000 | 0.0000 | MATCHES |
| BCC / card Revenue | Range total | 0.00 | 0.00 | MATCHES |
| BCC / column Current (sum of 4 rows) | Latest month | 0.00 | 0.00 | MATCHES |
| BCC / column MoM (sum of 4 rows) | Current less prior | 0.00 | 0.00 | MATCHES |
| BCC / column MoMPct (sum of 4 rows) | Change / prior month | 0.0000 | 0.0000 | MATCHES |
| BCC / column PctOfRevenue (sum of 4 rows) | Current / revenue of the month | 0.0000 | 0.0000 | MATCHES |
| BCC / column Prior (sum of 4 rows) | The month before | 0.00 | 0.00 | MATCHES |
| BCC / column TTM (sum of 4 rows) | 12 months to the latest month | 0.00 | 0.00 | MATCHES |
| BCC / column YTD (sum of 4 rows) | January to the latest month | 0.00 | 0.00 | MATCHES |
| BCC / reconciliation, difference | Billed less posted | 0.00 | 0.00 | MATCHES |
| BCC / reconciliation, posted | The same revenue accounts in the GL summary | 0.00 | 0.00 | MATCHES |
| CAD / Revenue by account and month (sum of 55 rows) | Invoices on 4001, 4003, 4210, 4220, 4240 | 3999180.64 | 3999180.64 | MATCHES |
| CAD / Total Revenue by month (sum of 11 rows) | Invoices by accounting month | 3999180.64 | 3999180.64 | MATCHES |
| CAD / card Revenue | Range total | 3999180.64 | 3999180.64 | MATCHES |
| CAD / reconciliation, difference | Billed less posted | 0.00 | 0.00 | MATCHES |
| CAD / reconciliation, posted | The same revenue accounts in the GL summary | 3999180.64 | 3999180.64 | MATCHES |
| USA / Revenue by account and month (sum of 33 rows) | Invoices on 4001, 4003, 4210, 4220, 4240 | 373194.81 | 373194.81 | MATCHES |
| USA / Total Other Income by month (sum of 11 rows) | Other income by accounting month | 0.00 | 0.00 | MATCHES |
| USA / Total Revenue by month (sum of 11 rows) | Invoices by accounting month | 373194.81 | 373194.81 | MATCHES |
| USA / card Revenue | Range total | 373194.81 | 373194.81 | MATCHES |
| USA / column TTM (sum of 23 rows) | 12 months to the latest month | 0.00 | 0.00 | MATCHES |
| USA / reconciliation, difference | Billed less posted | 0.00 | 0.00 | MATCHES |
| USA / reconciliation, posted | The same revenue accounts in the GL summary | 373194.81 | 373194.81 | MATCHES |

### GL P&L

| Figure | Definition | App | Deltek | Result |
|---|---|---|---|---|
| All orgs / Total Revenue by month (sum of 12 rows) | GL statement income sections (types 4 and 8) | 5314145.94 | 5314145.94 | MATCHES |
| All orgs / card Revenue | Range total | 5314145.94 | 5314145.94 | MATCHES |
| All orgs / column Current (sum of 36 rows) | Latest month | 422839.85 | 422839.85 | MATCHES |
| All orgs / column MoM (sum of 36 rows) | Current less prior | 151829.00 | 151829.00 | MATCHES |
| All orgs / column MoMPct (sum of 36 rows) | Change / prior month | 8.6677 | 8.6677 | MATCHES |
| All orgs / column PctOfRevenue (sum of 36 rows) | Current / revenue of the month | 0.9563 | 0.9563 | MATCHES |
| All orgs / column Prior (sum of 36 rows) | The month before | 271010.85 | 271010.85 | MATCHES |
| All orgs / lines by month (sum of 396 rows) | GL statement lines by month: GL summary over each line's account ranges | 874455.31 | 874455.31 | MATCHES |
| All orgs / section totals by month (sum of 48 rows) | GL statement sections by month | 874455.31 | 874455.31 | MATCHES |
| CAD / Net Income by month (sum of 12 rows) | Income plus expenses, by month | 946547.70 | 946547.70 | MATCHES |
| CAD / Total Expenses by month (sum of 12 rows) | GL statement expense sections (types 5 to 7) | -3961494.51 | -3961494.51 | MATCHES |
| CAD / Total Revenue by month (sum of 12 rows) | GL statement income sections (types 4 and 8) | 4908042.21 | 4908042.21 | MATCHES |
| CAD / card Expenses | Range total | 3961494.51 | 3961494.51 | MATCHES |
| CAD / card Net Income | Range total | 946547.70 | 946547.70 | MATCHES |
| CAD / card Net Margin | Net income / revenue | 0.1929 | 0.1929 | MATCHES |
| CAD / card Revenue | Range total | 4908042.21 | 4908042.21 | MATCHES |
| CAD / column Current (sum of 36 rows) | Latest month | 371388.93 | 371388.93 | MATCHES |
| CAD / column MoM (sum of 36 rows) | Current less prior | 204356.88 | 204356.88 | MATCHES |
| CAD / column MoMPct (sum of 36 rows) | Change / prior month | 12.6349 | 12.6349 | MATCHES |
| CAD / column PctOfRevenue (sum of 36 rows) | Current / revenue of the month | 0.8741 | 0.8741 | MATCHES |
| CAD / column Prior (sum of 36 rows) | The month before | 167032.05 | 167032.05 | MATCHES |
| CAD / column TTM (sum of 36 rows) | 12 months to the latest month | 2839643.11 | 2839643.11 | MATCHES |
| CAD / column YTD (sum of 36 rows) | January to the latest month | 3696380.70 | 3696380.70 | MATCHES |
| CAD / lines by month (sum of 396 rows) | GL statement lines by month: GL summary over each line's account ranges | 946547.70 | 946547.70 | MATCHES |
| CAD / section totals by month (sum of 48 rows) | GL statement sections by month | 946547.70 | 946547.70 | MATCHES |
| USA / Total Revenue by month (sum of 12 rows) | GL statement income sections (types 4 and 8) | 298605.68 | 298605.68 | MATCHES |
| USA / card Revenue | Range total | 298605.68 | 298605.68 | MATCHES |
| USA / column Current (sum of 36 rows) | Latest month | 37831.56 | 37831.56 | MATCHES |
| USA / column MoM (sum of 36 rows) | Current less prior | -38623.44 | -38623.44 | MATCHES |
| USA / column MoMPct (sum of 36 rows) | Change / prior month | -4.3695 | -4.3695 | MATCHES |
| USA / column PctOfRevenue (sum of 36 rows) | Current / revenue of the month | 2.9741 | 2.9741 | MATCHES |
| USA / column Prior (sum of 36 rows) | The month before | 76455.00 | 76455.00 | MATCHES |
| USA / lines by month (sum of 396 rows) | GL statement lines by month: GL summary over each line's account ranges | -53009.11 | -53009.11 | MATCHES |
| USA / section totals by month (sum of 48 rows) | GL statement sections by month | -53009.11 | -53009.11 | MATCHES |
| table opened | Income Statement table 1500 | 1500 | 1500 | MATCHES |

### Clients

| Figure | Definition | App | Deltek | Result |
|---|---|---|---|---|
| Clients at AR risk | Clients with more than 5,000 over 90 days | 36 | 36 | MATCHES |
| Cold clients | No active job and nothing in the last 365 days | 372 | 372 | MATCHES |
| Outstanding AR 90+ | Open invoices over 90 days old, client jobs | 1399208.78 | 1399208.78 | MATCHES |
| Outstanding AR | Open invoices, client jobs | 2190012.52 | 2190012.52 | MATCHES |

### Forecast

| Figure | Definition | App | Deltek | Result |
|---|---|---|---|---|
| Hot list / Months of runway, KOR method | KOR method: backlog / monthly pace (all active only) | 0.0000 | 0.0000 | MATCHES |

### Partner

| Figure | Definition | App | Deltek | Result |
|---|---|---|---|---|
| 2025 / 60-month chart totals (sum of 60 rows) | Invoices of all partners by month, 5 years | 34776611.27 | 34776611.27 | MATCHES |
| 2025 / CAD / job YoY (sum of 705 rows) | Year so far less the same months of the year before | -1397426.33 | -1397426.33 | MATCHES |
| 2025 / CAD / job last month (sum of 705 rows) | Latest billed month | 323706.40 | 323706.40 | MATCHES |
| 2025 / CAD / job month before (sum of 705 rows) | The month before it | 382262.46 | 382262.46 | MATCHES |
| 2025 / CAD / job months (sum of 8460 rows) | Invoices by month; partner is the job's Principal today | 4568103.39 | 4568103.39 | MATCHES |
| 2025 / CAD / job streak (sum of 705 rows) | Months billed without a gap, back from the latest billed month | 423 | 423 | MATCHES |
| 2025 / CAD / job total (sum of 705 rows) | Year's invoices | 4568103.39 | 4568103.39 | MATCHES |
| 2025 / CAD / partner YoY (sum of 10 rows) | Year so far less the same months of the year before | -1397426.33 | -1397426.33 | MATCHES |
| 2025 / CAD / partner last month (sum of 10 rows) | Latest billed month | 323706.40 | 323706.40 | MATCHES |
| 2025 / CAD / partner month before (sum of 10 rows) | The month before it | 382262.46 | 382262.46 | MATCHES |
| 2025 / CAD / partner months (sum of 120 rows) | Invoices by month; partner is the job's Principal today | 4568103.39 | 4568103.39 | MATCHES |
| 2025 / CAD / partner streak (sum of 10 rows) | Months billed without a gap, back from the latest billed month | 97 | 97 | MATCHES |
| 2025 / CAD / partner total (sum of 10 rows) | Year's invoices | 4568103.39 | 4568103.39 | MATCHES |
| 2025 / CAD+USD / job YoY (sum of 743 rows) | Year so far less the same months of the year before | -1106643.27 | -1106643.27 | MATCHES |
| 2025 / CAD+USD / job last month (sum of 743 rows) | Latest billed month | 397648.59 | 397648.59 | MATCHES |
| 2025 / CAD+USD / job month before (sum of 743 rows) | The month before it | 484464.20 | 484464.20 | MATCHES |
| 2025 / CAD+USD / job months (sum of 8916 rows) | Invoices by month; partner is the job's Principal today | 5613298.45 | 5613298.45 | MATCHES |
| 2025 / CAD+USD / job streak (sum of 743 rows) | Months billed without a gap, back from the latest billed month | 466 | 466 | MATCHES |
| 2025 / CAD+USD / job total (sum of 743 rows) | Year's invoices | 5613298.45 | 5613298.45 | MATCHES |
| 2025 / CAD+USD / partner YoY (sum of 10 rows) | Year so far less the same months of the year before | -1106643.27 | -1106643.27 | MATCHES |
| 2025 / CAD+USD / partner last month (sum of 10 rows) | Latest billed month | 397648.59 | 397648.59 | MATCHES |
| 2025 / CAD+USD / partner month before (sum of 10 rows) | The month before it | 484464.20 | 484464.20 | MATCHES |
| 2025 / CAD+USD / partner months (sum of 120 rows) | Invoices by month; partner is the job's Principal today | 5613298.45 | 5613298.45 | MATCHES |
| 2025 / CAD+USD / partner streak (sum of 10 rows) | Months billed without a gap, back from the latest billed month | 97 | 97 | MATCHES |
| 2025 / CAD+USD / partner total (sum of 10 rows) | Year's invoices | 5613298.45 | 5613298.45 | MATCHES |
| 2025 / USD / job YoY (sum of 38 rows) | Year so far less the same months of the year before | 207924.96 | 207924.96 | MATCHES |
| 2025 / USD / job last month (sum of 38 rows) | Latest billed month | 52872.50 | 52872.50 | MATCHES |
| 2025 / USD / job month before (sum of 38 rows) | The month before it | 73079.54 | 73079.54 | MATCHES |
| 2025 / USD / job months (sum of 456 rows) | Invoices by month; partner is the job's Principal today | 747368.65 | 747368.65 | MATCHES |
| 2025 / USD / job streak (sum of 38 rows) | Months billed without a gap, back from the latest billed month | 43 | 43 | MATCHES |
| 2025 / USD / job total (sum of 38 rows) | Year's invoices | 747368.65 | 747368.65 | MATCHES |
| 2025 / USD / partner YoY (sum of 3 rows) | Year so far less the same months of the year before | 207924.96 | 207924.96 | MATCHES |
| 2025 / USD / partner last month (sum of 3 rows) | Latest billed month | 52872.50 | 52872.50 | MATCHES |
| 2025 / USD / partner month before (sum of 3 rows) | The month before it | 73079.54 | 73079.54 | MATCHES |
| 2025 / USD / partner months (sum of 36 rows) | Invoices by month; partner is the job's Principal today | 747368.65 | 747368.65 | MATCHES |
| 2025 / USD / partner streak (sum of 3 rows) | Months billed without a gap, back from the latest billed month | 22 | 22 | MATCHES |
| 2025 / USD / partner total (sum of 3 rows) | Year's invoices | 747368.65 | 747368.65 | MATCHES |
| 2025 / YoY last year by month (sum of 12 rows) | Same months of the year before, at the selected year's rate | 6719941.72 | 6719941.72 | MATCHES |
| 2025 / YoY last year total | Same months of the year before, at the selected year's rate | 6719941.72 | 6719941.72 | MATCHES |
| 2025 / YoY this year by month (sum of 12 rows) | Invoices of the year so far | 5613298.45 | 5613298.45 | MATCHES |
| 2025 / YoY this year total | Invoices of the year so far | 5613298.45 | 5613298.45 | MATCHES |
| 2026 / 60-month chart totals (sum of 60 rows) | Invoices of all partners by month, 5 years | 32209877.12 | 32209877.12 | MATCHES |
| 2026 / CAD / job YoY (sum of 689 rows) | Year so far less the same months of the year before | -571322.75 | -571322.75 | MATCHES |
| 2026 / CAD / job last month (sum of 689 rows) | Latest billed month | -2400.00 | -2400.00 | MATCHES |
| 2026 / CAD / job month before (sum of 689 rows) | The month before it | 414340.92 | 414340.92 | MATCHES |
| 2026 / CAD / job months (sum of 8268 rows) | Invoices by month; partner is the job's Principal today | 3996780.64 | 3996780.64 | MATCHES |
| 2026 / CAD / job streak (sum of 689 rows) | Months billed without a gap, back from the latest billed month | 11 | 11 | MATCHES |
| 2026 / CAD / job total (sum of 689 rows) | Year's invoices | 3996780.64 | 3996780.64 | MATCHES |
| 2026 / CAD / partner YoY (sum of 10 rows) | Year so far less the same months of the year before | -571322.75 | -571322.75 | MATCHES |
| 2026 / CAD / partner last month (sum of 10 rows) | Latest billed month | -2400.00 | -2400.00 | MATCHES |
| 2026 / CAD / partner month before (sum of 10 rows) | The month before it | 414340.92 | 414340.92 | MATCHES |
| 2026 / CAD / partner months (sum of 120 rows) | Invoices by month; partner is the job's Principal today | 3996780.64 | 3996780.64 | MATCHES |
| 2026 / CAD / partner streak (sum of 10 rows) | Months billed without a gap, back from the latest billed month | 24 | 24 | MATCHES |
| 2026 / CAD / partner total (sum of 10 rows) | Year's invoices | 3996780.64 | 3996780.64 | MATCHES |
| 2026 / CAD+USD / job YoY (sum of 721 rows) | Year so far less the same months of the year before | -1085037.61 | -1085037.61 | MATCHES |
| 2026 / CAD+USD / job last month (sum of 721 rows) | Latest billed month | -332.31 | -332.31 | MATCHES |
| 2026 / CAD+USD / job month before (sum of 721 rows) | The month before it | 442103.04 | 442103.04 | MATCHES |
| 2026 / CAD+USD / job months (sum of 8652 rows) | Invoices by month; partner is the job's Principal today | 4513281.32 | 4513281.32 | MATCHES |
| 2026 / CAD+USD / job streak (sum of 721 rows) | Months billed without a gap, back from the latest billed month | 12 | 12 | MATCHES |
| 2026 / CAD+USD / job total (sum of 721 rows) | Year's invoices | 4513281.32 | 4513281.32 | MATCHES |
| 2026 / CAD+USD / partner YoY (sum of 10 rows) | Year so far less the same months of the year before | -1085037.61 | -1085037.61 | MATCHES |
| 2026 / CAD+USD / partner last month (sum of 10 rows) | Latest billed month | -332.31 | -332.31 | MATCHES |
| 2026 / CAD+USD / partner month before (sum of 10 rows) | The month before it | 442103.04 | 442103.04 | MATCHES |
| 2026 / CAD+USD / partner months (sum of 120 rows) | Invoices by month; partner is the job's Principal today | 4513281.32 | 4513281.32 | MATCHES |
| 2026 / CAD+USD / partner streak (sum of 10 rows) | Months billed without a gap, back from the latest billed month | 24 | 24 | MATCHES |
| 2026 / CAD+USD / partner total (sum of 10 rows) | Year's invoices | 4513281.32 | 4513281.32 | MATCHES |
| 2026 / USD / job YoY (sum of 32 rows) | Year so far less the same months of the year before | -372673.84 | -372673.84 | MATCHES |
| 2026 / USD / job last month (sum of 32 rows) | Latest billed month | 1500.00 | 1500.00 | MATCHES |
| 2026 / USD / job month before (sum of 32 rows) | The month before it | 20140.00 | 20140.00 | MATCHES |
| 2026 / USD / job months (sum of 384 rows) | Invoices by month; partner is the job's Principal today | 374694.81 | 374694.81 | MATCHES |
| 2026 / USD / job streak (sum of 32 rows) | Months billed without a gap, back from the latest billed month | 1 | 1 | MATCHES |
| 2026 / USD / job total (sum of 32 rows) | Year's invoices | 374694.81 | 374694.81 | MATCHES |
| 2026 / USD / partner YoY (sum of 4 rows) | Year so far less the same months of the year before | -372673.84 | -372673.84 | MATCHES |
| 2026 / USD / partner last month (sum of 4 rows) | Latest billed month | 1500.00 | 1500.00 | MATCHES |
| 2026 / USD / partner month before (sum of 4 rows) | The month before it | 20140.00 | 20140.00 | MATCHES |
| 2026 / USD / partner months (sum of 48 rows) | Invoices by month; partner is the job's Principal today | 374694.81 | 374694.81 | MATCHES |
| 2026 / USD / partner streak (sum of 4 rows) | Months billed without a gap, back from the latest billed month | 1 | 1 | MATCHES |
| 2026 / USD / partner total (sum of 4 rows) | Year's invoices | 374694.81 | 374694.81 | MATCHES |
| 2026 / YoY last year by month (sum of 12 rows) | Same months of the year before, at the selected year's rate | 5598318.94 | 5598318.94 | MATCHES |
| 2026 / YoY last year total | Same months of the year before, at the selected year's rate | 5598318.94 | 5598318.94 | MATCHES |
| 2026 / YoY this year by month (sum of 12 rows) | Invoices of the year so far | 4513281.32 | 4513281.32 | MATCHES |
| 2026 / YoY this year total | Invoices of the year so far | 4513281.32 | 4513281.32 | MATCHES |

### Collections

| Figure | Definition | App | Deltek | Result |
|---|---|---|---|---|
| invoice picker / Days outstanding (sum of 366 rows) | Today less the invoice date | 124183 | 124183 | MATCHES |
| invoice picker / Original (sum of 366 rows) | Amount issued on the invoice (LedgerAR) | 2226564.90 | 2226564.90 | MATCHES |
| invoice picker / Outstanding (sum of 366 rows) | Open balance of each invoice still owed | 2166136.20 | 2166136.20 | MATCHES |
| invoice picker / Paid (sum of 366 rows) | Original less outstanding | 61928.70 | 61928.70 | MATCHES |

### PM Capacity

| Figure | Definition | App | Deltek | Result |
|---|---|---|---|---|
| All active / Active projects | Active client jobs in the scope | 781 | 781 | MATCHES |
| All active / At Risk | Jobs at this Delivery Risk level (KOR method on proved inputs) | 41 | 41 | MATCHES |
| All active / Critical | Jobs at this Delivery Risk level (KOR method on proved inputs) | 66 | 66 | MATCHES |
| All active / Draft hours remaining | Drafting budgets less drafting hours, all jobs in scope | 14478.07 | 14478.07 | MATCHES |
| All active / Eng hours remaining | Engineering budgets less engineering hours, all jobs in scope | 20291.08 | 20291.08 | MATCHES |
| All active / High Confidence | Jobs at this Delivery Risk level (KOR method on proved inputs) | 154 | 154 | MATCHES |
| All active / Over draft budget | Jobs over their drafting budget | 80 | 80 | MATCHES |
| All active / Over eng budget | Jobs over their engineering budget | 87 | 87 | MATCHES |
| All active / Risk exposure fee | Total fee of the jobs rated Critical | 7350650.19 | 7350650.19 | MATCHES |
| All active / Watch | Jobs at this Delivery Risk level (KOR method on proved inputs) | 33 | 33 | MATCHES |
| All active / capacity Delivery Risk level (sum of 781 rows) | KOR method: hours used % less billed % (over 50 points Critical, over 15 At Risk) | 2517 | 2517 | MATCHES |
| All active / capacity Draft % used (sum of 781 rows) | Drafting hours / drafting budget | 217.6844 | 217.6844 | MATCHES |
| All active / capacity Draft remaining (sum of 781 rows) | Drafting budget less drafting hours | 14478.07 | 14478.07 | MATCHES |
| All active / capacity Draft risk status (sum of 781 rows) | Over budget, At risk (under 15% left), Healthy, No budget: drafting | 1870 | 1870 | MATCHES |
| All active / capacity Eng % used (sum of 781 rows) | Engineering hours / engineering budget | 216.2730 | 216.2730 | MATCHES |
| All active / capacity Eng remaining (sum of 781 rows) | Engineering budget less engineering hours | 20291.08 | 20291.08 | MATCHES |
| All active / capacity Eng risk status (sum of 781 rows) | Over budget, At risk (under 15% left), Healthy, No budget: engineering | 1855 | 1855 | MATCHES |
| Hot list / Active projects | Active client jobs in the scope | 60 | 60 | MATCHES |
| Hot list / At Risk | Jobs at this Delivery Risk level (KOR method on proved inputs) | 10 | 10 | MATCHES |
| Hot list / Critical | Jobs at this Delivery Risk level (KOR method on proved inputs) | 10 | 10 | MATCHES |
| Hot list / Draft hours remaining | Drafting budgets less drafting hours, all jobs in scope | 4344.73 | 4344.73 | MATCHES |
| Hot list / Eng hours remaining | Engineering budgets less engineering hours, all jobs in scope | 6631.47 | 6631.47 | MATCHES |
| Hot list / High Confidence | Jobs at this Delivery Risk level (KOR method on proved inputs) | 25 | 25 | MATCHES |
| Hot list / Over draft budget | Jobs over their drafting budget | 12 | 12 | MATCHES |
| Hot list / Over eng budget | Jobs over their engineering budget | 14 | 14 | MATCHES |
| Hot list / Risk exposure fee | Total fee of the jobs rated Critical | 640150.00 | 640150.00 | MATCHES |
| Hot list / Watch | Jobs at this Delivery Risk level (KOR method on proved inputs) | 9 | 9 | MATCHES |
| Hot list / capacity Delivery Risk level (sum of 60 rows) | KOR method: hours used % less billed % (over 50 points Critical, over 15 At Risk) | 127 | 127 | MATCHES |
| Hot list / capacity Draft % used (sum of 60 rows) | Drafting hours / drafting budget | 39.6809 | 39.6809 | MATCHES |
| Hot list / capacity Draft remaining (sum of 60 rows) | Drafting budget less drafting hours | 4344.73 | 4344.73 | MATCHES |
| Hot list / capacity Draft risk status (sum of 60 rows) | Over budget, At risk (under 15% left), Healthy, No budget: drafting | 98 | 98 | MATCHES |
| Hot list / capacity Eng % used (sum of 60 rows) | Engineering hours / engineering budget | 37.4971 | 37.4971 | MATCHES |
| Hot list / capacity Eng remaining (sum of 60 rows) | Engineering budget less engineering hours | 6631.47 | 6631.47 | MATCHES |
| Hot list / capacity Eng risk status (sum of 60 rows) | Over budget, At risk (under 15% left), Healthy, No budget: engineering | 94 | 94 | MATCHES |

### Staff Utilization

| Figure | Definition | App | Deltek | Result |
|---|---|---|---|---|
| 12 weeks / 4-Wk Avg (sum of 25 rows) | Each person's hours in the 28 days ending today, divided by 4; active staff | 744.62 | 744.62 | MATCHES |
| 12 weeks / Billable % (sum of 25 rows) | Each person's billable hours / all hours in the period (client jobs, not codes 70 or 80) | 19.0570 | 19.0570 | MATCHES |
| 12 weeks / Cost per billable hour (sum of 25 rows) | Each person's labour cost / billable hours in the period, CAD | 1575.46 | 1575.46 | MATCHES |
| 12 weeks / Labor Cost (sum of 25 rows) | Cost of each person's hours in the period, as Deltek holds it, CAD | 615013.12 | 615013.12 | MATCHES |
| 12 weeks / Leave (sum of 25 rows) | Each person's hours in the period on the five leave numbers | 1054.50 | 1054.50 | MATCHES |
| 12 weeks / OT Cost (sum of 25 rows) | Cost of each person's overtime hours in the period, CAD | 22802.31 | 22802.31 | MATCHES |
| 12 weeks / Overtime (sum of 25 rows) | Each person's overtime and special overtime hours in the period | 311.00 | 311.00 | MATCHES |
| 12 weeks / Period Avg (sum of 25 rows) | Each person's hours in the period / its weeks (days / 7) | 882.00 | 882.00 | MATCHES |
| 12 weeks / Period Total (sum of 25 rows) | Each person's hours in the period, every code, less rejected lines | 10584.00 | 10584.00 | MATCHES |
| 12 weeks / Projects (sum of 25 rows) | Different client jobs worked on in the period | 564 | 564 | MATCHES |
| 12 weeks / This Week (sum of 25 rows) | Each person's hours in the 7 days ending today; active staff | 494.50 | 494.50 | MATCHES |
| 12 weeks / Utilization % (sum of 25 rows) | (Hours less leave) / (37.5 x weeks less leave) | 23.4823 | 23.4823 | MATCHES |
| 26 weeks / 4-Wk Avg (sum of 25 rows) | Each person's hours in the 28 days ending today, divided by 4; active staff | 744.62 | 744.62 | MATCHES |
| 26 weeks / Billable % (sum of 25 rows) | Each person's billable hours / all hours in the period (client jobs, not codes 70 or 80) | 18.8656 | 18.8656 | MATCHES |
| 26 weeks / Cost per billable hour (sum of 25 rows) | Each person's labour cost / billable hours in the period, CAD | 1588.55 | 1588.55 | MATCHES |
| 26 weeks / Labor Cost (sum of 25 rows) | Cost of each person's hours in the period, as Deltek holds it, CAD | 1371072.16 | 1371072.16 | MATCHES |
| 26 weeks / Leave (sum of 25 rows) | Each person's hours in the period on the five leave numbers | 2420.50 | 2420.50 | MATCHES |
| 26 weeks / OT Cost (sum of 25 rows) | Cost of each person's overtime hours in the period, CAD | 50961.65 | 50961.65 | MATCHES |
| 26 weeks / Overtime (sum of 25 rows) | Each person's overtime and special overtime hours in the period | 690.50 | 690.50 | MATCHES |
| 26 weeks / Period Avg (sum of 25 rows) | Each person's hours in the period / its weeks (days / 7) | 906.67 | 906.67 | MATCHES |
| 26 weeks / Period Total (sum of 25 rows) | Each person's hours in the period, every code, less rejected lines | 23573.50 | 23573.50 | MATCHES |
| 26 weeks / Projects (sum of 25 rows) | Different client jobs worked on in the period | 876 | 876 | MATCHES |
| 26 weeks / This Week (sum of 25 rows) | Each person's hours in the 7 days ending today; active staff | 494.50 | 494.50 | MATCHES |
| 26 weeks / Utilization % (sum of 25 rows) | (Hours less leave) / (37.5 x weeks less leave) | 24.2174 | 24.2174 | MATCHES |
| 4 weeks / 4-Wk Avg (sum of 25 rows) | Each person's hours in the 28 days ending today, divided by 4; active staff | 744.62 | 744.62 | MATCHES |
| 4 weeks / Billable % (sum of 25 rows) | Each person's billable hours / all hours in the period (client jobs, not codes 70 or 80) | 20.0262 | 20.0262 | MATCHES |
| 4 weeks / Cost per billable hour (sum of 25 rows) | Each person's labour cost / billable hours in the period, CAD | 1500.78 | 1500.78 | MATCHES |
| 4 weeks / Labor Cost (sum of 25 rows) | Cost of each person's hours in the period, as Deltek holds it, CAD | 171232.04 | 171232.04 | MATCHES |
| 4 weeks / Leave (sum of 25 rows) | Each person's hours in the period on the five leave numbers | 159.50 | 159.50 | MATCHES |
| 4 weeks / OT Cost (sum of 25 rows) | Cost of each person's overtime hours in the period, CAD | 3396.67 | 3396.67 | MATCHES |
| 4 weeks / Overtime (sum of 25 rows) | Each person's overtime and special overtime hours in the period | 45.50 | 45.50 | MATCHES |
| 4 weeks / Period Avg (sum of 25 rows) | Each person's hours in the period / its weeks (days / 7) | 744.62 | 744.62 | MATCHES |
| 4 weeks / Period Total (sum of 25 rows) | Each person's hours in the period, every code, less rejected lines | 2978.50 | 2978.50 | MATCHES |
| 4 weeks / Projects (sum of 25 rows) | Different client jobs worked on in the period | 349 | 349 | MATCHES |
| 4 weeks / This Week (sum of 25 rows) | Each person's hours in the 7 days ending today; active staff | 494.50 | 494.50 | MATCHES |
| 4 weeks / Utilization % (sum of 25 rows) | (Hours less leave) / (37.5 x weeks less leave) | 19.7966 | 19.7966 | MATCHES |
| 52 weeks / 4-Wk Avg (sum of 25 rows) | Each person's hours in the 28 days ending today, divided by 4; active staff | 744.62 | 744.62 | MATCHES |
| 52 weeks / Billable % (sum of 25 rows) | Each person's billable hours / all hours in the period (client jobs, not codes 70 or 80) | 18.4933 | 18.4933 | MATCHES |
| 52 weeks / Cost per billable hour (sum of 25 rows) | Each person's labour cost / billable hours in the period, CAD | 1622.97 | 1622.97 | MATCHES |
| 52 weeks / Labor Cost (sum of 25 rows) | Cost of each person's hours in the period, as Deltek holds it, CAD | 2731630.69 | 2731630.69 | MATCHES |
| 52 weeks / Leave (sum of 25 rows) | Each person's hours in the period on the five leave numbers | 4567.00 | 4567.00 | MATCHES |
| 52 weeks / OT Cost (sum of 25 rows) | Cost of each person's overtime hours in the period, CAD | 98202.17 | 98202.17 | MATCHES |
| 52 weeks / Overtime (sum of 25 rows) | Each person's overtime and special overtime hours in the period | 1334.50 | 1334.50 | MATCHES |
| 52 weeks / Period Avg (sum of 25 rows) | Each person's hours in the period / its weeks (days / 7) | 903.19 | 903.19 | MATCHES |
| 52 weeks / Period Total (sum of 25 rows) | Each person's hours in the period, every code, less rejected lines | 46966.00 | 46966.00 | MATCHES |
| 52 weeks / Projects (sum of 25 rows) | Different client jobs worked on in the period | 1251 | 1251 | MATCHES |
| 52 weeks / This Week (sum of 25 rows) | Each person's hours in the 7 days ending today; active staff | 494.50 | 494.50 | MATCHES |
| 52 weeks / Utilization % (sum of 25 rows) | (Hours less leave) / (37.5 x weeks less leave) | 24.1553 | 24.1553 | MATCHES |
| 8 weeks / 4-Wk Avg (sum of 25 rows) | Each person's hours in the 28 days ending today, divided by 4; active staff | 744.62 | 744.62 | MATCHES |
| 8 weeks / Billable % (sum of 25 rows) | Each person's billable hours / all hours in the period (client jobs, not codes 70 or 80) | 19.8019 | 19.8019 | MATCHES |
| 8 weeks / Cost per billable hour (sum of 25 rows) | Each person's labour cost / billable hours in the period, CAD | 1519.25 | 1519.25 | MATCHES |
| 8 weeks / Labor Cost (sum of 25 rows) | Cost of each person's hours in the period, as Deltek holds it, CAD | 393532.95 | 393532.95 | MATCHES |
| 8 weeks / Leave (sum of 25 rows) | Each person's hours in the period on the five leave numbers | 446.00 | 446.00 | MATCHES |
| 8 weeks / OT Cost (sum of 25 rows) | Cost of each person's overtime hours in the period, CAD | 13923.31 | 13923.31 | MATCHES |
| 8 weeks / Overtime (sum of 25 rows) | Each person's overtime and special overtime hours in the period | 189.00 | 189.00 | MATCHES |
| 8 weeks / Period Avg (sum of 25 rows) | Each person's hours in the period / its weeks (days / 7) | 848.00 | 848.00 | MATCHES |
| 8 weeks / Period Total (sum of 25 rows) | Each person's hours in the period, every code, less rejected lines | 6784.00 | 6784.00 | MATCHES |
| 8 weeks / Projects (sum of 25 rows) | Different client jobs worked on in the period | 482 | 482 | MATCHES |
| 8 weeks / This Week (sum of 25 rows) | Each person's hours in the 7 days ending today; active staff | 494.50 | 494.50 | MATCHES |
| 8 weeks / Utilization % (sum of 25 rows) | (Hours less leave) / (37.5 x weeks less leave) | 22.5398 | 22.5398 | MATCHES |
| Year to date / 4-Wk Avg (sum of 25 rows) | Each person's hours in the 28 days ending today, divided by 4; active staff | 744.62 | 744.62 | MATCHES |
| Year to date / Billable % (sum of 25 rows) | Each person's billable hours / all hours in the period (client jobs, not codes 70 or 80) | 18.8268 | 18.8268 | MATCHES |
| Year to date / Cost per billable hour (sum of 25 rows) | Each person's labour cost / billable hours in the period, CAD | 1592.72 | 1592.72 | MATCHES |
| Year to date / Labor Cost (sum of 25 rows) | Cost of each person's hours in the period, as Deltek holds it, CAD | 2663343.59 | 2663343.59 | MATCHES |
| Year to date / Leave (sum of 25 rows) | Each person's hours in the period on the five leave numbers | 4393.50 | 4393.50 | MATCHES |
| Year to date / OT Cost (sum of 25 rows) | Cost of each person's overtime hours in the period, CAD | 96628.16 | 96628.16 | MATCHES |
| Year to date / Overtime (sum of 25 rows) | Each person's overtime and special overtime hours in the period | 1311.50 | 1311.50 | MATCHES |
| Year to date / Period Avg (sum of 25 rows) | Each person's hours in the period / its weeks (days / 7) | 902.73 | 902.73 | MATCHES |
| Year to date / Period Total (sum of 25 rows) | Each person's hours in the period, every code, less rejected lines | 45781.50 | 45781.50 | MATCHES |
| Year to date / Projects (sum of 25 rows) | Different client jobs worked on in the period | 1246 | 1246 | MATCHES |
| Year to date / This Week (sum of 25 rows) | Each person's hours in the 7 days ending today; active staff | 494.50 | 494.50 | MATCHES |
| Year to date / Utilization % (sum of 25 rows) | (Hours less leave) / (37.5 x weeks less leave) | 24.1393 | 24.1393 | MATCHES |

### Workload Meeting

| Figure | Definition | App | Deltek | Result |
|---|---|---|---|---|
| All active / PM group at risk or critical (sum of 13 rows) | The manager's jobs rated Critical or At Risk | 107 | 107 | MATCHES |
| All active / PM group draft budget (sum of 13 rows) | Sum over the manager's jobs | 72374.07 | 72374.07 | MATCHES |
| All active / PM group draft hours (sum of 13 rows) | Sum over the manager's jobs | 57896.00 | 57896.00 | MATCHES |
| All active / PM group eng budget (sum of 13 rows) | Sum over the manager's jobs | 100010.58 | 100010.58 | MATCHES |
| All active / PM group eng hours (sum of 13 rows) | Sum over the manager's jobs | 79719.50 | 79719.50 | MATCHES |
| All active / PM group jobs (sum of 13 rows) | Active jobs of the project manager | 781 | 781 | MATCHES |
| All active / job Earned (sum of 781 rows) | Deltek posted fee (BilledFee, else Revenue), jobs in scope | 27083384.57 | 27083384.57 | MATCHES |
| All active / job Extra fee (sum of 781 rows) | Fee on the X phases plus their hourly billing | 2416851.19 | 2416851.19 | MATCHES |
| All active / job Labour cost (sum of 781 rows) | Hours at cost, all eight codes | 7828574.61 | 7828574.61 | MATCHES |
| Hot list / PM group at risk or critical (sum of 9 rows) | The manager's jobs rated Critical or At Risk | 20 | 20 | MATCHES |
| Hot list / PM group draft budget (sum of 9 rows) | Sum over the manager's jobs | 15545.73 | 15545.73 | MATCHES |
| Hot list / PM group draft hours (sum of 9 rows) | Sum over the manager's jobs | 11201.00 | 11201.00 | MATCHES |
| Hot list / PM group eng budget (sum of 9 rows) | Sum over the manager's jobs | 21481.97 | 21481.97 | MATCHES |
| Hot list / PM group eng hours (sum of 9 rows) | Sum over the manager's jobs | 14850.50 | 14850.50 | MATCHES |
| Hot list / PM group jobs (sum of 9 rows) | Active jobs of the project manager | 60 | 60 | MATCHES |
| Hot list / job Earned (sum of 60 rows) | Deltek posted fee (BilledFee, else Revenue), jobs in scope | 5366225.90 | 5366225.90 | MATCHES |
| Hot list / job Extra fee (sum of 60 rows) | Fee on the X phases plus their hourly billing | 629625.00 | 629625.00 | MATCHES |
| Hot list / job Labour cost (sum of 60 rows) | Hours at cost, all eight codes | 1435579.18 | 1435579.18 | MATCHES |

### Analytics

| Figure | Definition | App | Deltek | Result |
|---|---|---|---|---|
| DM Summary / AR 90+ (sum of 14 rows) | Open invoices over 90 days, the manager's shown jobs | 1131776.44 | 1131776.44 | MATCHES |
| DM Summary / Draft hours (sum of 14 rows) | Hours on code 20 | 133811.00 | 133811.00 | MATCHES |
| DM Summary / Eng hours (sum of 14 rows) | Hours on codes 10 and 30 | 193148.50 | 193148.50 | MATCHES |
| DM Summary / Fee per hour (sum of 14 rows) | Fee / production hours | 13103.36 | 13103.36 | MATCHES |
| DM Summary / Projects (sum of 14 rows) | Shown jobs of the drafting manager | 384 | 384 | MATCHES |
| DM Summary / Score part AR, KOR method (sum of 14 rows) | KOR method: part of the published formula, worked again | 811.4086 | 811.4086 | MATCHES |
| DM Summary / Score part Delivery, KOR method (sum of 14 rows) | KOR method: part of the published formula, worked again | 831.5321 | 831.5321 | MATCHES |
| DM Summary / Score part Estimation, KOR method (sum of 14 rows) | KOR method: part of the published formula, worked again | 700.0000 | 700.0000 | MATCHES |
| DM Summary / Score part Revenue, KOR method (sum of 14 rows) | KOR method: part of the published formula, worked again | 700.0000 | 700.0000 | MATCHES |
| DM Summary / Score, KOR method (sum of 14 rows) | KOR method: published formula, worked again for every person | 761 | 761 | MATCHES |
| DM Summary / Sub % of fee (sum of 14 rows) | Supplier invoices / fee | 0.1519 | 0.1519 | MATCHES |
| DM Summary / Total Fee (sum of 14 rows) | Fees of the shown jobs, CAD | 55881408.74 | 55881408.74 | MATCHES |
| PM Summary / AR 90+ (sum of 16 rows) | Open invoices over 90 days, the manager's shown jobs | 1303238.61 | 1303238.61 | MATCHES |
| PM Summary / Draft hours (sum of 16 rows) | Hours on code 20 | 154238.00 | 154238.00 | MATCHES |
| PM Summary / Eng hours (sum of 16 rows) | Hours on codes 10 and 30 | 236298.50 | 236298.50 | MATCHES |
| PM Summary / Fee per hour (sum of 16 rows) | Fee / production hours | 6410.12 | 6410.12 | MATCHES |
| PM Summary / Projects (sum of 16 rows) | Shown jobs of the project manager | 1128 | 1128 | MATCHES |
| PM Summary / Score part AR, KOR method (sum of 16 rows) | KOR method: part of the published formula, worked again | 1244.6787 | 1244.6787 | MATCHES |
| PM Summary / Score part Delivery, KOR method (sum of 16 rows) | KOR method: part of the published formula, worked again | 1057.4355 | 1057.4355 | MATCHES |
| PM Summary / Score part Estimation, KOR method (sum of 16 rows) | KOR method: part of the published formula, worked again | 800.0000 | 800.0000 | MATCHES |
| PM Summary / Score part Revenue, KOR method (sum of 16 rows) | KOR method: part of the published formula, worked again | 800.0000 | 800.0000 | MATCHES |
| PM Summary / Score, KOR method (sum of 16 rows) | KOR method: published formula, worked again for every person | 964 | 964 | MATCHES |
| PM Summary / Sub % of fee (sum of 16 rows) | Supplier invoices / fee | 0.2674 | 0.2674 | MATCHES |
| PM Summary / Total Fee (sum of 16 rows) | Fees of the shown jobs, CAD | 99642023.13 | 99642023.13 | MATCHES |
| Performance Summary / Available hours (sum of 20 rows) | All hours less leave, 24 months | 71937.00 | 71937.00 | MATCHES |
| Performance Summary / BD hours (sum of 20 rows) | Hours on 99999-10 and 99999-01 | 1028.50 | 1028.50 | MATCHES |
| Performance Summary / Billable % (sum of 20 rows) | Billable hours / hours (Performance Summary: BD at half, leave out) | 17.6170 | 17.6170 | MATCHES |
| Performance Summary / Billable hours incl. half BD (sum of 20 rows) | Client-job hours not on codes 70 or 80, plus half of BD | 63358.25 | 63358.25 | MATCHES |
| Performance Summary / Draft hours, 24 months (sum of 20 rows) | Hours on code 20, client jobs, last 24 months | 22369.50 | 22369.50 | MATCHES |
| Performance Summary / Eng hours, 24 months (sum of 20 rows) | Hours on codes 10 and 30, client jobs, last 24 months | 39383.50 | 39383.50 | MATCHES |
| Performance Summary / Leave hours (sum of 20 rows) | Hours on the five leave numbers | 8270.50 | 8270.50 | MATCHES |
| Performance Summary / Projects (sum of 20 rows) | Client jobs with production hours by the person, last 24 months | 1737 | 1737 | MATCHES |
| approved ID links | Earlier Deltek IDs counted as a current person (Ian's approved list) | 1 | 1 | MATCHES |
| project totals / Budget accuracy, KOR method | KOR method: closed jobs within 50% to 150% of the estimate | 0.4006 | 0.4006 | MATCHES |
| project totals / Eng share | Engineering hours / production hours | 0.6051 | 0.6051 | MATCHES |
| project totals / Firm billable % | All billable hours ever / all hours ever, everyone | 0.7874 | 0.7874 | MATCHES |
| project totals / Median fee per hour | Middle fee per production hour of those jobs | 184.24 | 184.24 | MATCHES |
| project totals / Median fee per hour, jobs in the sample | Shown jobs with 50 production hours or more | 510 | 510 | MATCHES |
| project totals / Projects shown | Client jobs with production hours and a fee | 1183 | 1183 | MATCHES |
| project totals / Total AR outstanding | Open invoices on the shown jobs | 2005940.04 | 2005940.04 | MATCHES |
| project totals / Total Fee | Fees of the shown jobs, CAD | 100365168.13 | 100365168.13 | MATCHES |
| project totals / Total sub cost | Supplier invoices on the shown jobs | 1905270.86 | 1905270.86 | MATCHES |
| project totals / Typical error, KOR method | KOR method: middle error of those jobs | 0.6165 | 0.6165 | MATCHES |
| project totals / every job, AR 90+ (sum of 10019 rows) | Each job, all 10,019 client jobs | 1399208.78 | 1399208.78 | MATCHES |
| project totals / every job, AR (sum of 10019 rows) | Each job, all 10,019 client jobs | 2190012.52 | 2190012.52 | MATCHES |
| project totals / every job, All hours (sum of 10019 rows) | Each job, all 10,019 client jobs | 465250.00 | 465250.00 | MATCHES |
| project totals / every job, Draft hours (sum of 10019 rows) | Each job, all 10,019 client jobs | 165896.50 | 165896.50 | MATCHES |
| project totals / every job, Eng hours (sum of 10019 rows) | Each job, all 10,019 client jobs | 258209.50 | 258209.50 | MATCHES |
| project totals / every job, Fee per hour (sum of 10019 rows) | Each job, all 10,019 client jobs | 5145709.52 | 5145709.52 | MATCHES |
| project totals / every job, Labour cost (sum of 10019 rows) | Billable hours at today's cost rate; partners at 250 | 56284992.51 | 56284992.51 | MATCHES |
| project totals / every job, Net fee per hour (sum of 10019 rows) | Each job, all 10,019 client jobs | 4955759.35 | 4955759.35 | MATCHES |
| project totals / every job, Sub cost (sum of 10019 rows) | Each job, all 10,019 client jobs | 2879410.09 | 2879410.09 | MATCHES |
| project totals / every job, Total Fee (sum of 10019 rows) | Each job, all 10,019 client jobs | 109689795.51 | 109689795.51 | MATCHES |
