# CODEX - Financials: whole audit before the partner release, 20 Dec 2026

WARNING, read first: this brief was written by a Claude session (the Operations lead), a potentially distrusted source (Ian,
18 Nov, #133998). Verify every fact it states against the code before you rely on it; where the brief and the code disagree,
the code wins and you say so.

READ-ONLY. Write nothing but your response file. No builds, no tests that need the network, no Deltek or SQL reads, no app
runs, nothing on any other PC or share. Ian runs you; report to him.

WHY: Ian wants to release the Financials module to KOR's partners after the Christmas break, and to clean up its screens and
functions first. This audit is the one exhaustive look before that clean-up: every defect and every clean-up item, in one
list, every severity, so the fixes are made in one pass (Ian, #132913: "LOOK and REVIEW EVERYTHING BEFORE WE PICK AWAY ONE OR
TWO AT A TIME").

## Pinned code (read this exact commit)
Operations origin/develop 8961314d (C:\VIsual Studio Projects\Operations). Read every file with `git show 8961314d:<path>` and
search with `git grep <pattern> 8961314d`. Never `git fetch` or pull. Never read the working folder's files directly.

In scope: the Financials window and everything it opens.
- Kor.Operations.App/Financials/ (all, including Loaders/, MetricDefinitions/, RowViewModels/, PartnerFinancialsView,
  GlProfitLossView, ProjectFinancialDetailWindow, FinancialMetricDictionaryWindow, FinancialsService, FinancialsViewModel)
- Kor.Operations.App/PMTools/: HistoricalAnalytics* (the window titled "Analytics & Insights", its view model, help window,
  service), GradeReviewSheet, StaffUtilization*, and any PMTools file those reach. Not PMTools/Inspections.
- Kor.Operations.App/Views/Collections* and the client they call
- Kor.Operations.Business/ (the services above call: Ar, Billed, Cash, Wip, GlProfitLoss, Utilization, Backlog, FirmHealth,
  RecentBilled, PrSummaryPeriod, DeltekCatalogValidator, SharedOptions) and Kor.Operations.Business/Analytics/ (PerformanceScoring,
  EmployeePerformanceService, EmployeeSummaryRow, GradeTrust and the rest)
- Tests: Kor.Operations.App/Kor.Transmittals.App.Tests/Financials/ (and Executive/, MetricDefinitions/),
  Kor.Operations.App/Kor.Transmittals.App.Tests/PMTools/, Kor.Operations.Mcp.Tests/Analytics/
If a path above is wrong, find the right one and say so. Count the files you read, as X of Y of those in scope.
SIZE (measured 20 Dec with git ls-tree -l at 8961314d, .cs and .xaml only): 190 files, 2,471,623 bytes - Financials 68 files
1.31 MB (FinancialsWindow.xaml alone 210 KB, FinancialsService.cs 111 KB, MetricDetailWindow.xaml 95 KB), the tests 66 files
0.44 MB, PMTools 13 files 0.32 MB, Kor.Operations.Business 37 files 0.38 MB, Views/Collections 6 files 0.06 MB. Do not read
the big XAML files whole: search them (git grep) for names, bindings, tooltips and handlers, and read only the ranges you need.

Earlier audits, for de-duplication ONLY (Ian, #132098: a fresh audit, not a mash-up of old ones; #132097: the code at the
pinned sha is the only truth): docs/KOR-Financials-Forensic-Audit-2026-07-26.md, docs/audit-2026-08/modules/04-financials-deltek.md,
docs/codex/CODEX-FINANCIALS-AR-BALANCE-IS-PER-PHASE*.md, docs/codex/CODEX-FINANCIALS-POSTED-PERIOD-AR-BALANCE-TREND-SCOPE.md.
Read your own findings from the code first; then, for each old finding, say only whether it still holds at 8961314d (file:line).

Known faults reported by users (from the call with Jim on 18 Dec; the analysis is
C:\VIsual Studio Projects\Framework\lanes\2026-12-18\JIM-CALL-3-ANALYSIS-2026-12-18.md, section 6; read items X30, X32, X33,
X36 there for the exact words). Reproduce each in the code, or show it is not a fault:
- X33: the Eng/Draft split panel shows two percentages that the grid beside it cannot be checked against (no Draft% column).
  A Draft% column may since have been added: verify.
- X32: a partner's earlier employee years are not combined with his partner years (terminated employee IDs dropped).
- X36: Financials first opened with every KPI at $0, and filled on reopening.
- X30: "some of them are wrong" on the grading metrics (Performance Summary).

## Your four tasks
1. DEFECTS. Every defect in the in-scope code: a wrong number (sign, double count, a filter or scope that a total ignores or
   applies twice, a period boundary, a currency or rounding error, a median taken over the wrong set), data that silently goes
   missing, a cache that serves stale numbers, an exception swallowed into a $0 or a blank, a test that cannot fail, a UI word
   or tooltip that says something the code does not do. Each finding: severity (BLOCKER / MAJOR / MINOR), file:line, the
   concrete input that breaks it, what the user sees, the smallest fix, and the test that would fail before the fix.
2. CLEAN-UP FOR PARTNERS. A screen-by-screen list of what a partner would trip on: labels that disagree with each other
   (the same measure named two ways across Financials, Analytics & Insights, Staff Utilization and the KPI Dictionary), dead
   or debug-only controls, a button whose effect is not said, a duplicate view, jargon or column codes with no explanation,
   a number with no unit or period, a control with no automation name (videos are recorded by UI Automation; list every
   button, card, grid and heading that a script cannot find by name or id). Each: file:line, what it says now, the smallest
   change. Group by screen: Overview bar, each of the 6 views, Budget assumptions, Analytics & Insights (each of its 7 views,
   the filters, the summary cards, Help), Performance Summary (the grades, the trust box, the review sheet), Staff
   Utilization, Collections, KPI Dictionary, Project detail.
3. THE HOW-TO WORDS. Six video scripts are written for these screens, in C:\Users\ilalonde\Documents\KOR Demo Videos:
   financials-overview.json, financials-firm.json, financials-budgets.json, financials-analytics.json, financials-grades.json,
   financials-staff-collections.json. For every "say", "overview", "closing" and "notes" line: TRUE / WRONG / PARTLY against
   the code at 8961314d (file:line), and for every target in a step (name/id/type) whether that control exists with that name
   on that window. Count as X of Y lines.
4. THE KNOWN FAULTS. For X30, X32, X33 and X36: the cause at file:line, or why it is not a fault, and the smallest fix.

## Output
One file: Operations docs/codex/CODEX-FINANCIALS-WHOLE-AUDIT-2026-12-20-RESPONSE.md, with four sections matching the tasks,
every claim with file:line, counts as X of Y, and a last section "Not checked" listing what you could not read or decide from
code alone (anything that needs live Deltek data says so, with the query that would settle it).
