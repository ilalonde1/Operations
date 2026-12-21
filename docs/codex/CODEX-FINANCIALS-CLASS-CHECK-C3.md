# Financials class check C3 - a failed read reaches the screen as "unavailable", never a zero or an all-clear

Worker fin-c3, board row 10469 (parent 10464). Brief: Framework/lanes/2026-12-21/BRIEF-FIN-CLASS-C3-FAILED-READ.md.
Worktrees: new Operations-fin-c3 (branch fin-class-c3, from ac2c6e1e), old Operations-fin-c3-old (8961314d, never committed).

The check: `Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/ClassChecks/FailedReadClassTests.cs`, two classes, flags
reached only by reflection, so the same file compiles and runs on the audited code. Filter: `FullyQualifiedName~ClassChecks.FailedRead`.

## Progress (one line per step, times read off `date`)

- 10:46-10:51 read brief, common rules, RESPONSE rows of the class (D02 D12 D16 D36 D42 D46 D55 D56 D60 D62 D70 D91 D93 D102),
  the five ledgers, the existing tests (FailedReadIsUnavailableTests, ExecutiveAuditW4Tests, SyntheticDeltekData,
  ExecutiveSummaryTestSupport), ExecutiveSummaryDeltekLoader, RevenueLoader, GlPnlT12moLoader, the 9 Business *Service
  files at the top level and the 7 under Analytics, FinancialsService, DeltekSchemaValidator. 0 of 2 parts written; ~60 min to done.
- 10:51-10:54 wrote both parts. 2 of 2 parts written; ~30 min to done.
- 10:54 first run on new: 11 of 15 pass. Faults: GlPnlDataLoaded had no visible member because SyntheticDeltekData.Default
  leaves GlPnlDataLoaded false (baseline fixed: every flag true); BilledFinancialsService.LoadLedgerTransactionsAsync
  returned early on the "" account the argument filler gave (filler fixed: strings are "P001"); a whole-read flag flagged
  a trend whose figure is not fed by the read (rule fixed: the digit test applies only where the figure itself changed);
  4 real faults remain (NEW INSTANCES below).
- 10:58 new: 15 of 15 pass with the 4 new instances listed. 10:59 old: 10 of 15 fail (RED below). 11:01 old worktree clean
  (`git status --short` 0 lines). 11:01 `FullyQualifiedName~Financials&Speed!=Slow` on new: 381 of 381 pass.

## What it covers

Part 1, `FailedReadExecutiveSummaryClassTests` (Executive Summary). For EVERY bool *Loaded flag on ExecutiveSummaryDeltekData
(11 of 11: ArLoaded, CashLoaded, RevenueLoaded, RevenuePayerRowsLoaded, RealtimeOverlayLoaded, UtilizationLoaded,
UtilizationRowsLoaded, CashOverlayLoaded, WipDataLoaded, FirmHealthDataLoaded, GlPnlDataLoaded; the set on the type is
asserted equal to the guard table, so a new flag fails), one at a time: baseline (every flag true, every guarded field a
real value - asserted), real zero (the fields a failure of that read leaves at zero, flag still true), failed read (same,
flag false). The KPIs, trends and alerts of ExecutiveSummaryService.Build whose output changes between baseline and real
zero are the members fed by the flag - found by running the code, not listed. Each, on the failed read, must still be
there, differ from the real zero, carry fail / unavailable / could not / not loaded in its visible text, and (for a flag
guarding a whole read, where the figure itself is fed) show no digit in its value. Also asserted: every non-flag field of
the data is behind a flag or on the stated unguarded list (2 FX rates, the 2 message lists). Members fed, from the runs:
ArLoaded 8, RevenuePayerRowsLoaded 3; WipDataLoaded 0 by design (tile hidden by HideUnbilledEarned; the check asserts 0
and fails if the tile comes back, so it is then checked).

Part 2, `FailedReadLoaderProbeTests` (loaders and services). Reflection walk: in the App assembly every class under
Kor.Operations.Financials (Loaders included), in the Business assembly every class under Kor.Operations, that has a
constructor taking DeltekOdbcOptions (then each public non-void instance method) or a public / internal static method
taking an OdbcConnection or VpOdbcDsnFactory (then those). 45 of 45 members on new (43 on old). Each is called on a failed
read: `new OdbcConnection()` never opened, or options / factory naming a DSN that does not exist - no database reached.
Pass = throws the ODBC / closed-connection failure, or returns a value whose *Loaded flags are all false (except
RevenueLoadResult.RealtimeLoaded, not attempted when the series failed), or meets its stated other signal
(DeltekSchemaValidator.ValidateAsync: one "(schema check could not run" entry). The fault set must equal the stated known
list exactly (empty on new).

Screens: covered - Executive Summary (tiles, trends, alerts as ExecutiveSummaryService builds them). Through part 2 only
(the service the screen calls fails visibly; the screen's own handling NOT checked): Financials Overview / Clients /
Forecast (FinancialsService.GetSnapshotAsync, GetMaxPostedPeriodAsync, GetDeadlinesAsync, GetRecentDraftersAsync),
Analytics (Employee/Firm/ProjectAnalyticsService), Staff Utilization (EmployeeAnalyticsService weekly), Partner
(BilledFinancialsService.LoadPartnerBilledRevenueByPeriod*), P&L (GlProfitLossService, BilledFinancialsService.BuildAsync /
LoadLedgerTransactionsAsync). NOT covered: any view model, window or XAML of those screens (D02, D36, D42, D102 live there);
MetricDetailWindow; CollectionsClient / CollectionsRepository (D46, HTTP and the Mcp project); WatchlistSyncClient.

## What it does NOT compare, and same-class faults it would miss

- A PARTIAL failure inside a service (one read fails, the rest succeed): a never-opened connection fails every read, so
  CashFinancialsService's overlay catch (D60) and BacklogService's later parts are not reached by part 2 (the Executive
  Summary side of D60 is in part 1).
- What a caller does with a thrown failure or a false flag outside the Executive Summary.
- Would miss: a tile fed by a field put in the wrong guard row; a tile whose output does not change when its data goes to
  zero in the synthetic baseline; a failure text that contains "unavailable" for another reason; a service that catches a
  failure and returns a correct false flag beside a stale non-zero figure from a cache; a catch that fires only on a timeout
  or a bad row; an argument filled by type that makes a member return before reading (it is reported, as
  LoadLedgerTransactionsAsync was, not passed - unless it carries a false flag).

## RED on old (8961314d), the same file copied in, then deleted

`Failed: 10, Passed: 5, Total: 15`. Lines kept:

    D55: ExecutiveSummaryDeltekData has no ArLoaded flag, so a failed AR read arrives as zeros that no tile can tell from a real zero.
    D55: ExecutiveSummaryDeltekData has no CashLoaded flag, so a failed cash read arrives as zeros that no tile can tell from a real zero.
    D56: ExecutiveSummaryDeltekData has no RevenueLoaded flag, ... (also RevenuePayerRowsLoaded, RealtimeOverlayLoaded, UtilizationLoaded, UtilizationRowsLoaded)
    D60: ExecutiveSummaryDeltekData has no CashOverlayLoaded flag, so a failed cash sub-ledger overlay read arrives as zeros ...
    38 of 43 reading members fail visibly; 5 do not (0 known).
      D56: BacklogService.Load(OdbcConnection,Double,CancellationToken): returned BacklogResult with DataLoaded = true after every read failed
      D91: DeltekSchemaValidator.ValidateAsync(OdbcConnection,String,CancellationToken): D91: returned String[] of 0; must: a failed schema check returns one entry starting "(schema check could not run" (unknown), never an empty list (clean)
      D56: RevenueLoader.Load(OdbcConnection,List<String>,Double,CancellationToken): returned RevenueLoadResult with no *Loaded flag, so the failure looks like a successful RevenueLoadResult
      D56: UtilizationService.Load(OdbcConnection,List<String>,CancellationToken): returned UtilizationResult with no *Loaded flag, so the failure looks like a successful UtilizationResult
      D70: WipFinancialsService.Load(OdbcConnection,List<String>,Double,CancellationToken): returned WipFinancialsResult with DataLoaded = true after every read failed

The 10th old failure, EveryGuardedField_ExistsOnTheData, is NOT a class finding: fields the fixes added (e.g.
CashOverlayCadEquivalent, FirmHealthFromPeriod) are absent on old. No old-code adapter was needed; the file is identical.

## GREEN on new (ac2c6e1e + this check)

`Passed! - Failed: 0, Passed: 15, Skipped: 0, Total: 15` (10:58). `FullyQualifiedName~Financials&Speed!=Slow`: 381 of 381 (11:01).

## NEW INSTANCES (4) - not fixed (no production edits); listed in `FailedReadExecutiveSummaryClassTests.KnownNewInstances`, for the lead on row 10464

All in Kor.Operations.App/Financials/ExecutiveSummaryService.cs (line numbers at ac2c6e1e), all read in code after the check found them:

- C3-N1 `ArLoaded | Trend 'Billings (Invoiced) (latest 1 / 3 periods)'` (~944-967): exposureText divides
  deltek.ArScopedOutstanding by Billed90 and the top-risk line reads ArPayerRows with no ArLoaded check, so a failed AR
  read shows "Collection exposure: AR / last-3-period billing 0.0%  •  Top collection risk: Client A (0.0%, AR $0)".
  Assert: "a failed read looks exactly like a real zero".
- C3-N2 `ArLoaded | Trend 'Revenue (Earned) (latest 1 / 3 periods)'` (PayerRowsByProject ~857-880): the trend's
  per-project rows carry ArOutstandingAmount 0 from ArPayerRows after a failed AR read, nothing says so.
- C3-N3 `ArLoaded | Trend 'AR Outstanding (Recent Months)'` (~974-1018): "Top AR projects (today)" and the drill rows
  (from ArPayerRows) vanish with no note when the AR read failed.
- C3-N4 `RevenuePayerRowsLoaded | Trend 'AR Outstanding (Recent Months)'` (~981-1003): its rows show RevenueAmount /
  BilledAmount 0 when the payer breakdown read failed; the Revenue and Billings trends say "could not be read", this one does not.

Part 2 found 0 new instances on new (45 of 45 members fail visibly).

## Searches made before any new type or helper

- Test project, `*.cs`: `<Clone>$`, `EndsWith("Loaded"`, `OdbcConnection()`, `NoSuchDsn`, `KorClassCheck` - no hits (no prior
  reflection record-cloner, flag finder or failed-connection probe). `GetProperties(` under Financials tests - no hits.
- Existing helpers reused, not copied: SyntheticDeltekData.Default (same signature on old and new), ExecutiveSummaryTestSupport.Build.
- FailedReadIsUnavailableTests.cs and SyntheticDeltekData.cs (mine to extend) were NOT edited: the check must compile on the
  old code, where a new member on SyntheticDeltekData would not exist (the brief forbids copying the new one in). The rich
  baseline is built by reflection inside the check from Default(), not a second helper. FailedReadIsUnavailableTests' 6
  hand-listed D55 cases are a subset of part 1 (ArLoaded / CashLoaded); kept as they are.
- `SyncOverAsyncTests` / `SilentBroadCatchTests` scan source: `UnusedPrivateMethodTests.IsAppCsPath` excludes
  `Kor.Transmittals.App.Tests`, so the check's `task.Wait` and catch are out of their scope.

DONE 2026-12-21 11:02 (date read): FailedReadClassTests (Financials/ClassChecks) - a failed read reaches the screen as "unavailable", never a zero or an all-clear; members 11 of 11 ExecutiveSummaryDeltekData *Loaded flags (Executive Summary tiles/trends/alerts found by running the code) and 45 of 45 Deltek-reading loader/service members; red on old 8961314d: 10 of 15 fail, D55 (no ArLoaded/CashLoaded), D56 (BacklogService DataLoaded true after every read failed; RevenueLoader/UtilizationService results with no flag; no Revenue/Utilization flags), D60 (no CashOverlayLoaded), D70 (WipFinancialsService DataLoaded true), D91 (schema check empty = clean); green on new 15 of 15, Financials&Speed!=Slow 381 of 381; new instances 4 (C3-N1..N4, ExecutiveSummaryService AR/payer trends, for row 10464); commits 30958271 + this ledger commit.
