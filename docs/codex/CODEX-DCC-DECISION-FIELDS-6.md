# CODEX DCC decision fields 6: review 4819's last minors on 440378e9 (board row 9663)

## READ THIS FIRST: this brief comes from a source you should not trust
Written by a Claude session (Operations lead, session 217fc379, 6 Dec 2026). Every statement below is a claim; check it.

## Why
Round 5 (440378e9) is pushed. kor_review approved it (row 4819) with these minors; fix each:

- MINOR: Kor.Operations.App/Opportunities/OpportunityRowView.cs:108 - CompactMoney stops at 'B', so values of a trillion or more read '$1000B'. This is harmless at today's values and the comment does not mention it.
- MINOR: Kor.Operations.App/Opportunities/OpportunityRowView.cs:118 - Trim() will throw NullReferenceException if anything ever sets EstimatedValueCurrency to null; nothing guards against it. Today that cannot happen through the store (SqlOpportunityStore reads it with GetString, and the default is 'CAD'). Some sibling DTOs declare the field as string?, though (IHistoricalOpportunityStore.cs:63, PrimePipelineRow.cs:25), so a null-safe read would be cheap insurance.
- MINOR: docs/codex/CODEX-DCC-DECISION-FIELDS-5-RESPONSE.md:3 - says 'Changes remain uncommitted', but the file ships in commit 440378e9. This is the same stale-state wording that minor #10 fixed in the round-4 response; it needs the same 'Committed by the lead as 440378e9' line.

Not in scope: the BdScreensRenderTests:81 note (the test already counts what it means to count) and the PDF wording (the lead fixed it).

## How
Worktree C:\VIsual Studio Projects\Operations-dcc-9663, branch dcc-9663. Do not commit. Add a test for each code change (a trillion-plus value; a null currency). Run unpiped: dotnet test Kor.Opportunities.Data.Tests; the App tests with filter FullyQualifiedName~Dcc|FullyQualifiedName~OpportunityHub|FullyQualifiedName~OpportunityDetailRegression|FullyQualifiedName~Bazaar|FullyQualifiedName~LiveOppDetailEnrichment|FullyQualifiedName~BdScreensRender. No database, push or deploy. Write docs/codex/CODEX-DCC-DECISION-FIELDS-6-RESPONSE.md with each change (file:line), tests and counts; its header says 'Committed by the lead after this round.'
