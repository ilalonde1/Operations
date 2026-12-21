# Financials round 2, worker fin-r2g: Billed payroll rows and five small leftovers

Worker fin-r2g for the Operations lead, board row 10464. Brief:
`C:\VIsual Studio Projects\Framework\lanes\2026-12-21\BRIEF-FIN-R2-G-SMALL-LEFTOVERS.md`; common rules `_fin-r2-common.txt`.
Worktree `C:\VIsual Studio Projects\Operations-fin-r2g`, branch fin-r2g, started at 0ae462b8 (21 Dec 13:05, date read).

## Ledger

| item | verdict | read at | fix | test (failed before: yes/no, the line) | searched | minutes |
|---|---|---|---|---|---|---|
| 1. Billed P&L all orgs leaves out the Org-NULL 'PP' rows (Ian #157864) | FIXED | 0ae462b8 BilledFinancialsService.cs: LoadRevenue :265, LoadLedgerRanges :318, LoadReconciliation :367 `(? IS NULL OR LTRIM(RTRIM(Org)) = ?)`; LoadMaxBilledPeriod :722 and LoadMaxPostedPeriod :764 `(? IS NULL OR Org = ?)`; drill LoadLedgerTransactionsAsync :541 no org test with no org | one private rule `OrgPredicateSql(column)` = `((? IS NULL AND col IS NOT NULL) OR LTRIM(RTRIM(col)) = ?)`, bound by the existing AddNullableOrgParameters, used by all 5 reads and the drill (the drill now binds its org the same way) | yes: new live `DrillSumsToParentLiveTests.LiveBilledPnl_AllOrgsIsTheSumOfTheThreeOrgs` (12 closed months, every line, all orgs vs CAD + USA x 1.36 + BCC), 13:10 on HEAD's service `61 of 119 ... all orgs is not CAD + USA + BCC`; after 13:10 `119 lines compared, 0`, and DrillSumsToParentLiveTests 4 of 4 passed (Billed drill 141 lines 0 off; GL 37 lines 0 off; D84). Fast `(Billed or ClassChecks)&Speed!=Slow` 81 of 81 | rule: GlProfitLossService.LoadLineItemTransactionsAsync `l.Org IS NOT NULL` (fin-r2b item 1), one helper here since all 6 reads already share AddNullableOrgParameters; `grep "? IS NULL"` in the file: 5 reads (all changed). Live, read-only (System.Data.Odbc, DSN Deltek, SELECT), 202512-202611 rows by ledger/Org/TransType: Org values CAD, USA, NULL only (no BCC, no blank); NULL only in LedgerAP TransType PP, 2,274 rows, 3,559,470.34 | 9 |

### Item 1, measured (live, last 12 closed months 202512-202611, all orgs, through BilledFinancialsService.BuildAsync)

| line | before (HEAD 0ae462b8) | after | CAD + USA x 1.36 + BCC |
|---|---|---|---|
| Total Expenses | 7,270,174.27 | 4,528,775.99 | 4,528,775.99 |
| 7975.00 Payroll Salary Expense | 2,673,237.05 | 1,337,956.43 (equal to the three orgs: 0 lines differ) | 1,337,956.43 |
| Total Other Income | 1,336.34 | 1,352.90 | 1,352.90 |
| Net Income | -2,366,499.35 | 374,915.49 | 374,915.49 |

Revenue: no Revenue line differed before (LedgerAR has no Org-NULL rows in the 12 months). Before, 61 of 119 lines
differed, among them 7520.00 Rent 892,133.20 vs 439,486.19, so the Org-NULL 'PP' rows are not only salaries.
