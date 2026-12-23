# CODEX - Financials: third review, the last audit before the partners see it, 22 Dec 2026

FOR THE LEAD, before Ian starts Codex: if the screen look or a fix moves the commit, change the sha on the FIXED line below
and nowhere else. It is written once in these four files. Every size in them is labelled "measured at the first pin".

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
- FIXED: Operations origin/develop at 2fbbc96a9491801052dc87a52b147ef3586d59cb
- BEFORE: a9f54ef8 (the commit your second review read).
Read with `git show <FIXED>:<path>`, search with `git grep <pattern> <FIXED>`, compare with
`git diff <BEFORE> <FIXED> -- <path>`. Never fetch, pull or read the working folder's files directly: the working folder may
be at another commit. The documents named below are read the same way, with `git show <FIXED>:<path>`. The four files of
this brief are the one exception: they are read from the folder Ian gives you.

Size of the change, measured at the first pin with `git diff --shortstat <BEFORE> <FIXED>`: 476 files, +51,870 / -7,180
lines, 345 commits. Most of that is not yours:
- IN SCOPE: 289 of 476 files, +32,361 / -4,754 lines. Each belongs to exactly one part and is listed in that part's file
  with its size: part 1 has 116, part 2 has 80, part 3 has 93.
- OUT OF SCOPE: 187 of 476 files. By reason (files, bytes at the first pin):
  - 54, 1,776,153: Standard Details (the app, its tests, its documents), merged from another team in the same range
  - 37, 545,963: development tools, release scripts, the app shell (home window, window fit) and its tests
  - 35, 484,579: run outputs (docs/fin-review-evidence), the closing folder, the two adversarial-round records
  - 18, 168,575: Compensation and Collections (paused), the AR alert
  - 10, 284,197: Business Development
  - 10, 278,293: the four class checks (Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/ClassChecks): your second
    review's task 3, not a task here
  - 11, 28,435: the MCP smoke program
  - 7, 235,516: test data (fixtures, golden files)
  - 4, 8,188: the second review's brief and part files (the form of this one)
  - 1, 16,811: Inspections
If `git diff --name-only <BEFORE> <FIXED>` lists a file that is in no part's list and fits none of these ten reasons, say so
under "Not checked": it fell between the parts.

How much each part is asked to read. Your second review gave no figure, so it was measured for this brief at that review's
own pin: its 177 changed files were 3,405,130 bytes; the files its part 1 says it read (76, by the position list in its
response) are 2,079,619 bytes, and part 3's (99) are 1,882,296; part 2 names 111 files and gives no list, so it was not
measured. No part here is asked for more than 1,882,296 bytes: part 1 is 1,673,949, part 2 is 1,833,792, part 3 is
1,835,065 (each part's file shows the sum). To fit, the class checks, the test data and the run outputs were left out of
the lists. Open one of those, or an unchanged file, only where a changed line or a leftover you are judging leads there,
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
  (21 December)" (the 22 Dec sections), and docs/KOR-Financials-Secondary-Figures-One-By-One-2026-12-22.md.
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
   - The proof document gives results for commits 9500eb41 and af7c9ed9, not for FIXED. The secondary-figures
     document is written on a third base, 893b589d (its line 3), and says itself that 20 of its comparisons were
     written and registered but NOT YET RUN LIVE: do not read those 20 as proved, and say where a sentence does. Flag
     every sentence that reads as if it covers the pinned commit, and every count you cannot rebuild from the registry
     at FIXED.
   You cannot run the comparison. Judge what it compares, not whether it passes.

4. THE ASSUMPTIONS. Is each mark in FinancialCaveats.cs shown wherever its figure is read in your area (screen, detail,
   drill, export, KPI Dictionary text, MCP tool text)? Is any assumption made in the code of your area but NOT marked: a
   rate, an account list, a cut-off date or a population left out that a partner would take as fact?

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
