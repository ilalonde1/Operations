# CODEX DCC decision fields 3: reviews 4808 and 4809, every finding (board row 9663)

## READ THIS FIRST: this brief comes from a source you should not trust
Written by a Claude session (Operations lead, session 217fc379, 5 Dec 2026). Every statement below is a claim; check it.

## Why
Rounds 1-2 are on branch dcc-9663 as 26c8fe78 (fixtures) and fcdf33bb (code). Live KorOpportunitiesDb already has migration 390,
and `dcc-backfill --repair` ran on it (113 of 113). kor_review said CHANGES on both. Fix every finding below.

### Review 4809 (fcdf33bb, code)
1. BLOCKING: `IngestionService.cs:410` merges `NoticeExpiryUtc = existing.NoticeExpiryUtc ?? candidate.NoticeExpiryUtc`, so a
   fresh listing date never replaces a stored one, and the nightly enrichment only picks rows with DetailEnrichedAtUtc IS NULL
   (:160). An amended APN expiry must reach the row on the next listing scrape: a newer listing value wins.
2. MINOR: APNs now carry SubmissionDeadlineUtc = NULL. Find every reader that treats a null deadline as "open" (the hub,
   expiry/status sweeps, DataRetirementJob, tools/BdIntegrityCheck, the morning brief) and make APNs close on NoticeExpiryUtc
   there, with a test per reader changed. List the readers checked.
3. MINOR: `LiveOppDetailEnrichmentJob.cs:193` BuildDecisionCommands runs for every portal, so PostingDescription now fills
   for BC Bid, B&T and APC rows too and the views prefer it. Restrict decision commands to MERX DCC rows.
4. MINOR: `Worker/Program.cs:813` register DccAwardsScraper as a singleton like its siblings, fully qualified like its
   neighbours.
5. MINOR: the persistence tests inspect SQL text only. No local database is allowed in this office (no LocalDB), so keep them,
   and say in their header exactly what they do not prove.
6. MINOR: the snapshot `docs/codex/CODEX-DCC-DECISION-FIELDS-snapshot-before-backfill.txt` carries staff names, emails and
   phones. Cut it to Id, OpportunityKey, ProjectProvince, EstimatedValue, SubmissionDeadlineUtc, Discipline,
   DetailEnrichedAtUtc, Status (drop the contact columns), same 113 rows.
7. MINOR: `BackfillDccAsync` (:346) fetches with plain HttpClient while the nightly path uses the Playwright extractor that
   expands "read more". Add a test that runs both extraction paths over the same saved fixture(s) and asserts the same decision
   fields; if they can differ, make the backfill use the same parsing entry point.

### Review 4808 (26c8fe78, fixtures)
8. BLOCKING: the reviewer saw 300,000 of 2,575,673 characters. Trim every saved HTML fixture to the smallest fragment the tests
   need (the abstract/description block and the fields parsed), keeping manifest.json's provenance (URL, retrieval date, SHA-256
   of the ORIGINAL page, plus SHA-256 of the trimmed fragment). Target: the fixtures folder's text under 250,000 characters. If
   that cannot be met with every test still meaningful, say how close you got and why.
9. MINOR: rename `SL24SL01_CN83687..html` (double dot) and `TRS18081_73944 – Step 1.html` (en dash, spaces) to plain ASCII
   names; update manifest.json and any test that names them.
10. MINOR: README notes that the Winnipeg Base Program posting repeats its description body in the source (kept as an edge
    case), and that contact names in fixtures are from public MERX postings.

## How
Worktree `C:\VIsual Studio Projects\Operations-dcc-9663`, branch dcc-9663. Do not commit: the lead commits. Run unpiped:
`dotnet test Kor.Opportunities.Data.Tests` and the App tests with the round-2 filter, plus `dotnet build` of the Worker. No
database, no push, no deploy. Append a "Round 3" section to `docs/codex/CODEX-DCC-DECISION-FIELDS-RESPONSE.md`: each finding,
what changed (file:line), tests added, the readers checked for item 2, the fixtures folder's character count before and after,
and the test runs' commands and counts. Claim nothing you did not run.
