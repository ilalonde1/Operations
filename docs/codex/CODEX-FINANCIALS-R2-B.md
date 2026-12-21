# Financials round 2, worker fin-r2b: P&L leftovers

Worker fin-r2b for the Operations lead, board row 10464. Brief:
`C:\VIsual Studio Projects\Framework\lanes\2026-12-21\BRIEF-FIN-R2-B-PNL.md`; common rules `_fin-r2-common.txt`.
Worktree `C:\VIsual Studio Projects\Operations-fin-r2b`, branch fin-r2b, started at dceaf7f2 (21 Dec 12:03, date read).

## Ledger

| item | verdict | read at | fix | test (failed before: yes/no, the line) | searched | minutes |
|---|---|---|---|---|---|---|
| 1. C1-N1 all-orgs GL month drill | FIXED | GlProfitLossService.cs:809 (`whereOrg` empty with no org), 832-848 (four ledgers, no org test); line from GLSummary (LoadAmountsByGroupAndPeriod 687-759) | With no org chosen the drill reads `l.Org IS NOT NULL` (GlProfitLossService.LoadLineItemTransactionsAsync, the existing whereOrg); the N1 known-failure filter is deleted from DrillSumsToParentLiveTests, so any org choice fails on any mismatch | yes: live `LiveGlPnl_EveryLineEqualsItsMonthDrill` 12:07 `9 of 37 GL P&L lines do not equal their month drill (D81 class)` (e.g. `Salaries & Benefits (group 41): line 154,749.95, drill 309,499.90`); after the fix 12:09 `37 lines drilled, 0 do not add up`, DrillSumsToParentLiveTests 3 of 3 passed (Billed 141 lines, 0 do not add up) | The extra rows' Org, read-only Deltek (System.Data.Odbc over DSN Deltek, SELECT only): 202611 LedgerAP group 41 = Org NULL 38 rows 154,749.95 + CAD 38 rows 154,749.95; GLSummary group 41 = CAD only, 154,749.95. Org NULL rows: LedgerAP only (AR/EX/Misc 0, blank Org 0 in all four), TransType PP, 172 rows in 202611, 18,413 rows 201901-202612; GLSummary carries only CAD/USA/BCC in every period. Helper search: the existing `whereOrg` in the same method extended, no new helper | 7 |
| 2. "GL is posted through 2022-06" on a one-month read of 202611 | NOT A FAULT | GlProfitLossService.cs:117-129: LoadMaxGlPeriodSync (536-549) and HasAnyGlSummaryInRange (506-534) both take the build's own org filter; the presenter / MCP use `result.MaxPostedPeriod` of the same build (grep `MaxPostedPeriod` over App, Business, Mcp, non-test: 0 places apply one org's max to another) | none in code; the live test's comment, which read it as "the posted GL lags", now says it is BCC's own month | read in code + read-only Deltek, 21 Dec 12:05: GLSummary MAX(Period) CAD 202612, USA 202612, BCC 202206; GLSummary 202611 has CAD 125 and USA 19 rows. So with no org, CAD or USA the 202611 read finds rows and is not refused; only org BCC is refused, with BCC's own last month 2022-06, which is true. Live 12:09 matches: `BCC: service's last posted period 202206; latest month with GL lines 202204`, the other three 202612 | `grep MaxPostedPeriod`, the two GL SQL readers above | 4 |

| 3. PeriodColumnHeader copied in BilledFinancialsService and GlProfitLossService (C2 NEW INSTANCE 6, second half) | FIXED | BilledFinancialsService.cs:806-814 and GlProfitLossService.cs:551-559, identical output (MMM-yy (yyyymm), the raw period when the month is not 1-12) | GlProfitLossService.PeriodColumnHeader is the one copy (private to internal, the class already hosts the shared ExecutiveWindow rule the Billed presenter calls, D77); BilledFinancialsService calls it and its copy is deleted; the C2 Classified entry `PeriodColumnHeader` removed | yes: with the entry removed and both copies present, 12:18 `EveryMethodDeclaredInTwoMetricTypes_CallsOneSharedRule_OrSaysWhyItDiffers` failed `PeriodColumnHeader declared in BilledFinancialsService, GlProfitLossService: not classified`; after the fix 12:20 `(ClassChecks or Pnl or GlProfit or Billed)&Speed!=Slow` 85 of 85 passed | `grep "MMM-yy"` over Business, App, Mcp (non-test): the 2 copies only; `grep "static string \w*(Period|Month)\w*(int"`: the 2 copies, GlProfitLossService.PeriodChartLabel (a two-line chart label, different) and PartnerFinancialsViewModel.FormatPeriodLabel ("MMM yy", no period: a different label) | 6 |
| 4. Billed / GL P&L presenters, parallel copies (SIZE ONLY) | DECISION FOR IAN | BilledFinancialsPresenter.cs (1,081 lines), GlProfitLossPresenter.cs (1,123 lines), the 11 methods below, read 21 Dec 12:13 | none (no edit to either presenter, as briefed) | not applicable: no change | `grep` of the test project for either presenter / view model: 4 files (DrillSumsToParentTests, OneRowPerKeyLiveTests, FinancialAsOfLabelTests, PnlAuditW4Tests); `grep RenderTargetBitmap` in test files under a fin/pnl path: 0 files, so no test renders either P&L chart or grid today | 12 |
| 5. Review 5889 minor: DrillSumsToParentTests.cs namespace | FIXED | DrillSumsToParentTests.cs:17 `namespace Kor.Operations.Tests.Financials.ClassChecks;`, while OneDefinitionPerMetricTests and OneRowPerKeyQueryRegistryTests in the same folder use `Kor.Operations.App.Tests.Financials.ClassChecks` (FailedReadClassTests also carries the old one: NEEDS its owner, not in my brief) | namespace changed to `Kor.Operations.App.Tests.Financials.ClassChecks`; no other edit was needed to compile | no (a namespace is not behaviour; nothing can fail before). After: the App fast filter 12:27 707 of 707 passed, the build compiling the file in the new namespace | `grep -rn "DrillSumsToParentTests\|DrillSumsToParentLiveTests"` outside the file: 0 references, so no caller to update | 3 |

### Item 4, the size (method extracted by brace matching from its declaration; `diff -w` lines differing, 21 Dec 12:13)

| method | Billed lines | GL lines | diff -w | what differs |
|---|---|---|---|---|
| AppendTrendBlock | 33 | 33 | 0 | nothing |
| RenderLabelGrid | 19 | 19 | 6 | a variable name; Billed's FrozenBrush vs GL's unfrozen brush |
| MakeLineItemColumn | 19 | 21 | 6 | GL header has an info tooltip (key GlPnL_LineItem); Billed a plain string |
| BuildSparklinePoints | 29 | 32 | 11 | names only (pad 2.0 both) |
| MakeNumericTemplateColumn | 15 | 20 | 11 | layout only (locals vs inline) |
| BuildExportSnapshot | 30 | 36 | 22 | input shape (DataTable + headers vs BuildResult); Convert.ToString with / without InvariantCulture |
| ExportToExcel | 97 | 99 | 24 | sheet title "Billed" / "GL"; GL writes a Table cell before Org |
| BindGrid | 35 | 43 | 32 | Billed builds its DataTable, GL is given one; GL headers carry info tooltips (GlPnL_* keys) |
| RenderBarsBehindLine | 43 | 55 | 34 | GL bars at Opacity 0.55, Billed at 1.0 (a visible drift between the two screens) |
| RenderRevExpTrend | 46 | 67 | 35 | layout only (pad 2.0, the same colours and opacities) |
| ApplySummary | 37 | 46 | 65 | different results by design: Billed's reconciliation banner and billed-through label (D84) vs GL's posting-lag banner; expense card Billed `expenses`, GL `-(Total Expenses)` (D82, the sign conventions differ); GL returns early with no period columns. Was 52 lines in the C2 ledger; 65 at fin-audit-fixes after D76 |
| total | 403 | 471 | 246 | |

What one shared part would hold: not a base class (the two presenters own different results, services and view models) but
one internal static class beside them, e.g. `PnlPresenterParts`, holding the 9 methods whose differences are layout, names or
one parameter: AppendTrendBlock, RenderLabelGrid, BuildSparklinePoints, RenderBarsBehindLine (opacity a parameter, or one
value decided), RenderRevExpTrend, MakeNumericTemplateColumn, MakeLineItemColumn (header object a parameter),
BuildExportSnapshot (DataTable + headers), ExportToExcel (title and the extra header cells as parameters), plus the
FrozenBrush / SignToBrush helpers they use. BindGrid's column list would take a header factory; ApplySummary stays in each
presenter (different results), only its row-sum moves.
Lines: the 9 methods are Billed 331 + GL 382 lines today; one copy goes (about 330 lines removed) and the other, about 380
lines with its new parameters, moves into the new class; an estimate from the counts above, not measured on a built change.
Risk: both P&L screens (grid columns, the three trend charts, the Excel export, the summary cards); one visible choice to
make first, the net-trend bar opacity (0.55 GL, 1.0 Billed), and the GL info tooltips the Billed headers lack. No figure
changes: none of the 9 computes a P&L number (ApplySummary, which does, stays).
Tests that would prove nothing changed (none exists today, see searched): a differential render test per screen, run on
the old and the new presenter from one fixed result: every Canvas child (type, Left, Top, Width, Height, Fill colour,
Opacity) of the three trend canvases, every grid column (header text, tooltip key, binding path, StringFormat, width),
the label grids' texts; the Excel export of one fixed snapshot compared cell by cell; plus PnlAuditW4Tests (D77/D82/D83/D84/D76)
and FinancialAsOfLabelTests, which hold the summary cards and labels. Same-class fault those would not catch: a drift in
WPF layout that changes no property listed (e.g. a style resource).
DECISION FOR IAN: (a) merge the 9 shared methods into one static class now, the net-trend bars at one opacity (pick 0.55 or
1.0), with the differential render test written first; (b) leave both presenters as they are and keep them on the C2 known
list (row 10464).

## Found while doing item 1 (not fixed: not my file section)

NEEDS Kor.Operations.Business/BilledFinancialsService.cs (lead): the Billed P&L expense read (BilledFinancialsService.cs:306-319,
`AND (? IS NULL OR LTRIM(RTRIM(Org)) = ?)`) and its drill (:541) take the same LedgerAP Org-NULL 'PP' rows when no org is
chosen. 202611 LedgerAP TransType PP, Org NULL, by first account digit: 7xxx 128 rows 206,481.56; 5xxx 20 rows 3,256.39;
8xxx 10 rows 392.37 (plus 1xxx/2xxx/3xxx). The Billed live check passes (line and drill read the same rows), so it cannot
see this: the all-orgs Billed figure is not CAD + USA + BCC. Whether those rows are real expense is a business question
(GLSummary, the books, never posts them). Not measured: the Billed all-orgs vs per-org totals through the service.
DECISION FOR IAN: (a) Billed P&L "all orgs" excludes Org-NULL ledger rows, as the GL P&L now does; (b) it keeps them and
the screen says "all orgs includes unassigned payroll rows".

DONE 21 Dec 2026 12:32: 5 of 5 items with a verdict; 3 fixed (1 C1-N1, 3 PeriodColumnHeader, 5 namespace), 1 NOT A FAULT (2), 1 DECISION FOR IAN (4, presenters); plus 1 NEEDS BilledFinancialsService.cs with DECISION FOR IAN (Billed all-orgs reads the same Org-NULL PP rows); commits 2fdc530c..(this ledger commit), not pushed; App 707 of 707, Mcp 125 of 125; live DrillSumsToParentLiveTests 3 of 3 (GL 37 lines, 0 do not add up).
