# Financials round 2, worker fin-r2d - one row per key (row 10464)

Brief: Framework/lanes/2026-12-21/BRIEF-FIN-R2-D-ONE-ROW-PER-KEY.md. Worktree Operations-fin-r2d, branch fin-r2d (start dceaf7f2).

## Progress (times read off `date`)
- 12:04 start. Read brief, common rules, C4 ledger, OneRowPerKeyQueryRegistryTests, OneRowPerKeyLiveTests.
- Searched for a helper that builds the master-row condition: `(MasterRow|BlankWbs|ProjectLevel|TopLevelRow)\w*\s*\(` over App, Business, Mcp (non-test): 0 hits. The condition is inline text in every site (11 lines already carry `WBS3 IS NULL OR LTRIM`), so each fix copies LoadBaseProjectsSync's text.
- Joins found by `JOIN\s+\S*dbo\.(PR|ProjectCustomTabFields)\b` over the 5 scanned folders: 17 hold WBS2 blank but not WBS3, in the 12 files of the known list.
- Before/after: added `MasterJoins_Fingerprint_IsUnchangedBetweenRuns` to OneRowPerKeyLiveTests (a differential: every loader whose SQL holds one of these joins, serialized to the cent, written once and compared on the next run).

## Ledger
| item | verdict | read at | fix | test (failed before: yes/no, the line) | searched | minutes |
|---|---|---|---|---|---|---|
