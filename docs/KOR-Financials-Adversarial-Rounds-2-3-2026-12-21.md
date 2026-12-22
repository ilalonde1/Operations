# Financials adversarial rounds 2 and 3, the second code review and the summary figures, 21-22 Dec 2026 (rows 10464, 10473)

Copied from the lead's scratchpad on 22 Dec so that a cleared temp folder loses nothing. Each part is the file as the workers and the lead wrote it; findings are claims with their evidence paths.

---

## File: R2-FINDINGS-ACCOUNTANT.md

Round 2, accountant, at cfd89923. Evidence: probe tests R2bProbeTests, R2bProbe2Tests, R2bProbe3Tests in worktree Operations-r2b (uncommitted), scripts in r2b, proof-items.md, all in this scratchpad. Each is a claim until confirmed.
A1 Net Income tile: text says it includes "principal compensation" (ExecutiveSummaryService.cs, dictionary twice). Partner draws 833,600 and profit share 454,978 are posted to equity (3100, 3200); 8000 and 8100 are empty.
A2 Days Sales Outstanding 164: text says average days an invoice sits before collection. It is receivables over billings times 365. Receipts in the same 12 months, 5,297,224, averaged 96.6 days.
A3 PM, DM and staff dollars per hour called whole-life: timesheets start 1 Jan 2019, billing does not. 308 of 2,239 jobs have earlier labour, 15.8M billed before 2019. Without those jobs E0026 44 to 67, P0015 65 to 55, P0006 59 to 49. Staff: 37 of 792 jobs.
A4 "Projects 781" active: 181 In Pursuit with no fee, time or invoice; 128 promotional; 7 overhead; 465 won.
A5 Clients: Tenure "years since the client's first project opened" starts two or more years after the first invoice for 129 clients; 415 billed clients show a dash. Cold Clients 372: 45 had time or invoices within 12 months, 391 inactive undated clients are missed.
A6 Team-Days Remaining 132 divides by a fixed 35 "production headcount"; 21 people logged production time in the last 12 weeks, which gives 221.
A7 /ask get_at_risk_projects returns 262, of which 201 not active; its first 25 rows hold 1 active job. Overview: 39 At Risk, 68 Critical.
A8 /ask get_collection_exposure 1.85 "matches the tile by construction"; the tile shows 1.22.
A9 % Fee Unbilled tooltip "Lots of work has been done but not yet invoiced": it is fee not yet billed, worked or not; 16 such jobs, 1,297,510, have no hour or invoice ever.
A10 Months of Runway 35.1: 5.57M of 13.82M backlog is on jobs with no time or invoice since May; without them about 21.
A11 Hours Remaining 34,742 is 75,863 left on 199 jobs less 41,121 overrun on 252 others.
A12 Repeat clients 41% counts records with no fee or billing; 33% on jobs worth something.
A13 Staff Utilization counts weeks before hire as available: E0062, hired 3 August, 100% over 12 weeks, 37% "Low" over 52. 6 of 9 down arrows are people with no time in the last 7 days.
A14 "Top collection risk" names a job owing 48,212 because it billed little lately; another active job owes 92,400, of which 70,980 over 90 days old.
A15 false texts: "3-month posting lag" (ledgers equal the GL through November); the Forecast names PRSummaryMain as its source (it is invoices); "Time records start in 2020" (2019); /ask calls the Labor Margin to Net Income gap "overhead" (the dictionary says not to).

---

## File: R2-FINDINGS-PARTNER.md

Round 2, sceptical partner, at cfd89923. Evidence: pictures and text in look2, uncommitted test files in worktree Operations-r2a. Each is a claim until confirmed. (L) = the reviewer confirmed it live.
P1 Analytics, Duration: "0 mo" on 1,066 of 2,239 jobs. 31030-01 has 2,924 hours from Sep 2022 to Feb 2025 (L); Deltek's close date equals its open date.
P2 Capacity grids: "0.0%" budget used on 154 jobs with engineering hours and no budget (01195-05: 27 h). 107 no-budget jobs show a Total Fee although the dictionary says "no fee".
P3 Multiplier tooltip: below 2.0 "isn't even covering the labor cost". 31199-01 is 1.66: billed US$31,000, labour US$18,713 (L). 2.0-3.0 "no real profit", but 31097-01 is 2.82 with a 6% margin.
P4 Workload Meeting rates tooltip says budgets use peer matching; the default, and PM Capacity's label, is fee divided by a target rate.
P5 PM detail: the two Billing Velocity tips say "posted" only; the figure is all invoices.
P6 A person's trend text: "A change of -3 points is bigger than the normal wobble (±3), so it is Slipping."
P7 PM Estimation Accuracy (30% of the PM grade) ranks the error in HOURS, so managers of big jobs lose: Jim avg estimate 613 h, error 542 h (88%), part 0, score 46; Bryson 91 h, 75 h (82%), part 92, score 79; Markulin 362 h, 278 h (77%), part 23, score 51. Ranked by percent: Jim 60, Bryson 70, Markulin 65.
P8 Two "performance" grades per partner with nothing to tell them apart (Jim F and B+, Markulin D- and B+, Conor F and B-). The grade page says "one rule for everyone" and that budget data failed its tests, yet the PM grade rests 60% on budgets.
P9 Staff reasons "$0-$25K jobs went well" (+51% to +109%, five of eight partners): "typical" is the median of the 98 small jobs with 50+ hours ($151/h), but it is compared with all 1,525 small jobs, and 1,333 of them beat it. Three people are told how they run them "is worth sharing".
P10 P&L: bad debt is booked only in December ($251,734 plus US$194,166 in 2025, none in 2026) (L); nothing on the P&L or the Net Income tile says so.
P11 AR includes GST, billings do not; neither says so (01803-01: billed $1,875, AR $1,968.75). It inflates DSO and AR against billing.
P12 "Utilization" is the billable share on the Executive Summary (81.5%) and hours against target on Staff Utilization (Jim 102%, billable 63%).
P13 Round 1 finding 13, left over: "How to read the grades" still says "how much their jobs earn per hour".
P14 From the proof registry (BM_TrendArrow): a job's trend arrow on Partner Financials reads flat when billing goes from nothing to a credit, or from a credit back to nothing (6 of 729 jobs in 2025, 2 of 707 in 2026); PartnerFinancialsViewModel.cs:204, the prev3 < 0.01 branch.

---

## File: R2-FINDINGS-BREAKER.md

Round 2, breaker, at cfd89923. Evidence: grid.md, offline.txt, live.txt and look\ in r2c in this scratchpad; R2BreakerTests.cs uncommitted in worktree Operations-r2c (paths below are under its Kor.Operations.App). Each is a claim until confirmed.
B1 Workload Meeting, "BUDGET ESTIMATION RATES" box after Recalculate: filled once, at CompositionModules\AppModule.cs:113. With the target changed to 100 and the window refreshed, budgets used 100 and the box still said 185.
B2 PM Capacity, Eng and Draft Hours Remaining tooltips and dictionary say "across all active projects"; the default 6,620 and 4,339 cover the 60 hot-list jobs (Definitions.PmTools.cs:33,42). Round 1 finding 18, left over.
B3 Filtered exports claim the whole scope: with PM = Sam the PM Capacity and Overview workbooks say "All active jobs: 4" and list one; PM Groups the same with My Projects on; the meeting workbook uses the same line (PMTools\PmToolsExportService.cs, Basis). Round 1 finding 27, left over.
B4 Executive tile, Copy summary: Backlog copied on the hot list and on All active gives different amounts under identical words, "the hot list or All active, as chosen" (Financials\MetricDetailVm.cs:674). During a scope switch it says "All Active · 0 projects".
B5 PM Tools keeps old budgets after Recalculate: reopening PM Capacity does not reread for up to 90 minutes and gives no warning. Live, moving the target from 185 to 250 takes Critical from 10 to 19, so the Overview and PM Capacity would disagree.
B6 P&L ranges that include the unfinished month: Billed CAD shows Net -$175,714 under "Whole months Dec 2026" on 21 December; GL CAD -$155,005. Neither says the month is unfinished.
B7 GL drill for December: All orgs Revenue shows 23,140 in the cell and -360 in the drill. Cells that tie, October to December: CAD 44 of 47, USA 13 of 14, All 44 of 48; every miss is in December.
B8 Pressing Executive Summary during a scope switch brings back the old scope's figures under the newly lit button, though labelled "Scope: Watchlist" (round 1 finding 23, left over).
B9 Billed P&L shows $0 for a future month where GL P&L explains instead; MoM % divides by a negative prior month (code only).

---

## File: R3-FINDINGS-ACCOUNTANT.md

Round 3, accountant, at 47d178db. Evidence: r3b (dump.tsv, cache1, live1.log) and grid3-2.md in this scratchpad; probe R3bProbeTests.cs uncommitted in worktree Operations-r3b. The lead's live proof run at the fix commit: live-head-proof.log (718 groups match, 88 differ). Each is a claim until confirmed.
C1 FIXED by the lead (fin-r4-mcp, commit after 47d178db "The Clients read works again"): JobCostSql.DirectLaborPerWbs1 put a 3-column read inside a 2-column UNION; the Clients read failed on live Deltek.
C2 Two clocks. SQL that uses GETDATE() runs on the Deltek server's date, which was already 22 Dec at 22:07 Pacific on 21 Dec; the other screens and the proof use the PC's date. Uses: ProjectAnalyticsService 5, EmployeeAnalyticsService 5, JobActivity 3, JobCostSql 1 (NotAfterToday). Seen: weekly billable trend and get_employee_utilization cover 30 Sep-22 Dec (10,459.0 h) while Staff Utilization "12 weeks" covers 29 Sep-21 Dec (10,624.5 h); job 31116-01 shows 101.5 drafting hours against 100.5 dated to today and 50.81 more labour; a 2,415 invoice is aged 61-90 in Analytics and 31-60 by today's date. In the lead's live run this is why Overview, Clients, Workload Meeting and Analytics differ on one job each (134.65 of profit, 50.81 of labour, 1 hour) and Performance Summary hours differ by 3.5.
C3 Manager grades: PmPerformanceService.cs:45 keeps jobs with labour before 2019 in delivery and estimation (60% of the grade), though their hours are incomplete: 208 of 900 closed jobs ranked for PM estimation; 147 of 342 in the Budget Accuracy card. Without them the order changes (one PM 1.122 to 0.701, another 0.640 to 0.755).
C4 Duration counts timesheet lines with no hours: 54,279 of 287,609 lines hold none; 280 of 3,019 dated jobs read over a month long, 32 over a year; 30814-01 shows 16.7 months, 0.0 by hours and invoices; 31000-01 shows 41, real 15.9. The proof uses the same rule. Last Activity already requires hours.
C5 Team-Days Remaining still nets overrun: Definitions.Core.cs:104 says the two "are not netted", line 145 nets them: (75,863 - 36,795) / 7.5 / 21 = 248; hours left alone give 482.
C6 YoY Trend's 2021 row is two months of jobs: Deltek's OpenDate starts November 2021 and is empty on 7,862 of 10,019 client jobs; the table shows 2021 as 49 jobs / 2.10M beside 2022 at 276 / 12.75M; the note counts 1,010 undated jobs but not this; get_project_yoy_trend says nothing.
C7 The proof's own side for Staff Utilization Status and Trend arrow lacks the hire-date rule and the no-arrow rule (A13): 10 of 162 Staff figures differ in the lead's live run (E0062 High against Normal; 8 to 9 arrows per period).
C8 proof-groups.txt is not what the run compares: 11 lines (Hours left, Hours over and others added tonight).
C9 Texts: Definitions.BilledPnL.cs:51 ("GL posting lags") contradicts line 79; FinancialsWindow.xaml:2460 says "Posting runs behind".
LATER (not for this batch): Project Billable % 99.995% on every row; period 0 shown as month "0"; get_firm_utilization_by_year says "Approved time only"; "Backlog Declining" always shown; peer budgets; overhead rate 1.65 against about 1.10 implied.

---

## File: R3-FINDINGS-PARTNER.md

Round 3, sceptical partner, at 47d178db with a local two-column patch of JobCostSql (same shape as cfe9fbef). Evidence: look3 in this scratchpad (pictures, text, grids, workbooks, raw\ for the rebuilds). Each is a claim until confirmed.
Q1 Clients, Total Clients tile reads "378 repeat ( 33% of the 0 with a fee or a billing)"; the base is 1,137. ClientsWithValuedJobCount is never notified after load (FinancialsViewModel.cs, about line 859).
Q2 Own-work grade reasons (Performance Summary, Jing Zheng): "+3 pts" on billable time, "-3 pts" on value, then "Together that brought the overall down by 3 points"; her score is 76 against typical 75 and the equation on the same panel is 75 + 3.4 - 2.7 = 75.7. GradeReasoning.cs:63-67 sums only the weak points.
Q3 Overview workbook against its screen: 33 jobs that are Critical, At Risk or Watch on screen are "Healthy" in the workbook (9, 14 and 10); 01728-01 is Critical on screen (margin -162%) and Healthy in the export. PM Capacity's workbook matches its screen.
Q4 Hours left, three ways: the Overview shows 75,863 left and 36,795 over and says they "are not netted"; Team-Days Remaining beside it nets them (248.05; un-netted 481.7); PM Capacity's "Eng Hours Remaining 20,276" is 45,140 left - 21,926 over - 2,938 h on no-budget jobs, and "Draft 14,467" is 33,453 - 17,599 - 1,388.
Q5 % Hours Spent 80% counts 4,326 h on the 487 no-budget jobs against budgets that leave them out (77.3% on budgeted jobs); its tooltip says "engineering hours" and it is engineering plus drafting.
Q6 "Net Income", three rules and no word on screen: Executive Summary T12 414,955 leaves out Dividend Income (account 4500: 386,592); Billed P&L Jan-Nov CAD 856,742 also without dividends; GL P&L, same range and org, 1,232,127 with 375,194 of dividends. The Billed banner says "Posted to GL: $3,999,181 | Δ $0" while the GL tab's Revenue tile reads $4,537,188. The tile's dictionary text calls it "the number that goes on a P&L report".
Q7 "Over budget" counts differ: Executive Summary and PM Capacity show 87 (engineering only), the Overview "over on 95" (engineering plus drafting); neither says which.
Q8 Half fixed from round 2: the GST note (P11) is in the dictionary only, not on the Clients AR tooltips.
LATER (not for this batch): a client is the party last invoiced, not Deltek's project client, and no tooltip says so; Partner Financials converts USD at 1.378457 and everything else at 1.36; Overview workbook row 1 "Column2..Column12" and a SeverityScore column; TTM column empty in both P&L workbooks; "Jim" and "James" DesRoches, "Watchlist" and "Hot list"; Delivery Risk tile 69 against 68 rows; Analytics "Margin" in dollars, the Overview's a percent; "Did well ... (+0 pts)"; staff detail footer "13 weeks shown (the last 12 weeks)"; Total Clients drops 340 clients with no fee or billing; Delivery Health counts running jobs as healthy.

---

## File: R3-FINDINGS-BREAKER.md

Round 3, breaker, at 47d178db (with cfe9fbef applied). Evidence: r3c in this scratchpad (grid.md, r3-offline.txt, live.txt, look\gldrill-prev1.txt, look2\capacity.txt); doubles in worktree Operations-r3c, Kor.Operations.App\Kor.Transmittals.App.Tests\Financials\R3BreakerTests.cs (uncommitted). Each is a claim until confirmed.
K1 The GL P&L drill tells every month it is unposted: a fully posted cell opens a drill headed "Posted GL line $0 = 0 grouped entries in it" with its ledger rows marked "In the ledgers, not yet in the posted GL". Seen live: Revenue Nov-26 CAD, cell $414,341; Revenue Oct-26 ($346,210); Salaries & Benefits Oct-26 (-$162,054). Wrong words on 109 of 109 non-zero cells, October to December. Cause: GlProfitLossView.xaml.cs:836, PnLPeriodAmountRow.AmountRaw is never set, so line 781 passes 0 as the posted line; the tests pass the real cell, so they stay green. Repeat: R3BreakerTests.W1_TheGlDrillRow_AndThePostedLineItPasses.
K2 After a failed Recalculate, PM Tools can show budgets at one rate under a box naming another (by double): a PM Capacity Refresh is in flight when Recalculate (185 to 250) is pressed; its rows land at 250 and the recalculation then fails; the box says 185, the budget is 4.00 h (5.41 at 185), no warning, and reopening does not reread; the mirror case leaves the box at 250 over budgets at 185. Cause: PmToolsViewModel.cs:579 records the rates when the read starts; FinancialsService.cs:426-486, 1734 builds budgets from the rates when the rows return. Repeat: R3BreakerTests.R1. Also: when the reread after a good Recalculate fails, PM Tools keeps the old budgets and box with "Unable to load" and does not say the Financials window is now at other rates.
K3 (with the rules worker, not here) PM Capacity and the Workload Meeting net hours and take off no-budget jobs: hot list Eng 6,620 and Draft 4,339 against the Overview's 16,240 left, 3,848 over, 6 jobs with no budget.
LATER (not for this batch): Billed P&L Current, Prior and YTD read 0 for a range ending in a month not begun; Staff Utilization new-hire availability in calendar days (117% on the second Friday; nobody live affected); average 0.0 beside 300 hours when the hire date is after the hours; drafter-grouped workbooks list a job under two drafters twice; Clients tiles stay at all clients while the list is searched.

---

## File: REVIEW2-FINDINGS.md

Second code review, kor_review verdicts 41819c81..2b2c5746 read 01:37 22 Dec: 83 of 126 approve, 43 changes, 0 without verdict. Logs rev2-*.log (19), review2-verdicts-after.txt. Worker's claims; confirm each.
TRUE at the head, a user sees it (fix before a push; paths under Kor.Operations.App unless said):
V1 PMTools/HistoricalAnalyticsWindow.xaml.cs:93-97, finally near 151: a Recalculate that settles while Analytics loads is lost; budgets, deltas and accuracy stay at the earlier rates, no warning. Fix: after IsLoading = false, reload if RatesChanged.
V2 Financials/FinancialsWindow.xaml.cs:461-464: the utilization workbook's table is built from RangeUsed(), so the title row is the table header and the real headings a data row. Fix: table from row 3.
V3 Financials/PnlPresenterParts.cs:313 and :386: the bad debt note sits in A4 and column A is autofitted, so Section is as wide as the note in each P&L export. Fix: wrap or merge.
V4 Financials/GlProfitLossView.xaml.cs:420 (ReadDecimal, :669): the Billed period breakdown shows $0 for a month not begun; the grid shows a dash. Fix: ReadNullable.
V5 Financials/GlProfitLossPresenter.cs:596: a dividend netting under 0.50 leaves the fragment " With it: $X." under Net Income.
V6 PMTools/HistoricalAnalyticsWindow.xaml:1099: the YoY "No rate" tooltip names Med $/Hr, which that table lacks.
V7 PMTools/AnalyticsAiService.cs:104: calls get_at_risk_projects the over-budget watchlist; it is the gap-rule list now.
V8 Financials/ProjectFinancialDetailWindow.xaml:245: the Total Value tooltip says fixed plus hourly; the figure includes billing past the fee.
V9 docs/KOR-Financials-Deltek-Proof-2026-12-21.md:102, :285: Clients margin "labour cost posted by Deltek"; the code is JobCostSql.DirectLaborPerWbs1 (FinancialsService.cs:1185).
V10 PMTools/HistoricalAnalyticsViewModel.FilterBar.cs:61-66: two undated-job counts of different scope side by side under a filter.
TRUE, no figure, but they hold approvals:
H1 Kor.Operations.Mcp.Smoke/TestCases.cs:140: the question asks for the over-budget count while the calibrator expects the gap-rule count.
H2 DeliveryGapRule.cs:21-29 duplicates DeliveryConfidenceCalculator.cs:46-82.
H3 Kor.Operations.Framework.Cli/Program.ReleaseGate.cs:90: -SkipPublish with the staged exe missing and an old zip ships unjudged; :353, :397, :415 duplicate TestDiff.ReadTrx, FileSha256, Git.Exec.
H4 DeltekProof/Independent.Money.cs:335 GL MoM % (check: fixed in 734643c9 on fin-r12-last, after the reviewed head).
STILL WITHOUT APPROVAL (43), and the piece that would settle each after the fixes:
- 08507aba, a95263a2, 808dd73a, bf337672: no piece can settle them (nearest building tip 79618b6c makes a 373,000-character chunk, over the cap): needs Ian's push exception or a tool change.
- c1266aea, a2671dd5: the tool refuses: their tests pass on the parent while the message claims red.
- ffe4c277, ddfbffa6, 70bb5c6c, 17b3c141, 1351ef63: rerun a4857fa394..1351ef63cb.
- 779effa6, 253ae6b2, f6b683d6, e3f98355, ae1a825f, 92bcfc71, b7e3d29f: rerun 331f276726..b7e3d29fbc.
- 55eed849..9c8eefe7 (8): rerun fb4df87e8a..9c8eefe797.
- 2a4a74c3..5919c81f (13): rerun cfe9fbefed..5919c81f80.
- merges 8d25c109, a4857fa3, 88fa65af, 45c82880: rerun 7c79ca2887..<head>, no --again.
- NOT YET REVIEWED AT ALL: the commits after 2b2c5746 (fin-r12-last 6 commits to 3e2e89cb, and 670511b5).
LATER: Meeting stuck "still being read" after a failed create or delete; Delivery Risk drill counts over-budget on engineering hours (MetricDetailVm.cs:209); AtRiskProjectsTool wording in peer mode; unlabelled Fee in the utilization workbook; MCP alerts saying "overdue"; notes without wrapping; stale comments, doubled summary blocks, text-only tests, dead code.

---

## File: SUMMARY-DATA.md

# Financials summary data, night of 21-22 Dec 2026 (row 10464). Every number is copied from the file named; nothing from memory.
Files (all in this scratchpad): S0 = old\evidence\pm-dm-scores.txt; A3 = scores-a3.md; P7 = scores-p7.md; C3 = scores-c3.md; GB = old\grades-before.txt; APP = r3x-cache3\app.txt (live read 2026-12-21, commit 2382ae79 per C3); R2-A/B/P and R3-A/B/P = R2-/R3-FINDINGS-ACCOUNTANT/BREAKER/PARTNER.md; ST = state.txt; GATE = last-gate-live.txt; RATES = rates-before-after.md; CSV = rev-client-profits.csv; RS = reasons.md.

## 1. PM scores, 16 people
Columns: S0 "after" (cfd89923) | A3 after | P7 column "ranked on total percent (P7)" | C3 after | last minus first.
| Who | Start of tonight | After pre-2019 $/h rule | After percent (P7) | Now (after C3) | Change start to now |
|---|---:|---:|---:|---:|---:|
| Katherine Reid | 84 | 84 | 84 | 84 | 0 |
| Helena Trajic | 79 | 69 | 72 | 60 | -19 |
| John Bryson | 79 | 79 | 70 | 79 | 0 |
| Omar Alcazar Pastrana | 72 | 72 | 79 | 67 | -5 |
| John Zickmantel | 70 | 80 | 73 | 71 | +1 |
| Jeremy Atkinson | 65 | 60 | 74 | 65 | 0 |
| Rory Beirne | 63 | 62 | 71 | 68 | +5 |
| Mark Bakhtavar | 62 | 66 | 59 | 56 | -6 |
| Jason Stuart | 59 | 58 | 58 | 54 | -5 |
| Kevin Wurmlinger | 58 | 56 | 46 | 45 | -13 |
| Griffin Dow | 54 | 54 | 54 | 54 | 0 |
| John Markulin | 51 | 50 | 64 | 58 | +7 |
| James DesRoches | 46 | 47 | 61 | 60 | +14 |
| Andréa Neuviale | 44 | 49 | 40 | 71 | +27 |
| Adrian Crowder | 42 | 42 | 28 | 29 | -13 |
| Conor Murtagh | 37 | 37 | 32 | 32 | -5 |

Joins checked for 16 of 16: S0 after = A3 before; A3 after = P7 "before P7" column; P7 column = C3 before. No mismatch. C3 after = APP "PM Summary / Score" for 16 of 16.
Name spelling differs: S0 "Andrea Neuviale", A3/P7/C3/APP "Andréa Neuviale". "Now" is the read at 2382ae79; not read again at the final commit 3e2e89cb.

## 2. DM scores, 15 people (same columns)
| Who | Start of tonight | After pre-2019 $/h rule | After percent (P7) | Now (after C3) | Change start to now |
|---|---:|---:|---:|---:|---:|
| Christopher Ford | 86 | 86 | 86 | 80 | -6 |
| Ian Lalonde | 85 | 85 | 85 | 85 | 0 |
| Manisha Gosal | 69 | 71 | 71 | 71 | +2 |
| Kevin Wurmlinger | 69 | 69 | 69 | 69 | 0 |
| Serban Acosti | 59 | 61 | 68 | 67 | +8 |
| Nelson Yu | 59 | 59 | 41 | 41 | -18 |
| Jason Stuart | 58 | 56 | 43 | 25 | -33 |
| Kyle Frank | 53 | 53 | 55 | 62 | +9 |
| Michael Mousa | 53 | 50 | 58 | 62 | +9 |
| Lindsay Finnigan | 52 | 52 | 64 | 63 | +11 |
| Szymon Szarkiewicz | 50 | 52 | 47 | 47 | -3 |
| Jing Zheng | 40 | 37 | 37 | 36 | -4 |
| Tim Verkerk | 34 | 34 | 34 | 24 | -10 |
| Jing Quan Li | 32 | 36 | 41 | 43 | +11 |
| Emilio Gonzalez | 20 | 20 | 20 | 20 | 0 |

Joins checked for 15 of 15, same three as part 1. No mismatch. C3 after = APP "DM Summary / Score" for 15 of 15.

## 3. Staff scores, 20 people
Columns: code (A3) | name (r3x-cache3\EM.tsv) | GB score | A3 before | A3 after | A3 after minus GB | A3 after minus A3 before.
| Code | Name (EM.tsv) | Before today | Start of tonight | Now | Change before today to now | Change tonight |
|---|---|---:|---:|---:|---:|---:|
| 00061 | Islam Shabana | 80 | 81 | 79 | -1 | -2 |
| E0004 | Christopher Ford | 78 | 78 | 78 | 0 | 0 |
| E0005 | Conor Murtagh | 56 | 70 | 70 | +14 | 0 |
| E0008 | Nelson Yu | 69 | 74 | 74 | +5 | 0 |
| E0012 | Michael Mousa | 77 | 76 | 76 | -1 | 0 |
| E0014 | Omar Alcazar Pastrana | 83 | 78 | 78 | -5 | 0 |
| E0016 | Jing Zheng | 76 | 75 | 76 | 0 | +1 |
| E0019 | Lindsay Finnigan | 79 | 75 | 75 | -4 | 0 |
| E0021 | Serban Acosti | 85 | 85 | 85 | 0 | 0 |
| E0024 | Griffin Dow | 68 | 71 | 70 | +2 | -1 |
| E0026 | Andréa Neuviale | 65 | 72 | 75 | +10 | +3 |
| E0046 | Katherine Reid | 64 | 71 | 70 | +6 | -1 |
| E0062 | Mark Bakhtavar | 63 | 72 | 72 | +9 | 0 |
| P0001 | John Bryson | 87 | 81 | 80 | -7 | -1 |
| P0002 | John Markulin | 85 | 78 | 78 | -7 | 0 |
| P0006 | Jason Stuart | 68 | 66 | 66 | -2 | 0 |
| P0008 | Kevin Wurmlinger | 61 | 66 | 66 | +5 | 0 |
| P0009 | Szymon Szarkiewicz | 73 | 73 | 74 | +1 | +1 |
| P0013 | James DesRoches | 81 | 78 | 77 | -4 | -1 |
| P0014 | Rory Beirne | 74 | 74 | 74 | 0 | 0 |

Later files: P7 and C3 hold no staff rows. APP (the later live read) holds the same score as A3 after for 20 of 20, so no later file changes a staff score.
GB lists people by name only (20 rows); joined to codes through EM.tsv, 20 of 20 found. GB says ids P0011 fold into E0062 and P0015 into C0062.
S0's staff line (12 codes, "after" at cfd89923) equals A3 before for 12 of 12. ST 23:04 notes "staff score 1493 vs 1494" as NOT DONE; no file read here says what it is.

## 4. Headline figures, before and after tonight
| Figure | Before / as found (file) | After (APP unless named) |
|---|---|---|
| Net Income tile | 414,955 T12, leaves out dividend 386,592 (R3-P Q6); text said it includes principal compensation (R2-A A1) | "Net Income as shown" 414,955; "Net Income 12 months" 414,955.31; "dividend left out" 386,591.76 |
| Net Income, other screens | Billed P&L Jan-Nov CAD 856,742; GL P&L same range 1,232,127 with 375,194 dividends (R3-P Q6) | Billed P&L CAD card 856,742.14; GL P&L CAD card 946,547.70; GL All orgs card 414,955.31 (the cards' date range not read) |
| Team-Days Remaining | 132 on a fixed 35 headcount (R2-A A6); then 248 / 248.05, netted (R3-A C5, R3-P Q4) | 481.67 (All active); 103.11 (Hot list) |
| Hours left | 75,863 on 199 jobs (R2-A A11); 75,863 (R3-P Q4) | 75,862.72 (All active); 16,240.04 (Hot list) |
| Hours over | 41,121 on 252 jobs (R2-A A11); 36,795 (R3-A C5, R3-P Q4) | 36,794.57 (All active); 3,847.84 (Hot list) |
| Hours Remaining (netted) | 34,742 (R2-A A11) | 34,742.14 still held in APP (All active); 10,959.20 (Hot list) |
| Active projects | 781 (R2-A A4) | 781 (All active); 60 (Hot list) |
| Split of the 781 | 181 In Pursuit, 128 promotional, 7 overhead, 465 won (R2-A A4) | in pursuit 181, promotional 128, overhead 7, won 465 |
| Cold clients | 372 (R2-A A5) | 750 |
| Repeat clients | 41%, 33% on jobs worth something (R2-A A12); tile "378 repeat (33% of the 0 ...)", base 1,137 (R3-P Q1) | Repeat clients % 0.3325; Clients 1,137 |
| PM Capacity hours, hot list | Eng 6,620, Draft 4,339 (R2-B B2, R3-B K3) | Eng remaining 9,541.71, over 2,210.24; Draft remaining 7,017.97, over 1,957.24 |
| PM Capacity hours, all active | Eng 20,276, Draft 14,467 (R3-P Q4) | Eng remaining 45,139.67, over 21,925.59; Draft remaining 33,453.08, over 17,599.02 |
| % Hours Spent | 80%; 77.3% on budgeted jobs (R3-P Q5) | 0.7734 (All active); 0.6653 (Hot list) |
| Typical project rate | 192.67 (ST 23:04; RATES line 212) | 187.27 (ST 23:04; RATES line 212, sample 609 to 439). APP itself holds 192.67, sample 609: see note 1 |
| Budget Accuracy | no before figure found in the part 4 files (C3 gives 0.4006 before) | 0.4359; Typical error 0.5683 (C3 gives the same two after) |
| Over-budget count | 87 Executive and PM Capacity, 95 Overview (R3-P Q7) | Projects Over Budget 87; Over eng budget 87; Over draft budget 80 |
| Client profit, clients that move | CSV sum of Old -1,371,146.15 | CSV sum of New -2,961,788.25 (CSV is of 21 Dec 20:32; APP has per-client Profit lines but no total: no after figure found) |
| Client profit, all clients | +560,122 (ST 21:10) | -1,030,519 (ST 21:10); no after figure found in APP |
| Gate: metrics | 199: 169 proved, 27 reasons, 2 being removed, 1 differs (RS, run of 20:32) | 197: 170 proved, 27 reasons, 0 differs, 0 not reached, 0 cannot be proved, 0 being removed (GATE) |
| Gate: cases | no before figure found | 785: 781 matched, 2 differ (both "allowed to differ", Collections installed server), 2 cannot be proved (GATE) |
| Gate: verdict | 23:04 REFUSED at the leftovers head, 151 of 197 proved, 19 differ (ST) | PASSED, exit 0, commit 3e2e89cb6d06b5e6cba4459729194335f5847cfe, ran 00:32 to 00:37 (GATE) |
CSV detail: 762 rows (ST says 762 of 1,477 clients move). Sign changes: 25 rows go between above and below zero; 45 more go between exactly 0 and a negative (70 if zero counts as positive). First row has no Id and no client name (-228,753.73 to -230,467.25).
Five largest moves (Old to New): JWDA Inc. 315,048.74 to 208,358.67; Northland Properties Ltd. 1,069,406.54 to 1,025,807.74; Matthews West c/o Oceanfront Squamish Developments LP 22,270.34 to -12,923.49; Bosa Development California Inc. -14,584.95 to -47,811.26; Amacon Construction Ltd. -282,453.38 to -309,036.02.
RATES summary lines: "Figures that move: 724"; every job Fee per hour 308 of 10,019 rows move; Overview All active Billed/Hours 11 of 781, Fee/Hours 12 of 781; Fee Bands 6 of 7 rows; Construction Type 6 of 9; YoY Trend 3 of 6; PM Summary and DM Summary Fee per hour: no figure moves. Its header says the rule "waits for Ian's yes".
GATE also prints: the proof run itself exit code 1, 13 passed, 1 failed (S7_Collections, "allowed: the paused Collections cases": Original app 2,720,864.87 against Deltek 2,226,564.90; Outstanding app 2,164,636.20 against Deltek 2,166,136.20).
Where files disagree (not smoothed):
1. Typical project rate: ST and RATES say 192.67 to 187.27 (RATES is the proof's own side, "waits for Ian's yes"); APP at 2382ae79 holds 192.666 with sample 609, the before value.
2. Hours over: R2-A 41,121 (at cfd89923) against R3 and APP 36,795. APP's Hours Remaining 34,742.14 is the R2 figure, beside left 75,862.72 and over 36,794.57.
3. P7 effect on three PMs: ST 21:10 and R2-P P7 say Jim 46 to 60, Bryson 79 to 70, Markulin 51 to 65; P7 file says DesRoches 47 to 61, Bryson 79 to 70, Markulin 50 to 64 (P7 is measured after A3).
4. Client profit: ST sums +560,122 to -1,030,519; CSV sums -1,371,146.15 to -2,961,788.25. Both fall by the same 1,590,642 (ST's are whole-number sums), which fits ST covering all 1,477 clients and CSV the 762 that move; no file states that.
5. Metric count: RS 199 metrics, GATE 197 (the 2 WIP metrics RS lists as being removed).
6. Live proof count: ST 22:26 "718 match, 88 differ", corrected in ST 22:33 to 359 and 44 (log prints twice); R3-A still carries 718 and 88.
7. Net Income CAD Jan-Nov without dividend: ST 23:48 gives GL 856,933 and Billed 856,742; R3-P Q6 quotes 856,742 for Billed.

## 5. The 27 metrics on a stated reason (RS; GATE prints the same 27 keys)
| Group | Count | Which |
|---|---:|---|
| Held in KOR's Business Development database, not in Deltek | 16 | 9 Bd_ (Engagement Stage, Win Rate, Pursuit Duration, Opportunity Status, Relevance Score, Relevance Tier, Discipline, Buyer Type, Ingestion Run) and 7 BdDashboard_ (Open Seats, In Bid Window, Radar, Latest RFPs, Forward Pipeline, Open Structural Seats, Competitor Watch) |
| A choice, switch or button, not a figure | 6 | P&L Date Range, Org Filter, Flip Sign, Hide Zeros, Export to Excel, Year Selector |
| Weekly history KOR saves and Deltek does not keep (today's figure is proved) | 2 | Portfolio Trend, Delivery Risk (Critical Count) |
| Shows no figure | 2 | Delivery Trend (no screen shows it), Alert: Backlog Declining (says no backlog history is loaded) |
| A KOR setting, not a Deltek figure | 1 | FX Provisional Badge |
Total 27. RS says nothing here has been accepted: each is for Ian to accept or refuse.
Figures on a screen with no dictionary entry, still not compared with Deltek (RS "Not compared" table of 21 Dec 20:38: 17 rows, less Fee Bands, Construction Type, YoY Trend = 14 rows; whether a later fix added any of these was not checked):
1. Analytics, top cards: low and high fee per hour, number of jobs left out.
2. Analytics, project list and details: Duration, Cost (overhead part), Type, Category, Drafting, Net Fee, Peers Used, the four Peer Medians, the "average" figures beside a job's own.
3. Analytics, PM and DM lists: E%, and the averages and estimate errors in the details panel.
4. Analytics, people: Grade letter, Role, score history, the billable trend by week and by year.
5. Overview: Budget Src, the four budget rates (KOR settings), number of jobs with no hours budget.
6. Overview, project page: Fixed fee, % of fee left, hours on document preparation, general, admin and non-billable, the share of each discipline, team hours and shares, fee and hours by phase, hours by person, month and day.
7. Executive, detail tables: oldest invoice date, invoice age in days, invoice and due dates, AR/Invoiced, the trend lines' low, high and average.
8. Clients: Tenure, Last Activity, Opened, number of repeat clients.
9. Revenue Forecast: the baseline monthly pace.
10. P&L: the lists opened from a line or a month.
11. Partner Financials: DIFF and CHANGE on the year-over-year page.
12. Staff Utilization: the daily calendar, and the weeks opened from one job.
13. Workload Meeting: % of Orig, Next Due, past not completed, Priority, the totals of the prioritised jobs.
14. Inspections: Bookings, Reports, Gap, Days charged by month, and Included, Used and Left by whole job.
RS also says: Compensation and Collections are paused and off the interface; the list was made by eye, so a missed figure is possible.

---

## File: reasons.md

# Metrics that rest on a reason, not on a proof against Deltek

For Ian to accept or refuse, one by one. Nothing here has been accepted. Source: ProofRegistry.cs, branch fin-r9-gate.

The dictionary has 199 metrics. In the live run of 21 December, 20:32: 169 proved, 27 on a reason below, 2 being removed, 1 differs.
The one that differs is the trend arrow of a job on Partner Financials (Trend Direction): it reads flat when the billing goes from nothing
to a credit, or from a credit back to nothing: 6 of 729 jobs in 2025 and 2 of 707 in 2026. The arrows of the partners match.

| Metric | Key | Reason |
|---|---|---|
| Portfolio Trend | PortfolioTrend | KOR saves these counts once a week and Deltek keeps no history of them, so past weeks cannot be rebuilt; today's counts are proved. |
| Delivery Risk (Critical Count) | Exec_DeliveryRiskCriticalCount | KOR saves this count once a week and Deltek keeps no history of it, so past weeks cannot be rebuilt; today's count is proved. |
| Delivery Trend | DeliveryTrend | The dictionary describes it, but no screen shows it. |
| Alert: Backlog Declining | Alert_BacklogDeclining | The alert shows no figure: it says that no history of the backlog is loaded. |
| P&L Date Range | GlPnL_DateRange | It is the choice of dates, not a figure. |
| Org Filter | GlPnL_Org | It is the choice of company, not a figure. |
| Flip Sign | GlPnL_FlipSign | It is a switch for how the signs are shown, not a figure. |
| Hide Zeros | GlPnL_HideZeros | It is a switch that hides empty lines, not a figure. |
| Export to Excel | GlPnL_Export | It is the button that saves the table to Excel, not a figure. |
| Year Selector | BM_YearSelector | It is the choice of year, not a figure. |
| FX Provisional Badge | BM_FxProvisional | It is a badge saying that no final US dollar rate is entered for the year; the rate is a KOR setting, not a Deltek figure. |
| CRM Engagement Stage | Bd_EngagementStage | It is a stage KOR staff enter in the Business Development database; Deltek does not hold it. |
| CRM Win Rate (trailing) | Bd_WinRate | It is worked out from the pursuits in KOR's Business Development database; Deltek does not hold them. |
| Avg Pursuit Duration | Bd_PursuitDuration | It is worked out from the pursuits in KOR's Business Development database; Deltek does not hold them. |
| Opportunity Status | Bd_OpportunityStatus | It is a status in KOR's Business Development database; Deltek does not hold it. |
| Opportunity Relevance Score | Bd_RelevanceScore | It is KOR's own score for an opportunity in the Business Development database; Deltek does not hold it. |
| Opportunity Relevance Tier | Bd_RelevanceTier | It is KOR's own ranking of an opportunity in the Business Development database; Deltek does not hold it. |
| Opportunity Discipline | Bd_OpportunityDiscipline | It is a label KOR gives to an opportunity in the Business Development database; Deltek does not hold it. |
| Buyer Type | Bd_BuyerType | It is a label KOR gives to an opportunity in the Business Development database; Deltek does not hold it. |
| Opportunity Ingestion Run | Bd_IngestionRun | It is the record of KOR's own search for new opportunities; Deltek does not hold it. |
| Funnel — Open Seats | BdDashboard_OpenSeats | It is a count from KOR's Business Development database; Deltek does not hold it. |
| Funnel — In Bid Window | BdDashboard_InBidWindow | It is a count from KOR's Business Development database; Deltek does not hold it. |
| Funnel — Radar | BdDashboard_Radar | It is a count from KOR's Business Development database; Deltek does not hold it. |
| Latest RFPs | BdDashboard_LatestRfps | It is a list from KOR's Business Development database; Deltek does not hold it. |
| Forward Pipeline | BdDashboard_ForwardPipeline | It is a list from KOR's Business Development database; Deltek does not hold it. |
| Open Structural Seats (org list) | BdDashboard_OpenStructuralSeats | It is a list from KOR's Business Development database; Deltek does not hold it. |
| Competitor Watch | BdDashboard_CompetitorWatch | It is a list from KOR's Business Development database; Deltek does not hold it. |

Being removed by another worker, so with neither proof nor reason: WIP (Unbilled Earned) (Exec_WipUnbilled) and WIP (Firmwide) (Exec_WipFirmwide).

## Figures on a screen with no entry in the dictionary

The new check cannot see these: it starts from the dictionary. Found by reading the headers, labels and bound texts of the Financials
and PM Tools windows, and the table columns built in code, by eye; a figure missed here is possible.
"Compared" means the live Deltek proof compares it even without an entry. "Not compared" means nothing proves it.

### Not compared with Deltek

| Screen | Figures |
|---|---|
| Analytics, Fee Bands | every column: Projects, Total Fee, $/Hr, Net$/Hr, Eng%, Draft%, Supp%, AR, Med $/Hr, Accuracy, Sample |
| Analytics, Construction Type | every column: Projects, Total Fee, $/Hr, Net$/Hr, Eng%, Draft%, Supp%, Med $/Hr, Accuracy, Sample |
| Analytics, YoY Trend | every column: Projects, Total Fee, Avg Fee, $/Hr, Fee Active, Net$/Hr, Eng%, Draft%, Supp%, Firm Bill% |
| Analytics, top cards | low and high fee per hour (the typical one is compared), number of jobs left out |
| Analytics, project list and details | Duration, Cost (its parts are compared, except overhead), Type, Category, Drafting, Net Fee, Peers Used, the four Peer Medians, the "average" figures beside a job's own |
| Analytics, PM and DM lists | E%, and the averages and estimate errors in the details panel |
| Analytics, people | Grade letter, Role, score history, the billable trend by week and by year |
| Overview | Budget Src, the four budget rates (KOR settings), number of jobs with no hours budget |
| Overview, project page | Fixed fee, % of fee left, hours on document preparation, general, admin and non-billable, the share of each discipline, team hours and shares, fee and hours by phase, hours by person, month and day |
| Executive, detail tables | oldest invoice date, invoice age in days, invoice and due dates, AR/Invoiced, the trend lines' low, high and average |
| Clients | Tenure, Last Activity, Opened, number of repeat clients (its share is compared) |
| Revenue Forecast | the baseline monthly pace |
| P&L | the lists opened from a line or a month |
| Partner Financials | DIFF and CHANGE on the year-over-year page |
| Staff Utilization | the daily calendar, and the weeks opened from one job |
| Workload Meeting | % of Orig, Next Due, past not completed, Priority, the totals of the prioritised jobs |
| Inspections | Bookings, Reports, Gap, Days charged by month, and Included, Used and Left by whole job (from KOR's inspections database and Deltek) |

### Compared with Deltek, but with no entry of their own

| Screen | Figures |
|---|---|
| Overview | Projects, Fee Billed of each job |
| Executive | cash by account and company, not-yet-posted cash, AR by company, AR by job and by invoice, allowance for doubtful accounts, dividend left out of net income, hours by job, invoiced by job, invoiced since the last period |
| P&L | Other Income (by month) |
| Clients | Total Clients, Repeat %, Lifetime Fee, Lifetime Billed, AR, 90+, At Risk Clients, Cold Clients, Top Client; in the list: Projects, Active, Lifetime Fee, Avg/Project, AR, 90+ |
| Revenue Forecast | the month-by-month list and chart |
| PM Tools | jobs over the drafting budget |
| Workload Meeting | Original Fee, Extra Fee, Timesheet Value, Cost, Billed/Timesheet, Billed/Cost |
| Staff Utilization | Leave |
| Analytics | jobs shown, engineering share, typical fee per hour and its sample, budget accuracy, typical error, firm billable %, supplier costs, unpaid invoices, Margin, Net$/Hr, invoices by month; PM and DM lists: % billed, hours, AR 90+, score; people: score, billable %, projects, hours, fee credited |

### Paused

Compensation and Collections (the case list, the "In Collections" columns and the invoice picker) are paused and off the interface.
No metric in the dictionary belongs to either, so neither needs a reason above.
