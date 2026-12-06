# DCC decision fields 6 — response

Committed by the lead after this round.

Completed on 2026-12-06 in `C:\VIsual Studio Projects\Operations-dcc-9663`, branch `dcc-9663`, starting HEAD `ffc52eca`. The line above records the requested lead handoff convention; this session made no commit. No database access, push, publish or deploy was performed. The round-6 brief was already untracked when work began.

Goal: resolve the three supplied minors. Done when the two code changes have regression coverage, the requested Debug suites pass, and this response exists. Scope/budget: one local session, existing tests and fixtures, one pre-fix regression run and the two requested final test runs.

Prior art checked: searched `docs/codex` for the previous decision-fields artifacts and the App tests for compact money and currency coverage. Reused `DccOpportunityListTests`. Checked the formatter directly, confirmed the model's CAD default and the store's `GetString` read, and verified with `git show` that commit `440378e9` contains the round-5 response. No review-board or remote push claims were independently checked.

## Changes

| Item | File:line | Result |
| --- | --- | --- |
| Trillion formatting | `Kor.Operations.App/Opportunities/OpportunityRowView.cs:111` | Added `T` to the existing precision-aware promotion loop: one trillion displays `$1T`, and 1.2 trillion displays `$1.2T`. The comment explicitly states that T is the largest supported unit and larger amounts remain expressed in trillions. |
| Null currency | `Kor.Operations.App/Opportunities/OpportunityRowView.cs:108`, `Kor.Operations.App/Opportunities/OpportunityRowView.cs:120` | The helper accepts `string?` and normalizes null to the existing empty-currency dollar-prefix fallback, avoiding `NullReferenceException`. |
| Round-5 commit wording | `docs/codex/CODEX-DCC-DECISION-FIELDS-5-RESPONSE.md:3` | Added **Committed by the lead as 440378e9.** The paragraph at line 5 describes the original session's uncommitted handoff historically. |
| Trillion regressions | `Kor.Operations.App/Kor.Transmittals.App.Tests/BusinessDevelopment/DccOpportunityListTests.cs:89` | Added six cases: immediately below rounded promotion, the rounding threshold, just above it, exactly one trillion, one trillion plus one, and 1.2 trillion. |
| Null-currency regression | `Kor.Operations.App/Kor.Transmittals.App.Tests/BusinessDevelopment/DccOpportunityListTests.cs:114` | Added a case assigning a runtime null currency and expecting `$1.2M`. |

The out-of-scope `BdScreensRenderTests:81` note and PDF wording were not changed.

## Tests and counts

Before changing production code, the focused run produced **15 passed / 6 failed / 21 total**: five trillion cases failed with `$1000B` or `$1200B`, and the null-currency case threw `NullReferenceException`. The below-promotion case and 14 existing boundary cases passed. The final App run passed all 21 focused cases, including all seven additions.

Each test command ran unpiped from the worktree root with Debug compilation. Before each invocation, these process-local test variables were cleared without reading or printing their values:

```powershell
$env:KOR_OPPORTUNITIES_OPPORTUNITIESDB = $null
$env:KOR_DOCTRINE_TEST_DB = $null
$env:KOR_HUB_VERIFY_DB = $null
```

Commands executed:

```powershell
# New regression coverage against the pre-fix production code.
dotnet test Kor.Operations.App/Kor.Transmittals.App.Tests/Kor.Operations.App.Tests.csproj -c Debug --filter 'FullyQualifiedName~DccOpportunityListTests.CompactMoneyPromotesRoundedValuesAtEachUnitBoundary|FullyQualifiedName~DccOpportunityListTests.NumericMoneyWithNullCurrencyUsesDefaultDollarPrefix' --logger 'trx;LogFileName=dcc-round6-red.trx' --results-directory "$env:TEMP/kor-dcc-round6" --nologo

# Final requested suites.
dotnet test Kor.Opportunities.Data.Tests -c Debug --logger 'trx;LogFileName=dcc-round6-data.trx' --results-directory "$env:TEMP/kor-dcc-round6" --nologo
dotnet test Kor.Operations.App/Kor.Transmittals.App.Tests/Kor.Operations.App.Tests.csproj -c Debug --filter 'FullyQualifiedName~Dcc|FullyQualifiedName~OpportunityHub|FullyQualifiedName~OpportunityDetailRegression|FullyQualifiedName~Bazaar|FullyQualifiedName~LiveOppDetailEnrichment|FullyQualifiedName~BdScreensRender' --logger 'trx;LogFileName=dcc-round6-app.trx' --results-directory "$env:TEMP/kor-dcc-round6" --nologo
```

| Run | Passed | Failed | Skipped | Total | Exit |
| --- | ---: | ---: | ---: | ---: | ---: |
| Pre-fix focused regressions | 15 | 6 | 0 | 21 | 1 |
| Final Data, unfiltered | 517 | 0 | 10 | 527 | 0 |
| Final App, exact requested filter | 140 | 0 | 2 | 142 | 0 |

Counts were confirmed against console output and individual TRX result outcomes. The 12 final skips are existing database-dependent tests. TRX files are under `%TEMP%\kor-dcc-round6`, outside the repository. The tests rebuilt the changed App and test assemblies; no full-solution build or test was run.

These checks exercise the display formatter and the existing offline Data/App coverage. They do not validate live SQL or deployed behavior. `git diff --check` passed. Final scope is the formatter, its existing test file, the corrected round-5 response and this response, plus the pre-existing untracked round-6 brief.

Process scorecard: one session, three test invocations, no extra suite reruns, seven new regression cases, two code defects reproduced before the fix, no user decisions required. Token/dollar cost was not measured. Review: the existing theory and null-currency check now catch both reported formatter defects; no additional tool or harness was needed.
