# Financials class check C4 - every query returns one row per key it claims

Worker fin-c4, board row 10469 (parent 10464), lead e5a06044. Brief: Framework/lanes/2026-12-21/BRIEF-FIN-CLASS-C4-ONE-ROW-PER-KEY.md.
Worktrees: new Operations-fin-c4 (fin-class-c4 at ac2c6e1e), old Operations-fin-c4-old (8961314d).

## Progress (one line per step, times read off `date`)
- 10:46 start. Read brief, common rules, RESPONSE rows D47 D49 D106 D11 D30 D57 D58 D40 D19 D81 D101 D88 D61, ledgers (main, W1-W4) for the same ids. 0 of 4 key kinds done.
- 10:51 survey done: SQL sites in scope = 29 files (grep `CommandText\s*=|new SqlCommand\(|new OdbcCommand\(` over App/Financials, App/PMTools, Business, Mcp/Collections, Mcp/Alerts). Plan: live per key kind (invoice, WBS1, client, employee, account) through ArFinancialsService.LoadAsync, FinancialsService.GetSnapshotAsync, EmployeeAnalyticsService, GlProfitLossService; offline over AggregateInvoicePhaseRows / KeepOneRowPerProject / RollUpClients; enumeration = source scan of SQL-running methods vs a registry. 0 of 5 key kinds written.
- 11:00 written: OneRowPerKeyQueryRegistryTests (scan + registry + offline D11 RollUpClients) and OneRowPerKeyLiveTests (5 key kinds). Offline run on new: 8 of 8 passed (live tests return early without the variable). Next: live on new.
- 11:04 old worktree: offline run (build) and live run done; copies deleted at 11:07, `git status` of Operations-fin-c4-old: 0 lines.
- 11:07 new worktree: class tests offline 4 of 4, live 5 of 5 (KOR_FINANCIALS_RENDER_LIVE=1), FullyQualifiedName~Financials&Speed!=Slow 370 of 370. 5 of 5 key kinds done.

## The check
Files (new, Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/ClassChecks/):
- `OneRowPerKeyLiveTests.cs` - LIVE, `[Trait("Kind","Live")]`, `[Trait("Speed","Slow")]`, runs only with KOR_FINANCIALS_RENDER_LIVE=1. One test per key kind:
  - PerInvoice: ArFinancialsService.LoadAsync invoice rows unique per (WBS1, invoice, age bucket) and summing to the firmwide AR; the Collections picker's Deltek SQL (CollectionsRepository.BuildOpenArSql, its OPENQUERY text run read-only through the app's Deltek ODBC factory) for 12 clients (those with multi-phase open invoices first): one row per invoice, original amount = LedgerAR IN lines (D47).
  - PerWbs1: ArFinancialsService project rows unique and each = its AR lines (x1 or x the USD rate); Utilization, WIP, Backlog and Historical (ProjectAnalyticsService) project lists unique; FinancialsService snapshot rows unique (D101 class); asserts 0 jobs with a second blank-WBS2 PR / custom-field row (the precondition the 18 latent joins below rely on).
  - PerClient: snapshot client rows unique; each client's AR = the AR of the invoices billed to it (an invoice with no client stays with the job's owner) (D11).
  - PerEmployee: EmployeeAnalyticsService rates unique per ID; hours unique per (ID, job); each ID's hours = its tkDetail lines (same population: TransDate < tomorrow, not rejected) (D30, D19).
  - PerGlLine: GlProfitLossService P&L detail unique per (section, line group), default table as the screen picks it, last 12 months.
  Each prints the multi-row source's duplicate count today (AR phases per invoice 34; EMCompany rows per employee 0; blank-WBS2 PR / custom rows per job 0 / 0; overlapping GL ranges in a group 0; jobs with AR under two clients 4).
- `OneRowPerKeyQueryRegistryTests.cs` - OFFLINE: (1) the ENUMERATION: a source scan of every method that runs SQL (a line setting CommandText or new SqlCommand( / new OdbcCommand() in App/Financials, App/PMTools, Business, Mcp/Collections, Mcp/Alerts, asserted EQUAL both ways to a registry filing each with its key and coverage; (2) the known list of latent master joins (below); (3) D11 offline through FinancialsService.RollUpClients (reflection) over synthetic rows: one job read twice, invoices to two clients, one invoice on two phase rows -> one row per client, fee once, AR to the invoice's client.

COMPARES: key uniqueness of every listed live result; AR per WBS1 / per invoice / per client and hours per employee against a no-join read of the source lines; the set of SQL-running methods against the registry.
DOES NOT COMPARE: fee, billed, cost, WIP or GL amounts against their source (GL sums-to-parent D81 and D61 are fin-c1's); the Collections DB half (D49's active-case lookup, D106's alert exclusion: the Mcp connection string lives only on APP01, so those stay text checks in CollectionsSqlShapeTests); window code-behind queries (D40 StaffUtilization, D88 team); whether a registry entry's key is right.
A SAME-CLASS FAULT IT WOULD NOT CATCH: D88 - the team grouped by NAME: "no key twice" passes when two people share a name, because the key itself is wrong. Also any fan-out through a multi-row table that holds no duplicate in Deltek today (EMCompany: 0 employees with two rows, so D30/D40/D57/D58/D19 cannot go red live).

## Members enumerated
100 of 100 SQL-running methods found by the scan are filed (the test asserts the scan equals the registry): LIVE 14 (2 also offline), NOTREACHED 54 (each with its reason), NOKEY 32 (scalars, probes, writes).
Live key kinds: 5 of 5 (invoice, WBS1, client, employee, GL line).
Not reached (list in the registry): the Mcp DB queries (5 methods), window code-behind (11), per-key dictionaries and per-period lists whose amounts C4 does not reference-check (the rest).

## RED on old (8961314d)
Live, PerClient (D11), 11:04: `6 client rows do not carry the AR of the invoices billed to them (D11: AR summed per WBS1 under one client)`:
  D11 client CL00639: shown 0.00, its own invoices 32,799.39 (jobs 30859-01 30859-02)
  D11 client b7b1d38872d34a6c84f289703d1baa01: shown 51,693.22, its own invoices 18,893.83 (jobs 30859-01 30859-02)
  D11 client 8767471c986b40fc9a4c111f6168edcb: shown 0.00, its own invoices 3,675.00 (jobs 30978-03)
  D11 client 64A208766E254736A53EA6488CEF4638: shown 15,277.50, its own invoices 11,602.50 (jobs 30978-01 30978-03)
  D11 client 254589adbef94fa2b8b55bf46807884a: shown 0.00, its own invoices 1,687.50 (jobs 31137-01)
  D11 client 73b378afe3a94df9a13c7f748936ea71: shown 25,312.50, its own invoices 23,625.00 (jobs 31137-01 31137-03)
(the same 4 jobs W1 measured on 20 Dec). Other old-code failures, NOT claimed as red for this class:
- PerInvoice: "D47: CollectionsRepository.BuildOpenArSql is not on this code" - the old code built the picker SQL inline, so D47 is NOT REACHED on old (old-code adapter: reflection; no other difference between the old and new copies).
- PerEmployee: E0005 16,606.50 h vs 16,591.50, E0062 787.50 vs 757.50 - the old hours query had no upper TransDate bound (future-dated time, the D40/D57 window class), not a repeated line.
- Offline: RollUpClients absent (not reached); the registry scan differs (old method names), as it must.
Passed on old: PerWbs1, PerGlLine (Deltek holds no duplicate master rows or overlapping ranges today).

## GREEN on new (fin-class-c4 at ac2c6e1e + this commit)
Live 5 of 5, offline 4 of 4, FullyQualifiedName~Financials&Speed!=Slow 370 of 370 (11:07).

## NEW INSTANCES
18 latent (no failure today), row 10464: 18 of 28 joins to dbo.PR / dbo.ProjectCustomTabFields in the scanned folders hold WBS2 blank but not WBS3 (the D101 mechanism; the D101 fix covered LoadBaseProjectsSync only): FinancialsService.cs 2 (client portfolio pctf ~1174, peer projects pctf ~1862), RevenueLoader.cs 2 (~291, ~368), CalendarHeatmapPanel.xaml.cs 1 (~82), StaffHoursDetailWindow.xaml.cs 1 (~115), StaffUtilizationWindow.xaml.cs 1 (~287), ProjectAnalyticsService.cs 1 (~88), ArFinancialsService.cs 3 (~139, ~221, ~315), BilledFinancialsService.cs 1 (~202), RecentBilledService.cs 1 (~149), WipFinancialsService.cs 3 (~254, ~325, ~350), CollectionsRepository.cs 1 (~170), ArAgingRule.cs 1 (~101). What breaks: a job with a second blank-WBS2 row repeats every line joined to it. Held as the known list `KnownMasterJoinsWithoutWbs3` (the test asserts the per-file counts), and PerWbs1 fails live the day Deltek holds such a job. No production code touched.
Failing new instances: 0.

## Searches made (before any new type or helper)
- `KOR_FINANCIALS_RENDER_LIVE` (3 files): reused InspectionsWindowRenderTests.BuiltAppServices for the live Deltek factory and options.
- `GetRepoRoot` (reused XamlStaticResourceOrderTests.GetRepoRoot, internal on old and new).
- `ExactlyOnce|OneRowPer|DistinctKey|DuplicateKey` in both test projects: no helper of this kind exists (FinancialsScopeAuditFixesTests D101 and HistoricalEmployeeSummaryLiveTests hold their own asserts, referenced, not copied).
- `LiveReport` exists on new only (D97); not used, so the file compiles on old.
- Existing class tests read: CollectionsSqlShapeTests, ArPhaseBalanceSqlTests (text, Mcp), ArInvoicePhaseGroupingTests, FinancialsScopeAuditFixesTests.D101 - referenced from the registry, none edited (nothing in them to extend without copying).
- The PR / custom-field join scan: `JOIN [^ ]*dbo\.(PR|ProjectCustomTabFields) ` over the 5 scanned folders: 28 joins, 18 without WBS3.

DONE 21 Dec 11:08 (date read): check OneRowPerKey (OneRowPerKeyLiveTests + OneRowPerKeyQueryRegistryTests), 100 of 100 SQL-running methods filed (14 live, 54 not reached with reasons, 32 no key), 5 of 5 key kinds live; red on old: D11 (6 of 154 clients carry another client's AR, jobs 30859-01/02, 30978-01/03, 31137-01/03); green on new 9 of 9 (live 5 of 5, offline 4 of 4; Financials&Speed!=Slow 370 of 370); new instances 18 latent (master joins without WBS3, known list), 0 failing; commits a930f95a..(this ledger commit).
