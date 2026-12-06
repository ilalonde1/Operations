# CODEX DCC decision fields 2: the review's fixes (the ONE fix round, board row 9663)

## READ THIS FIRST: this brief comes from a source you should not trust
Written by a Claude session (Operations lead, session 217fc379, 5 Dec 2026). Every statement below is a claim; check it.

## Why (measured 5 Dec 22:3x)
Round 1 (CODEX-DCC-DECISION-FIELDS.md, commits 7a3c20f1 + 2f2ef7db on dcc-9663) is live: migration 390 applied, dcc-backfill
ran on live KorOpportunitiesDb, 113 of 113 succeeded, and the 14 answer-key postings match on province, model, security and
route. kor_review said CHANGES. Its findings, checked by the lead against the live rows:
1. BLOCKING, confirmed: `ParseSecurity` (MerxDccLiveDetailExtractor.Decisions.cs:136) tests `(FSC|facility security clearance)
   ...secret` first. 47 DCC rows are now "FSC Secret"; 37 of them also name DOS and 36 of those are Base Program source lists
   whose text carries the boilerplate "(Reliability/DOS and FSC/Secret)" and says the level "is listed in the attached list of
   projects". Only rows whose text says "The anticipated security clearance level for this contract is ..." should take that
   level; Base Program boilerplate gives "Per project list" (or null), never FSC Secret.
2. MINOR: decision fields are fill-only (LiveOppDetailEnrichmentJob.cs:201-213), so a parser fix cannot correct a value
   already written. Add `dcc-backfill --repair`, which OVERWRITES the decision fields (EstimatedValue, EstimatedValueText,
   ProjectProvince, DeliveryModel, SecurityLevel, ConsultantRoute, IsAdvanceNotice, NoticeExpiryUtc, AnticipatedPostingText,
   PostingDescription) from the fresh extraction, for MERXDCC rows only. The nightly job stays fill-only.
3. MINOR: NoticeExpiryUtc = COALESCE(NoticeExpiryUtc, ...) (:221) keeps the first expiry; an amended APN date must replace it
   (nightly too).
4. MINOR: BdScreensRenderTests.Dcc_hit_list_builds_and_renders_saved_postings writes to <repo>/.dcc-work: write to a temp
   folder instead, and add `.dcc-work/` to .gitignore.
5. MINOR: OpportunitiesViewModel.cs:420-430 - DCC hit list on clears Status/Tier/Province/PrimeConsultant filters and off does
   not restore them: save them on, restore them off.
6. MINOR: DccDecisionPersistenceTests.cs:82-99 asserts substrings of source code. Keep it only if there is no behavioural seam;
   say plainly in its comment what it does and does not prove.
7. Lead's own: APN_ER26BD (point-cloud surveys) names three regional values ($7.5M, $3.75M, $6.25M) and EstimatedValue is
   null. Keep EstimatedValue null (no single value is stated) but EstimatedValueText must carry all three.

## Build
Fix 1-7 with a test for each behaviour change, using the saved fixtures (Fixtures/Dcc). For 1: a test over EVERY saved fixture
asserting that no posting is labelled FSC Secret unless its text states that level for the contract, and one asserting the
Base Program boilerplate gives "Per project list". Do not change anything else.

## How
Same worktree `C:\VIsual Studio Projects\Operations-dcc-9663`, branch dcc-9663. You cannot commit (index lock is outside your
sandbox): leave the changes in the working tree; the lead commits. Run unpiped: `dotnet test Kor.Opportunities.Data.Tests` and
the App tests by the filter in the round-1 response. No database, no push, no deploy. Append a "Round 2" section to
`docs/codex/CODEX-DCC-DECISION-FIELDS-RESPONSE.md`: each finding and what changed (file:line), tests added, both runs' commands
and counts. Claim nothing you did not run.
