# CODEX DCC decision fields 5: review 4817's ten minors on 41adf3a5 (board row 9663)

## READ THIS FIRST: this brief comes from a source you should not trust
Written by a Claude session (Operations lead, session 217fc379, 6 Dec 2026). Every statement below is a claim; check it.

## Why
Round 4 (41adf3a5) is pushed and the Worker is deployed. kor_review approved it (row 4817) with ten minors. Fix every one, or
say in the response why it needs no change (only where it truly needs none). The findings, verbatim:

- MINOR: Kor.Operations.App/Opportunities/OpportunityRowView.cs:103 - EstimatedValueDisplay no longer shows EstimatedValueCurrency. A manually entered USD value (OpportunityEntryDialog.xaml.cs:341-356 lets the user pick a currency) now reads '$1.2M' next to CAD rows with nothing to tell them apart. The office already withholds mixed-currency totals elsewhere (BdExportsAndMoneyRegressionTests:61). Add the code when it is not CAD.
- MINOR: Kor.Operations.App/Opportunities/OpportunityRowView.cs:105 - the compact format rounds just below a threshold onto the wrong unit. For example, 999,960 becomes '$1000K' instead of '$1M'. No test covers values near a threshold.
- MINOR: Kor.Operations.App/Opportunities/OpportunitiesViewModel.cs:91 - the segment comparer is applied only when SortDescriptions is empty. After any header click (Value or the WPF default on any other column), changing segment keeps the user's sort, so ModeHint's 'soonest deadline first' / 'newest first' becomes untrue. There is also no way back to the segment order short of reopening the view.
- MINOR: Kor.Operations.App/BusinessDevelopment/Workspace/OpportunitiesHubView.xaml.cs:142 - UpdateHeader sets WorkSizeFilter.SelectedIndex outside the _updating guard. That fires WorkSize_Changed, which calls ApplyFilters and then UpdateHeader again. The loop ends after one pass because the index becomes 0, but it is reentrant and runs ConfigureHub twice.
- MINOR: Kor.Operations.App/BusinessDevelopment/Workspace/OpportunitiesHubView.xaml.cs:139 - on the Bids tab the second option's label changed from 'All tenders' to 'All work' for every source, not just Defence. The commit message does not mention this.
- MINOR: Kor.Operations.App/Opportunities/OpportunitiesView.xaml.cs:76 - removing the hub DisplayIndex reorder and moving Province, Delivery model and Contact into AdminColumns changes the default column order and set for every hub user (Filed / posted, Repeat, Name...). It is not named in the commit message.
- MINOR: Kor.Operations.App/Opportunities/OpportunitiesView.xaml.cs:34 - the lambda subscription to _vm.HubChanged is never removed. If the view is ever recreated against the same view model, the old view stays alive and keeps re-applying column visibility.
- MINOR: Kor.Operations.App/BusinessDevelopment/Workspace/BazaarViewModel.cs:66 and OpportunitiesViewModel.cs:68 - the 'Contractors only' rule is a magic string compare against "NotApplicable" in four places. It should live in one OpportunityHubSelection helper beside MatchesSourceWork.
- MINOR: docs/codex/CODEX-DCC-DECISION-FIELDS-4-review-minors.txt - a .txt input file now sits in docs/codex beside the CODEX-*.md briefs. CLAUDE.md rule 8 asks for one convention for Codex artifacts.
- MINOR: docs/codex/CODEX-DCC-DECISION-FIELDS-4-RESPONSE.md:3 - says 'Changes are uncommitted' and starts from HEAD 414c65d2. That was true while Codex worked, but the file now ships inside the commit, and nothing notes that the lead committed it.

## Notes
- Currency: show the currency code beside the value when it is not CAD (e.g. 'US$1.2M'); CAD stays bare.
- Compact format: 999,960 must read '$1M'; test values near each threshold (K/M/B).
- Sort: when the segment changes, clear any user header sort so the segment's stated order holds, or make ModeHint say the list is sorted by the user's column; choose one and test it.
- Label 'All work' vs 'All tenders': restore 'All tenders' on Bids except when Defence (DCC) is chosen, unless there is a reason not to; say which.
- Column order change: keep it if the render at 1366 needs it, and state it in the response.
- Rule 8 (one Codex convention): delete docs/codex/CODEX-DCC-DECISION-FIELDS-4-review-minors.txt and append its 25 lines as a section 'Review minors (input)' at the end of CODEX-DCC-DECISION-FIELDS-4-RESPONSE.md; in that response's header add one line: 'Committed by the lead as 41adf3a5.'

## How
Worktree C:\VIsual Studio Projects\Operations-dcc-9663, branch dcc-9663 at 41adf3a5. Do not commit. Run unpiped: dotnet test Kor.Opportunities.Data.Tests; the App tests with the round-4 filter; dotnet build of Kor.Operations.App and the Worker; re-render the 1366x768 ordinary list (temp folder) and Read it. No database, push or deploy. Write docs/codex/CODEX-DCC-DECISION-FIELDS-5-RESPONSE.md: each minor, what changed (file:line) or why not, tests added, commands and counts. Claim nothing you did not run.
