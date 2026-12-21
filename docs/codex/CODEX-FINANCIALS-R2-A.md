# Financials round 2, worker fin-r2a - Executive Summary failed-read leftovers (board row 10464)

Brief: Framework/lanes/2026-12-21/BRIEF-FIN-R2-A-EXECUTIVE.md; common rules _fin-r2-common.txt. Worktree Operations-fin-r2a,
branch fin-r2a, from dceaf7f2. Started 12:03 (date read).

Before-fix run (12:07, all six tests in place, no production edit): `Failed: 4, Passed: 15, Total: 19` with
FullyQualifiedName~ClassChecks.FailedRead|FullyQualifiedName~UnknownIsNotClean. Lines kept:

    ArLoaded: 3 member(s) of the 8 it feeds show it wrongly
      Trend 'AR Outstanding (Recent Months)': a failed read looks exactly like a real zero: "$100,000 | Period-end AR from PRSummaryMain. The project rows are open AR as of today (2026-12-21), not at that period end."
      Trend 'Billings (Invoiced) (latest 1 / 3 periods)': a failed read looks exactly like a real zero: "... Collection exposure: AR / last-3-period billing 0.0%  •  Top collection risk: Client A (0.0%, AR $0)"
      Trend 'Revenue (Earned) (latest 1 / 3 periods)': a failed read looks exactly like a real zero: "... Unbilled gap: latest period $2,000 | last 3 periods $6,000  •  Top unbilled project: Client A ($6,000)"
    RevenuePayerRowsLoaded: 1 member(s) of the 3 it feeds show it wrongly
      Trend 'AR Outstanding (Recent Months)': a failed read looks exactly like a real zero: "... Top AR projects (today): Client A ($100,000)"
    UnknownIsNotCleanTests.D91_ASchemaCheckThatCouldNotRun_IsUnknown_NotDrift: String: "Deltek schema drift detected — these expe"··· Found: "drift"
    UnknownIsNotCleanTests.D12_AFailedCollectionsLookup_IsUnknownOnTheArTile_NotZeroInCollections: NullReferenceException (no CollectionsSplitUnknownReason on the data)

Also done (not one of the 6): review 5891 minors on FailedReadClassTests.cs - namespace Kor.Operations.App.Tests.Financials.ClassChecks,
Probe cancels the member's token on the 60 s timeout. Commit 9bf76df9; ClassChecks.FailedRead 15 of 15 (12:08).

| item | verdict | read at | fix | test (failed before: yes/no, the line) | searched | minutes |
|---|---|---|---|---|---|---|
| 1 C3-N1 | FIXED | ExecutiveSummaryService.cs ~944-967 (dceaf7f2) | Billings trend: when ArLoaded is false the exposure text is "The AR read from Deltek failed, so collection exposure is not shown. Try Refresh." and no top-collection-risk line (no "0.0%", no "AR $0"). The D55 tiles' sentence is now one const (ArReadFailed) used by the 4 KPI tiles and the trends | FailedReadExecutiveSummaryClassTests(ArLoaded), C3-N1 removed from KnownNewInstances; yes: "Trend 'Billings (Invoiced) ...': a failed read looks exactly like a real zero" (12:07); after: Executive / FailedRead filter 103 of 103 (12:10) | ExecutiveSummaryService.cs for ArLoaded / "unavailable" / "could not be read" (the D55 tile wording and the D56 per-project note are the existing ones; no helper existed for the AR sentence, it was 4 copies of one literal) | 8 |
| 2 C3-N2 | FIXED | ExecutiveSummaryService.cs PayerRowsByProject ~857-880 and the Revenue trend ~927 | Revenue trend status adds "The AR read from Deltek failed, so the rows' AR column is not filled." when ArLoaded is false (same place and form as the D56 "per-project breakdown could not be read" note) | ArLoaded theory, C3-N2 removed from KnownNewInstances; yes: "Trend 'Revenue (Earned) ...': a failed read looks exactly like a real zero" (12:07); after: 103 of 103 (12:12) | as item 1; the rows keep ArOutstandingAmount 0 (a double, no null in TrendPayerRow) - the note is what says it is not a real zero | 3 |
| 3 C3-N3 | FIXED | ExecutiveSummaryService.cs AR trend ~974-1018 | AR trend status adds "The AR read from Deltek failed, so the project rows are not listed." when ArLoaded is false; the chart (PRSummaryMain period-end series, RevenueLoaded) stays | ArLoaded theory, C3-N3 removed from KnownNewInstances; yes: "Trend 'AR Outstanding (Recent Months)': a failed read looks exactly like a real zero" (12:07); after: 103 of 103 (12:13) | as item 1 | 3 |
| 4 C3-N4 | FIXED | ExecutiveSummaryService.cs AR trend ~981-1003 | AR trend status adds "The per-project breakdown could not be read, so the rows' earned and invoiced columns are not filled." when RevenuePayerRowsLoaded is false (the D56 wording the Revenue and Billings trends already use) | RevenuePayerRowsLoaded theory, C3-N4 removed - KnownNewInstances is now empty; yes: "Trend 'AR Outstanding (Recent Months)': a failed read looks exactly like a real zero" (12:07); after: 103 of 103 (12:15) | as item 1 | 3 |
