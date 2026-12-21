# Financials round 2, worker fin-r2b: P&L leftovers

Worker fin-r2b for the Operations lead, board row 10464. Brief:
`C:\VIsual Studio Projects\Framework\lanes\2026-12-21\BRIEF-FIN-R2-B-PNL.md`; common rules `_fin-r2-common.txt`.
Worktree `C:\VIsual Studio Projects\Operations-fin-r2b`, branch fin-r2b, started at dceaf7f2 (21 Dec 12:03, date read).

## Ledger

| item | verdict | read at | fix | test (failed before: yes/no, the line) | searched | minutes |
|---|---|---|---|---|---|---|
| 1. C1-N1 all-orgs GL month drill | FIXED | GlProfitLossService.cs:809 (`whereOrg` empty with no org), 832-848 (four ledgers, no org test); line from GLSummary (LoadAmountsByGroupAndPeriod 687-759) | With no org chosen the drill reads `l.Org IS NOT NULL` (GlProfitLossService.LoadLineItemTransactionsAsync, the existing whereOrg); the N1 known-failure filter is deleted from DrillSumsToParentLiveTests, so any org choice fails on any mismatch | yes: live `LiveGlPnl_EveryLineEqualsItsMonthDrill` 12:07 `9 of 37 GL P&L lines do not equal their month drill (D81 class)` (e.g. `Salaries & Benefits (group 41): line 154,749.95, drill 309,499.90`); after the fix 12:09 `37 lines drilled, 0 do not add up`, DrillSumsToParentLiveTests 3 of 3 passed (Billed 141 lines, 0 do not add up) | The extra rows' Org, read-only Deltek (System.Data.Odbc over DSN Deltek, SELECT only): 202611 LedgerAP group 41 = Org NULL 38 rows 154,749.95 + CAD 38 rows 154,749.95; GLSummary group 41 = CAD only, 154,749.95. Org NULL rows: LedgerAP only (AR/EX/Misc 0, blank Org 0 in all four), TransType PP, 172 rows in 202611, 18,413 rows 201901-202612; GLSummary carries only CAD/USA/BCC in every period. Helper search: the existing `whereOrg` in the same method extended, no new helper | 7 |

## Found while doing item 1 (not fixed: not my file section)

NEEDS Kor.Operations.Business/BilledFinancialsService.cs (lead): the Billed P&L expense read (BilledFinancialsService.cs:306-319,
`AND (? IS NULL OR LTRIM(RTRIM(Org)) = ?)`) and its drill (:541) take the same LedgerAP Org-NULL 'PP' rows when no org is
chosen. 202611 LedgerAP TransType PP, Org NULL, by first account digit: 7xxx 128 rows 206,481.56; 5xxx 20 rows 3,256.39;
8xxx 10 rows 392.37 (plus 1xxx/2xxx/3xxx). The Billed live check passes (line and drill read the same rows), so it cannot
see this: the all-orgs Billed figure is not CAD + USA + BCC. Whether those rows are real expense is a business question
(GLSummary, the books, never posts them). Not measured: the Billed all-orgs vs per-org totals through the service.
DECISION FOR IAN: (a) Billed P&L "all orgs" excludes Org-NULL ledger rows, as the GL P&L now does; (b) it keeps them and
the screen says "all orgs includes unassigned payroll rows".
