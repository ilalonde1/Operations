# Financials round 3, worker fin-r3h: Executive Summary and its shared services

Worker fin-r3h for the Operations lead, board row 10464. Brief:
`C:\VIsual Studio Projects\Framework\lanes\2026-12-21\BRIEF-FIN-R3-H-EXECUTIVE.md`; common rules `_fin-r3-common.txt`.
Worktree `C:\VIsual Studio Projects\Operations-fin-r3h`, branch fin-r3h, started at 2e865a55 (21 Dec 14:43, date read).

Tests: `ExecutiveSecondReviewTests` (new, 14 cases). Run at 14:50 with the old behaviour in place: 12 failed, 2 passed (the
two E6 control rows). Minutes were not timed per item; the whole job ran 14:43 to the DONE time. Run at 14:56 with the fixes: 14 passed. "Failed before" below refers to that 14:50 run. Where the test
needed a seam (AR filter, cache rule, banner lines, tile tooltip), the seam first held the old rule and failed.

## Ledger

| item | verdict | read at (2e865a55) | fix | test (failed before) | searched |
|---|---|---|---|---|---|
| 1a. E9 Billings detail "Total billed", top 5 and sort on posted money only | FIXED | MetricDetailVm.cs:166-167, :536; rows and tile already include unposted (ExecutiveSummaryService.cs:626, :632) | all three use the existing `FeeBilledWithUnposted` | yes: "Total billed $50" where the tile is $110 | KpiBillingsRow members |
| 1b. E11 Copy summary leaves out 5 lists | FIXED | MetricDetailVm.cs:694-818 | blocks for invoices, billings, burn, utilization, delivery risk, using the grids' own row texts where they exist. WIP is still not copied: its tile is hidden | yes: "INV-7" not found | RowViewModels/* |
| 1c. E11/5.4 USD bank balance copied and sent to Ask as "$" | FIXED | MetricDetailVm.cs:756, ExecutiveSummaryViewModel.cs:292 | one property `KpiCashAccountRow.CurrencyCode` (OrgFx.IsUsaOrg) used by both; the copied cash history also says "USD" on the USA figure and "CAD-equivalent" on the total | yes: "(USA): $500 USD" not found | "USD" literals in Business, Financials and Shared: 0 hits; CashFinancialsService.ResolveCurrency gives the org code "USA", not "USD" |
| 1d. 5.9 "Portfolio utilization" on a firmwide list | FIXED | MetricDetailVm.cs:213 | "Firmwide utilization" | wording | - |
| 1e. E9 "Portfolio burn" covers the listed projects only | FIXED | MetricDetailVm.cs:192 | "Burn of listed projects" | wording | - |
| 1f. 5.5 "60+" is 61 days and over | FIXED | MetricDetailVm.cs:103 | "Over 60" | wording | - |
| 2. 5.2 every alert opens as "Triggered" | FIXED | ExecutiveSummaryView.xaml.cs:104; an empty value hides its line (MetricDetailVm.cs:336) | empty value | read in code (click handler) | - |
| 3a. E9 burn list "Eng Hrs" / "Eng Budget" hold engineering + drafting | FIXED | MetricDetailWindow.xaml:1031, :1034; ExecutiveSummaryService.cs:1218-1219 | two-line headers "Eng + Draft Hrs", "Eng + Draft Budget" at the old widths (a first try with wider columns squeezed Name to about 20 px; seen in the render and undone) | read in code; rendered to PNG with fixture rows at 15:00 and looked at | - |
| 3b. 5.10 delivery risk "% Used" / "Remaining Hrs" are engineering only | FIXED | MetricDetailWindow.xaml:1239, :1242; ExecutiveSummaryService.cs:775-776 | two-line headers "Eng % Used", "Eng Hrs Remaining" | as 3a | - |
| 4. E6 a project netting to zero is dropped although an age bucket is open | FIXED | ArFinancialsService.cs:260 | `HasNoOpenAmount`: left out only when the total, the four age buckets and the undated amount are all zero | yes: +100 at 91 days, -100 current was dropped | live 21 Dec 14:50: 0 jobs net to zero with an amount over 60 days today, so no figure moves now |
| 5. E12 unposted credits dropped by "> 0" | NO CODE CHANGE (as briefed); COUNT BELOW, lead decides | FinancialsService.cs:711, BacklogService.cs:243 | - | - | see "E12 count" |
| 6a. E2 cancelled or failed Deltek load cached 5 minutes | FIXED | ExecutiveSummaryService.cs:153, :161 | a cancelled load throws; `CanCache` needs the snapshot, the Deltek data and a trend; the view model clears "Loading..." when its newest request is cancelled | yes, both: the cancelled call returned a result; a build with no Deltek data was cacheable | ActiveCaseInvoicesAsync's cancellation rule |
| 6b. R3c an empty trend cached | FIXED | ExecutiveSummaryService.cs:161; caller FinancialsWindow.xaml.cs ShowExecutiveSummary_Click passes the trend collection while it is still empty | same `CanCache` | yes | side effect: with no trend history at all, the tab rebuilds at each opening |
| 6c. E2/5.1 failed GL and firm-health reads not on the banner | FIXED | ExecutiveSummaryDeltekLoader.cs:275-293; both loaders catch their own failures (GlPnlT12moLoader.cs:87-90, FirmHealthService.cs) | `NotLoadedMessages`, one line each, not repeated when the exception is listed; the Net Income tile's reason now names a failed read first | yes: no line. Its call in TryLoadAsync is read in code | - |
| 6d. 5.1 tile and copied Markdown say "Data unavailable" with no reason | FIXED | ExecutiveSummaryView.xaml value line; ExecutiveSummaryViewModel.cs:406 | `KpiCardVm.ValueToolTip`; the copy adds the reason as the trends already do | yes. The XAML binding is read in code | trends' block at :418 |
| 6e. 5.4 Liquidity omits "GL only" | FIXED | ExecutiveSummaryService.cs:315-321 | the Cash caveat moved to one method and used by both tiles | yes | - |
| 7a. E4 non-billable clamped at 0 | FIXED | UtilizationService.cs:256 | clamp removed | yes: 0 where -2 is right | the screen's own subtraction, ExecutiveSummaryService.cs:845 |
| 7b. E4 a corrections-only project shows 0% | FIXED on the screen, in the copy and in Ask's project rows | UtilizationService.cs:257, UtilizationRowVm.cs | the service's percentage is null; the row shows a dash | yes (same test) | NEEDS below for the Morning Brief |
| 8a. E7 the open month counts as closed on its last day | FIXED | RevenueLoader.cs:521; RecentBilledService.cs:111-119 uses "before this month" | `<` in place of `<=` | yes: 202612 on 31 Dec 2026 | no existing test pinned the old rule |
| 8b. :433 name picked without a blank WBS3 | FIXED | RevenueLoader.cs:433 | the blank-WBS3 test every other master read has | read in code | live: 0 PR rows have WBS3 set and WBS2 blank today |
| 9a. Definitions.Executive.cs, 8 texts | FIXED | :75, :115-116, :156, :183, :185, :211, :271, :284-292 | see the diff; also removed "D96, Codex 20 Dec" (2) and "Batch 105" (1) from texts a user reads | wording | GlFlipSign key checked in App.config:218 and AppConfigKeys.cs:12 |
| 9b. FirmHealthTool "employee active" | FIXED | FirmHealthTool.cs:70; FirmHealthService's labor read has no status filter | removed; says every employee's hours count, leavers included | wording | - |
| 10. D18 hourly-only closed jobs are not peers in peer mode | FIXED | FinancialsService.cs:1886; ProjectAnalyticsService.cs:318 tests TotalFee | `pr.Fee > 0` removed from the SQL; the pool is filtered on fee + hourly | read in code (SQL) | live: 4 closed jobs with no fee, hourly billing and 50+ hours join the pool |

## NEEDS (files not mine)

- tools/MorningBrief/MorningFacts.cs:419 (lead): prints 0.0% for a corrections-only project. The row's percentage stays a
  number for it, because making it nullable breaks that file's build.
- Kor.Operations.Mcp/Tools/UtilizationTool.cs:57 (lead): the firm total `Math.Max(0.0, total - billable)` has the same clamp as 7a.

## E12 count (item 5): live, read-only, 21 Dec 2026 14:50

Per (WBS1, Period): LedgerAR invoiced (TransType IN, the five revenue accounts) minus posted PRSummaryMain. The "> 0" filter
drops a negative difference. All jobs, differences over half a cent, in each job's own currency.

| period in PRSummaryMain? | currency | job status | jobs | job-periods dropped | dollars dropped |
|---|---|---|---|---|---|
| no row (truly unposted) | any | any | 0 | 0 | 0 |
| has a row | CAD | active | 19 | 35 | -18,806.96 |
| has a row | CAD | not active | 272 | 627 | -125,476.63 |
| has a row | USD | active | 0 | 0 | 0 |
| has a row | USD | not active | 1 | 1 | -18.00 |

- The proposed fix (keep a credit when the period has no posted row) changes nothing today: no such row exists.
- What is dropped is 663 job-periods where the posted figure is above the invoiced one, 50 distinct period keys from 0 and
  201802 to 202606. The latest three: 202606 -3,800; 202601 -275; 202511 -3,300 (all CAD).
- Counting those would lower Billed and raise Backlog, and is a different rule from the one in the ledger.
- PRSummaryMain already holds rows for 202612 (164) and 202611 (327).

Gates on ac2f2ccf, 21 Dec 15:05 (date read): App fast filter 770 of 770, Mcp Speed!=Slow 129 of 129. No known-list entry was
involved. No existing test's text had to change. One guard refusal: a stray empty `python -` line in a read-only search ("no
inline Python: python -c, python - or a heredoc is a new program"); the search was run again without it.

DONE 21 Dec 2026 15:05: 23 of 23 items (10 of 10 groups) with a verdict; 22 fixed, 1 counted with no code change (E12, the lead decides); commits 5aefa2c0..ac2f2ccf and this ledger commit, not pushed; App 770 of 770, Mcp 129 of 129.
