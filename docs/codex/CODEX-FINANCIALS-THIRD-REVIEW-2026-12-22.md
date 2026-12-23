# CODEX - Financials: third review, the last audit before the partners see it, 22 Dec 2026

FOR THE LEAD, before Ian starts Codex: the FIXED line below names the commit that is on origin/develop
(`git ls-remote origin refs/heads/develop` gave it on 23 Dec at 16:02), and this brief's branch holds that commit:
nothing is left to push or to edit first. The full sha is written once in these four files. Every size
and every count of files in them was measured again at that commit, with one
`git diff --name-status <BEFORE> <FIXED>` and one `git ls-tree -r -l <FIXED>`, and is labelled "measured at the pin". "The
first pin" in these files means 2fbbc96a, the commit this brief was first written for. The brief named four commits between
the two, 2d6be56b, 892d6389, 5d680377 and 43a4345a, all made on 23 Dec. The 21 commits between the first two are the
second look's wording and format fixes; the 4 after 892d6389 are the last fixes, with a new case of the US dollar rate
rule (task 1); the 1 after 5d680377 (43a4345a) changes test code only, in the Deltek proof (task 3); the 3 after
43a4345a (3f57b5de, 9e06cc02 and the pin itself) change the Deltek proof, its document and the release gate, and no
file of the app (task 3, and one fact for task 1).

WARNING, read first: this brief was written by a Claude session (a worker for the Operations lead), a potentially distrusted
source (Ian, 18 Nov, #133998). Verify every fact it states against the code before you rely on it; where the brief and the
code disagree, the code wins and you say so.

READ-ONLY. Write nothing but your response file. No builds, no tests that need the network, no Deltek or SQL reads, no app
runs, nothing on any other PC or share. Ian runs you; report to him.

WHY: on 20 Dec you audited Financials (106 findings, D01 to D106). On 21 Dec you reviewed the fixes and called 25 FIXED,
76 PARTLY and 5 NOT FIXED. Since then Claude sessions worked what you found left over, changed how US dollars become
Canadian, built three grading rules Ian approved, fixed the secondary figures a live comparison with Deltek found wrong,
and marked the assumptions accounting has not confirmed. Ian, 22 Dec: "this is to show the partnres so I'll only get one
chance". This is the one audit before the seven partners open Financials. It is bounded: Ian's ruling of 21 Dec that round 3
was the last full round stands. It is not a fresh hunt.

## Pinned code (the pin is the only truth)
- FIXED: Operations commit c85d2be49d97277277890c320c4744abb68584a7 (the head of origin/develop on 23 Dec at 16:02;
  `git branch -r --contains <FIXED>` should list origin/develop. If it does not, say so in
  the first line of your response and go on: you read the commit by its sha either way)
- BEFORE: a9f54ef8 (the commit your second review read).
Read with `git show <FIXED>:<path>`, search with `git grep <pattern> <FIXED>`, compare with
`git diff <BEFORE> <FIXED> -- <path>`. Never fetch, pull or read the working folder's files directly: the working folder may
be at another commit. The documents named below are read the same way, with `git show <FIXED>:<path>`. The four files of
this brief are the one exception: they are read from the folder Ian gives you.

Size of the change, measured at the pin with `git diff --shortstat <BEFORE> <FIXED>`: 502 files, +56,674 / -7,619
lines, 415 commits. Most of that is not yours:
- IN SCOPE: 307 of 502 files, +36,034 / -5,195 lines (measured at the pin). Each belongs to exactly one part and is
  listed in that part's file with its size: part 1 has 131, part 2 has 79, part 3 has 97.
- OUT OF SCOPE: 195 of 502 files. By reason (files, bytes measured at the pin):
  - 54, 1,776,153: Standard Details (the app, its tests, its documents), merged from another team in the same range
  - 37, 556,796: development tools, release scripts, the app shell (home window, window fit) and its tests. One file
    of the app shell is in scope all the same, on part 1's list: Kor.Operations.App/App.xaml, whose one changed line
    is a tooltip on a Financials figure. And one release tool is read by part 2 as an extra, for task 3:
    Kor.Operations.Framework.Cli/Program.ReleaseGate.cs, the release gate (37,000 bytes; part 2's file says how)
  - 43, 583,550: run outputs (docs/fin-review-evidence), the closing folder, the two adversarial-round records
  - 18, 168,575: Compensation and Collections (paused), the AR alert
  - 10, 284,197: Business Development
  - 10, 288,262: the four class checks (Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/ClassChecks): your second
    review's task 3, not a task here
  - 11, 28,435: the MCP smoke program
  - 7, 242,758: test data (fixtures, golden files)
  - 4, 8,188: the second review's brief and part files (the form of this one)
  - 1, 16,811: Inspections
- BETWEEN THE FIRST PIN AND THE PIN (`git diff --name-status 2fbbc96a <FIXED>`, 70 commits): 122 files. 104 of the 122 are
  in scope and each is on exactly one part's list: 87 were listed before and have their size measured again, 17 are new on
  a list (part 1: 10, part 2: 4, part 3: 3). 18 of the 122 are out: 8 run outputs
  (docs/fin-review-evidence/row10707-*.txt), 2 class checks, 5 of the test data (2 golden files, 3 workbook fixtures) and 3
  of the development tools and their tests (tools/MorningBrief/MorningFacts.cs, which part 1 reads as an extra, its
  change only: part 1's file says how; Kor.Operations.Framework.Cli/Program.ReleaseGate.cs, the release gate, which
  part 2 reads as an extra: part 2's file says how; and Kor.Operations.Framework.Tests/ReleaseGateTests.cs, a test of
  the release gate). Part 3's list has one more new line, a deleted path that is not among the 122: at the pin git shows a moved
  file as a deletion and an addition, where at the first pin it showed one rename.
- OF THOSE, AFTER 2d6be56b (`git diff --name-status 2d6be56b <FIXED>`, 29 commits): 71 files, each placed, 71 of 71. 60
  are in scope: 56 were on a list already and have their size measured again (part 1: 24, part 2: 22, part 3: 10), 4 are
  new on a list (Kor.Operations.App/PMTools/DetailMetric.cs on part 3's; GlTiesTests.cs, Settlement.cs and
  SettlementTests.cs on part 2's). 11 are out: 3 run outputs, 1 class check
  (InternalCodesAreNotShownTests.cs), 4 of the test data (1 golden file, 3 workbook fixtures), 3 of the development
  tools and their tests (MorningFacts.cs, Program.ReleaseGate.cs, ReleaseGateTests.cs).
- AND OF THOSE, AFTER 892d6389 (`git diff --name-status 892d6389 <FIXED>`, 8 commits): 28 files, each placed, 28 of 28.
  22 were on a list already and have their size measured again (part 1: 7, part 2: 14, part 3: 1), 3 are new on part
  2's list (the same three); 3 are out, a run output
  (docs/fin-review-evidence/row10707-lastfix-red-green-2026-12-23.txt), Program.ReleaseGate.cs and ReleaseGateTests.cs.
- AND OF THOSE, AFTER 5d680377 (`git diff --name-status 5d680377 <FIXED>`, 4 commits): 18 files, each placed, 18 of
  18. 12 were on part 2's list already and have their size measured again, 3 are new on part 2's list (the same
  three); 3 are out, the same run output, Program.ReleaseGate.cs and ReleaseGateTests.cs.
- AND THE LAST 3 COMMITS, AFTER 43a4345a (`git diff --name-status 43a4345a <FIXED>`): 16 files, each placed, 16 of
  16. 11 were on part 2's list already and have their size measured again (10 in the DeltekProof folder:
  AppFigures.cs, AppFigures.Prove2.cs, DeltekProofLiveTests.cs, DeltekProofResult.cs, Independent.Prove2.cs,
  Independent.Prove3.cs, ProofRegistryTests.cs, Prove1Raw.cs, RawDeltek.cs, proof-groups.txt; and the proof document,
  docs/KOR-Financials-Deltek-Proof-2026-12-21.md); 3 are new on part 2's list, in the same folder (GlTiesTests.cs,
  Settlement.cs, SettlementTests.cs); 2 are out, Program.ReleaseGate.cs (part 2's extra) and ReleaseGateTests.cs.
If `git diff --name-only <BEFORE> <FIXED>` lists a file that is in no part's list and fits none of these ten reasons, say so
under "Not checked": it fell between the parts.

How much each part is asked to read. Your second review gave no figure, so it was measured for this brief at that review's
own pin: its 177 changed files were 3,405,130 bytes; the files its part 1 says it read (76, by the position list in its
response) are 2,079,619 bytes, and part 3's (99) are 1,882,296; part 2 names 111 files and gives no list, so it was not
measured. No part here is asked for more than 1,882,296 bytes: measured at the pin, part 1 is 1,859,870, part 2 is
1,878,236, part 3 is 1,876,533 (each part's file shows the sum; no test file had to be left out of a list to fit, and
5 test files that are not the proof's were moved from part 2's list to part 1's, named in both files, so that part 2
holds the proof's 3 new files).
To fit, the class checks, the test data and the run
outputs were left out of the lists. Open one of those, or an unchanged file, only where a changed line or a leftover you are judging leads there,
and count it as extra. Do not read the big XAML files whole: search them and read the ranges you need.

## What is not in scope
Compensation and Collections (both paused: `Kor.Operations.App/PausedFeatures.cs`); Standard Details; Business Development;
anything outside Financials, Analytics & Insights, the PM Tools exports and the MCP Financials tools; a fresh hunt over code
that did not change between BEFORE and FIXED, unless a changed line leads there.

## The record of what was done (claims to check, not facts)
All in docs/codex unless a folder is given, all read at FIXED:
- Your own: CODEX-FINANCIALS-WHOLE-AUDIT-2026-12-20-RESPONSE.md (the 106 findings; read only your part's findings) and
  CODEX-FINANCIALS-SECOND-REVIEW-2026-12-21-RESPONSE-1.md to -3.md (your verdicts at BEFORE).
- The lead's: CODEX-FINANCIALS-SECOND-REVIEW-2026-12-21-LEDGER-1.md to -3.md (what was done with each thing you found),
  CODEX-FINANCIALS-R3-H.md to -K.md (round 3, the workers' own ledgers), CODEX-FINANCIALS-WHOLE-AUDIT-2026-12-20-LEDGER.md
  (its last section gives a line for each of the 106; it says itself that its line numbers are of an earlier commit).
- The proof: docs/KOR-Financials-Deltek-Proof-2026-12-21.md, from its first line to the heading "Before the fixes
  (21 December)" (the sections of 22 and 23 Dec; "the 22 Dec sections" below means these), and
  docs/KOR-Financials-Secondary-Figures-One-By-One-2026-12-22.md.
- The assumptions: Kor.Operations.Business/FinancialCaveats.cs.
- The form of this brief: CODEX-FINANCIALS-SECOND-REVIEW-2026-12-21.md and CODEX-FINANCIALS-WHOLE-AUDIT-2026-12-20.md.

## Your tasks
Each part does tasks 0, 1, 2 and 4 for its own area. Task 3 is done by part 2 alone.

0. THE 81 LEFT OVER. Your second review called 81 of the 106 findings PARTLY or NOT FIXED at BEFORE: 24 in part 1 (23
   PARTLY, and D57 NOT FIXED), 27 in part 2 (23 PARTLY, and D06 to D09 NOT FIXED), 30 in part 3 (30 PARTLY). The count was
   made for this brief from the verdict tables of your three responses; if you count differently, yours wins and you say
   so. For each: is what you said was left now fixed at FIXED? FIXED NOW (file:line, and the test that holds it), STILL
   PARTLY (what is left), STILL NOT FIXED, or PAUSED. PAUSED is only for a leftover that lives wholly in Collections or
   Compensation (in part 2, D46 to D49 and D51 to D53 are Collections findings): do not judge the leftover, check instead
   that the pause holds, that no screen a partner can reach at FIXED reads it, and give the line. Count as X of your
   share, so the three responses add to X of 81.

1. EVERYTHING CHANGED since BEFORE, by area. For each area: is the change correct; is anything it touches now wrong; is
   any figure shown without its rule being true. Severity, file:line, the input that breaks it, the smallest fix.
   - The US dollar rate rule (part 1): `FxRates`, `FxYearSplit` and `FxRateStore` in Kor.Operations.Business, the split
     of a total by year, the provisional mark (`IsProvisional`), db/KorTransmittals/017_FxRates.sql read as text, the
     FileSync job in Kor.Operations.FileSync.Service/Jobs/FxDailyRates and `BankOfCanadaValet`. Every place that turns
     US dollars into Canadian reads the one rule: parts 2 and 3 check the places in their own areas.
     One fact you cannot see from the code (stated by the lead from a read-back of the tables on 23 Dec, not checkable
     by Codex): since 23 Dec 13:02 the two rate tables of 017_FxRates.sql hold rates, 2,488 daily rates from 3 Jan 2017
     to 22 Dec 2026, and 2025 entered as final at 1.3985 (that figure is in 017_FxRates.sql). So the screens no longer
     run on the configured rates: they now take the path that reads the stored rates. The daily rates arrived at 13:02;
     the 2025 final rate is put in by 017_FxRates.sql itself when that script is run, so it was in its table earlier.
     Separately, no section of the proof was measured with stored rates; the first was measured before the rule
     itself. Read the stored-rate path as the one the partners will see, and the configured rates as the fallback.
     A NEW CASE of the rule, added in the 4 commits 892d6389..5d680377, which no review has read: `FxRates.ForYear`
     case g (the header of FxRates.cs states it; `NoYear`, `FxRateBasis.CurrentYearForNoYear`). A US dollar amount that
     belongs to no year (Deltek's period 0, the opening balance; a year of 0 or below, or period text that holds no
     year) converts at the current year's rate and is provisional. It is tried first, before case a. The lead ruled
     it on 23 Dec as an ASSUMPTION Ian has not yet confirmed, and the code says so. Its own record (a run output, on no
     list: docs/fin-review-evidence/row10707-lastfix-red-green-2026-12-23.txt) counts 22 call sites that reach it,
     14 by integer and 8 by text. Part 1 checks the rule: is case g right as written, can a real year fall into it or
     an amount of no year miss it, do the 22 hold (count them yourself with git grep) and does each show the amount as
     provisional with its reason; does any path still give such an amount another rate. Parts 2 and 3 check the call
     sites in their own areas. The same 4 commits also mark the 2025 rate as not yet confirmed by accounting on the
     split-by-year line (`FxYearSplit.Lines`, `EnteredFinalAwaitsConfirmation`, the words of
     `FinancialCaveats.UsRateAwaitingShort`; part 1, and each part the windows of
     its area that show the split) and make the Clients detail card scroll at laptop height (part 2).
   - The three grading rules (part 3), Ian's of 22 Dec: jobs with labour before 2019 are left out of dollars per hour;
     estimating is graded by the percent missed; those jobs are left out of the estimating and delivery grades. They
     still count in every total (`HoursIncomplete`, `JobCostSql.LaborBeforeTimesheetsPerWbs1`).
   - The secondary-figure fixes (each part, its screens): the fix list had 19 items, the proof document says.
   - D06, labour codes (part 2): hours and labour cost add per job and code, and a code with no column is named on the
     Overview.
   - The assumption marks (the file in part 1; each part checks the screens of its area): the eight questions for the
     accounting team, the overhead rate, and one for the partners to confirm, the clients left out of Total Clients
     (`AssumeClientsWithNothingNotCounted`, row 10572; the Clients screen, part 2).
   - Board rows 10571 (words and labels), 10572 (the rules behind figures: new-hire weeks in working days, a dash for
     no budget) and 10574 (comparisons for the secondary figures that had none; account 1205). Each part, its screens.
   - The work after 2fbbc96a (board row 10707, the 70 commits of 2fbbc96a..FIXED; its own record is the 8 files
     docs/fin-review-evidence/row10707-*.txt, which are run outputs and on no list): the overhead rate's mark wherever
     Ask AI and Analytics give a job's profit (`AssumeOverheadRate`; part 3); plain words in definitions and tooltips,
     with the formula under "Technical detail (for the accounting team)" and no table, setting or piece of code named
     (each part, its screens; the KPI Dictionary window, part 2); the percent text rule (`PercentText`, on part 1's
     list: a share of nothing is a dash and no percent reads "-0%"; each part, its screens); each total of the GL P&L
     named by what it holds (part 1); the P&L workbooks' notes under the table (part 1). And one mark this brief did
     not name before, though it was already there at 2fbbc96a (row 10571): `PartnerShownByAnotherName` in
     FinancialCaveats.cs, shown on Partner Financials (the file, part 1; the screen, part 3).
     The round before the last, the second look's fixes of 23 Dec (the 21 commits of 2d6be56b..892d6389; its record is
     2 of the 8 files, row10707-words2-red-green-2026-12-23.txt and row10707-format2-red-green-2026-12-23.txt), added three things
     to check:
     (a) The internal-names check (ClassChecks/InternalCodesAreNotShownTests.cs, a class check and on no list: an extra
     if you open it) now also fails on the Deltek tables the SQL reads, on Deltek's custom fields, on six developer's
     words and on a subscript written as code. Each part, its screens: is a Deltek table or field name still in any text
     a partner reads, and does the check's list leave out a name it should hold.
     (b) On Partner Financials the year-over-year difference is now the difference of the two figures as shown, each
     rounded to the dollar first (PartnerFinancialsViewModel.cs; the screen, part 3). The proof's independent side was
     changed in the same round to round the same way: in Independent.Prove1.cs the keys "YoY DIFF by month as shown"
     and "YoY difference, total as shown"; and two more keys of the independent side now give no share where there is
     nothing to divide by, "utilization line, share" (Independent.Prove2.cs) and "budget burn line share"
     (Independent.Prove3.cs). No AppFigures*.cs file changed in these 21 commits, nor in the 5 after them
     (892d6389..43a4345a). The 3 commits after 43a4345a did change both sides: AppFigures.cs and AppFigures.Prove2.cs,
     Independent.Prove2.cs and Independent.Prove3.cs (the app's side can now be read again in parts, and the GL lines
     of task 3). Part 2, with task 3: for each of the
     four keys, at FIXED, do the two sides still compare the same thing, and is the independent side still independent,
     or was it bent to match the app.
     (c) The workbooks write a dash for no budget and for no fee, and keep every real number a number: the part that
     lists each file, Kor.Operations.App/Financials/FinancialsWindow.xaml.cs (part 2) and
     Kor.Operations.App/PMTools/PmToolsExportService.cs (part 3). The 3 workbook fixtures that hold the expected text
     are test data and on no list.
     And one OPEN FAULT, reported and not fixed (part 3; the record is the last section of
     docs/fin-review-evidence/row10707-lastfix-red-green-2026-12-23.txt, a run output): a saved grade row is told as
     old-rule or new-rule only by whether its score fits today's formula of its parts. No rule version is stored with
     a saved row. So an old-rule row whose score fits by coincidence counts as a new-rule quarter. The app
     (HistoricalAnalyticsViewModel.cs) and the proof's own side (`SavedGrades` in Independent.Prove1.cs, on part 2's
     list) use the same test, so the comparison cannot see it. Part 3: where is the test, what does a partner see when
     an old-rule row passes it, how likely is a coincidental fit, and what is the smallest fix.
   - A GL P&L line that no posting run explains (part 1; the proof's side of it is task 3). When the ledger rows of a
     line of the GL statement do not add up to the posted line at any posting run, the app says so under the drill's
     title: "NOT EXPLAINED by posting order" (`GlProfitLossService.TieToPostedLine` and `PostedTie.Summary`, called
     from Kor.Operations.App/Financials/GlProfitLossView.xaml.cs; neither file changed after 43a4345a). Until 23 Dec
     the proof's own side wrote a constant 0 for how many such lines there are; since 3f57b5de both sides work it out
     line by line. One fact stated by the lead, not checkable by Codex: on 23 Dec the live gate printed 6 such lines,
     all the app's line 120, Job Cost Variance, in 202611 and 202612, for CAD, USA and All orgs; the largest amount
     left is 31.13. So the partners will meet such a line. Does the app say this plainly enough wherever that line's
     total or its list is shown: on the statement row itself, in the drill, in the workbook, in any MCP tool that
     gives the line; or only in the drill's summary, after a click? Does a total that holds such a line carry a mark?
2. WHAT A PARTNER SEES, whole, as task 5 of your second review. For each screen of your area at FIXED: each number
   against its own label, tooltip, definition (KPI Dictionary) and workbook column; any note that claims more than the
   code does; any place two screens show the same thing differently; a figure with no period or unit; an "unavailable"
   with no reason. Group by screen.

3. THE PROOF'S CLAIMS (part 2 alone). Each sentence of the proof document's 22 Dec sections and of the secondary-figures
   document, against the code and the registry (`ProofRegistry`, `ScreenFigureReasons`, proof-groups.txt, all in
   Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/DeltekProof):
   - Is a figure called proved that the comparison does not actually compare?
   - Is the Deltek side (the Independent*.cs files) truly independent of the app side (the AppFigures*.cs files)? The same
     SQL, or a call into the app's own code, on both sides proves nothing.
   - Do the 27 stated reasons hold, each one (`ProofRegistry.Reasons`)? Ian accepted these on 22 Dec.
   - Do the 3 more reasons of row 10574 hold (`ScreenFigureReasons.Reasons`)? These are PROPOSED: Ian has not accepted
     them. Say so if a document or the code treats them as accepted.
   - The proof document gives results for three commits: 9500eb41, af7c9ed9 and, in its section "The result at
     2fbbc96a" (written 23 Dec), 2fbbc96a, which it calls the third run. It gives no result for FIXED: the 70
     commits after 2fbbc96a are not covered by any run it reports, and the document says so itself
     ("Anything after 2fbbc96a. Later commits need their own run."). Its one section written after that, "How the
     release check reads a Deltek that is in use" (23 Dec), states rules and no result. The secondary-figures document is written on
     another base, 893b589d (its line 3), and still says that 20 of its comparisons were written and registered but
     NOT YET RUN LIVE. The proof document is the later of the two and says the 20 ran in the third run and all match
     (under "What the three board rows changed", row 10574). The two documents disagree, and the later one wins as the
     claim: check that the 20 are in the registry at FIXED and that the third run's counts can hold them, and say where
     either document still reads the other way. Flag every sentence that reads as if it covers the pinned commit, and
     every count you cannot rebuild from the registry at FIXED.
   - No section of the proof document was measured with stored rates (the first was measured before the rate rule
     itself): its figures ran on the configured rates. Since 23 Dec 13:02 the tables hold rates (task 1, the rate rule:
     stated by the lead, not checkable by Codex), and you cannot see the tables. Flag every figure of the proof whose
     value depends on a US dollar rate as measured on another path than the one the screens now take, and say whether
     the comparison's two sides would both read the stored rates or only one of them.
   - Case g of the rate rule (task 1) is now stated on both sides: in the app (FxRates.cs) and, written out again, on the
     proof's own side (Independent.Fx.cs, where a year below 1 takes the current year's rate, provisional; its comment
     says it is written from the rule and not by calling the app). Check that this is so: that the proof's side does
     not call the app's code for it, that the two sides would give the same rate for an amount of no year for their
     own reasons, and that both are the same ASSUMPTION and not a fact from Deltek. The keys it can touch: "9 Analytics
     / project totals / every job, invoices by month [$]" and every key whose proof side goes through `YearRate` or
     `PartnerYearRate` (find them with git grep in the DeltekProof folder).
   - One fact stated by the lead, not checkable by Codex: the first live comparison with stored rates ran on 23 Dec at
     892d6389 and was REFUSED on that one case (the app side 10,340.68, the proof's side 10,091.08), which is why case g
     was written. The run at FIXED is the lead's, and its result is in no document at FIXED.
   - The commit 43a4345a (5d680377..43a4345a, test code only) changed the proof in two ways. First, the group "9
     Analytics / Performance Summary / saved grades, first to last, KOR rows [n]" may now be empty on both sides, but
     only when "9 Analytics / Performance Summary / saved grades as shown, KOR rows [n]" matched with rows
     (`ProofRegistry.MayBeEmpty`). Second, it read the saved grades again after the app side's capture and refused
     the run if they had changed. That second way is gone at FIXED: the saved grades are now part of the raw side
     (Prove1Raw.cs) and fall under the settling rules of the next point. Is the may-be-empty case sound, or can it
     pass a run in which first-to-last should have had rows and both sides lost them the same way (the open fault of
     task 1 is one such way)? At FIXED an empty group whose source case is not settled counts as not reached
     (DeltekProofResult.cs): can that be got round? The fact behind it, stated by the lead and not checkable by
     Codex: on 23 Dec at 14:05 an older installed copy of the app saved the quarter's grades again by the rule
     replaced on 19 Dec, during a gate run at 5d680377, and that run was refused.
   - THE PROOF AND THE GATE AT FIXED, the 3 commits after 43a4345a (3f57b5de, 9e06cc02, c85d2be4), which no review
     has read. What they claim, to check against the code (Settlement.cs, SettlementTests.cs, GlTiesTests.cs,
     DeltekProofLiveTests.cs, DeltekProofResult.cs, RawDeltek.cs and the two AppFigures files, on your list; and your
     extra, Kor.Operations.Framework.Cli/Program.ReleaseGate.cs, `JudgeSettlement`): the gate no longer refuses a
     run because a Deltek table moved during the read (before, it refused when any of nine tables moved); the raw
     side (Deltek's tables, KOR's rates, the saved grades) is read before and after the app's side; a case is settled
     by the first read, when the app equals the independent figure of both raw reads and those two are the same
     figure, or it is read again, only the parts of the app that hold it, between two raw reads, up to 3 times
     (`Settlement.MaxRounds`, the gate's `MostReadAgain`); a case never settled differs whatever its last values are,
     and the gate refuses it by name; the result file is format 2 (`ResultSchema`), which says for each case how it
     was settled, and the gate refuses format 1 and a file that does not say. The proof document's own section on
     these rules at FIXED, "How the release check reads a Deltek that is in use", is a claim to check like the rest:
     each of its numbered rules and its last line ("What the check still cannot see") against the code.
     Attack exactly this. Can a wrong app figure now pass: a posting that hides it (Settlement.cs names one way
     itself, a table that moved and moved back between two raw reads; is that the one way, and how wide is it with
     batches a short time apart); a case that counts as settled without a matching read (in `Settlement.RunAsync`
     and `IsSettled`, in the "not kept in Deltek" and `ZeroByRule` cases, in a case that first comes with a later
     read, in what `Same` lets through as the same figure, and in the gate, which reads the file and not the run: can
     a file say "first read" or "read again" for a case no read settled); a part of the app that is never read again
     (which part holds a case is `AppFigures.Batches`, which Settlement.cs says it does not cover: does every case
     belong to a part, and what happens to one that belongs to none). And can the paused Collections exception cover
     more than its two cases ("7 Collections / installed server / Original [$]" and "... / Outstanding [$]",
     `Settlement.Paused`, the gate's `PausedCollectionsCases` and `PausedCollectionsTest`): another case, another
     result than "differs", another failing test, or a failure of that test for another cause.
   - The GL lines no posting run explains (task 1 gives the app's side and the lead's fact of the 6 lines). Until
     3f57b5de the proof's own side wrote a constant 0 for "lines not explained by posting order [n]"; it now works
     the count out from its raw rows, and both sides also give each line with the amount it leaves ("amount not
     explained by posting order [$]", `Independent.Ties` in Independent.Prove3.cs, `AppFigures.Ties`, GlTiesTests.cs).
     The gate prints each such line and does not refuse for it. Is the proof's side independent here, or the app's
     rule (`GlProfitLossService.TieToPostedLine`) written twice; can an app that hides such a line, invents one or
     puts it on the wrong line still match; and is printing without refusing right, when the proof document says
     such a line "is in Deltek itself"?
   You cannot run the comparison. Judge what it compares, not whether it passes.

4. THE ASSUMPTIONS. Is each mark in FinancialCaveats.cs shown wherever its figure is read in your area (screen, detail,
   drill, export, KPI Dictionary text, MCP tool text)? Is any assumption made in the code of your area but NOT marked: a
   rate, an account list, a cut-off date or a population left out that a partner would take as fact?
   One to check by name: case g of the rate rule (task 1), the lead's assumption that Ian has not yet confirmed.
   FinancialCaveats.cs is not among the 28 files the 8 commits after 892d6389 changed, so it holds no new mark for it: the code
   carries it as the rate's reason (`FxRates.NoYearReason`, `NoYearWhy`) and as provisional. Is that shown wherever a
   figure of your area holds an amount of no year, and should it be a mark of its own?

## Output
One response file per part, in docs/codex, and nothing else:
CODEX-FINANCIALS-THIRD-REVIEW-2026-12-22-RESPONSE-1.md, -RESPONSE-2.md, -RESPONSE-3.md.
Five sections matching tasks 0 to 4 (parts 1 and 3 write "task 3: part 2"), every finding with file:line at the FIXED
commit, severity BLOCKER / MAJOR / MINOR, counts as X of Y (the files you read as X of your part's list, plus the extras
by name), and a last section "Not checked" listing what you could not read or decide from code alone (live-data
questions with the query that would settle them).

## The three parts (one Codex session per part; each reads THIS brief whole, then only its part's area)
- Part 1, CODEX-FINANCIALS-THIRD-REVIEW-2026-12-22-1.md: Executive Summary and the P&L (Billed and Posted, the shared
  presenter, the drills), Cash, AR, Revenue, Backlog, firm health, the utilization services, the US dollar rate rule and
  its FileSync job, the assumptions file, the MCP Financials tools other than the people tools. 24 of the 81.
- Part 2, CODEX-FINANCIALS-THIRD-REVIEW-2026-12-22-2.md: the Financials Overview, Clients, Revenue Forecast, the project
  page, the KPI Dictionary, D06, and task 3 (the proof). 27 of the 81.
- Part 3, CODEX-FINANCIALS-THIRD-REVIEW-2026-12-22-3.md: Analytics & Insights, the grades and the three grading rules,
  the PM and DM scores, Staff Utilization, Workload Meeting, the PM Tools exports, Partner Financials, the MCP people
  tools and the /ask text. 30 of the 81.
A test file that covers more than one area is listed in one part only, by its name and not by its content. If a finding
of yours needs a file on another part's list, read it and count it as extra.

## How to start (for Ian: three Codex sessions, one line each)
Start each session in the folder `C:\VIsual Studio Projects\Operations-fin-codex`: it holds these four files (branch
fin-r27-codex-brief) and can read the pinned commit by its sha. If the lead has put the four files in another checkout,
use that folder in the three lines and change nothing else. No start lines of the second review were found to copy
(searched docs/codex at the pin and the closing folder, docs/fin-closing-2026-12-22), so these are written plainly:

1. `In C:\VIsual Studio Projects\Operations-fin-codex, read docs/codex/CODEX-FINANCIALS-THIRD-REVIEW-2026-12-22.md whole, then docs/codex/CODEX-FINANCIALS-THIRD-REVIEW-2026-12-22-1.md, and do what they say for part 1. Read-only: write only docs/codex/CODEX-FINANCIALS-THIRD-REVIEW-2026-12-22-RESPONSE-1.md.`
2. `In C:\VIsual Studio Projects\Operations-fin-codex, read docs/codex/CODEX-FINANCIALS-THIRD-REVIEW-2026-12-22.md whole, then docs/codex/CODEX-FINANCIALS-THIRD-REVIEW-2026-12-22-2.md, and do what they say for part 2. Read-only: write only docs/codex/CODEX-FINANCIALS-THIRD-REVIEW-2026-12-22-RESPONSE-2.md.`
3. `In C:\VIsual Studio Projects\Operations-fin-codex, read docs/codex/CODEX-FINANCIALS-THIRD-REVIEW-2026-12-22.md whole, then docs/codex/CODEX-FINANCIALS-THIRD-REVIEW-2026-12-22-3.md, and do what they say for part 3. Read-only: write only docs/codex/CODEX-FINANCIALS-THIRD-REVIEW-2026-12-22-RESPONSE-3.md.`
