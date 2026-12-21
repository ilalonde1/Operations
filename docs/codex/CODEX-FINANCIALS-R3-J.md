# Financials round 3 - worker fin-r3j (Overview, Clients, Forecast, detail, Collections, PM Tools export), 21 Dec 2026

Board row 10464. Brief: Framework lanes/2026-12-21/BRIEF-FIN-R3-J-OVERVIEW.md. Started 14:44 (`date`). "Read at" is the code at 2e865a55.

| Item | Verdict | Read at | Fix | Test (failed before) | Searched | Min |
|---|---|---|---|---|---|---|
| 1 R7a/D09 | FIXED | PmToolsExportService.cs:37, :43, :206 | the four workbooks write `PercentBilledWithUnposted` | PmToolsExportTests.PercentBilledAndBilledPerHour... yes, "60%" expected, "40%" read, 4 of 4 workbooks. The golden dumps eng/draft held 0% (posted share never set in the fixture); changed on purpose to 97/88/25% | the `...WithUnposted` members already on the three row types | 6 |
| 1 R7b | FIXED | PmToolsExportService.cs:68, :219 | `BilledPerHoursWithUnposted` | same test (the % assert stopped it first, so this half was not seen red on its own) | same | - |
| 1 R7c | FIXED | PmProjectRow.cs:278-280 | the three per-hour figures times `fx`, like Fee | AUsaJobsPerHourFigures_AreInCad_LikeItsFee: yes, 204 expected, 150 read | OrgFx.IsUsaOrg, already in the method | 2 |
| 1 Extra: PmProjectRow budget tooltip | FIXED | PmProjectRow.cs:120 | names the method from `BudgetSource` (target rate / fewer than 3 similar jobs / similar jobs) | TheBudgetTooltip_NamesTheMethodThatBuiltTheBudget: yes, 2 of 3 cases | BudgetSources (FinancialsService.cs:24) | 2 |
