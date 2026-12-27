-- Ian 26 Dec 16:1x "do as you recommend" (accept 20 Nov 16:29 for the 20 Nov 15:58 clause; review minors to D9): row 2251 closed, plan item B5.
SET NOCOUNT ON;
SET XACT_ABORT ON;
BEGIN TRAN;
IF (SELECT COUNT(*) FROM KorStandards.oversight.Commitment WHERE Id = 2251 AND State = N'open') <> 1
    THROW 50001, 'row 2251 is not open', 1;
UPDATE KorStandards.oversight.Commitment
SET State = N'done',
    Evidence = CONCAT(ISNULL(Evidence + N' | ', N''), N'Closed 26 Dec 16:12 by the Framework lead (session e40d5064) on Ian''s word ("do as you recommend", 26 Dec 16:1x), plan item B5. Step (2) BUILT AND LIVE: Operations origin/develop bae3d332, 4b601b33, ffb6598e (reviews 6940-6942 approve); kor 1.0.0+ffb6598e installed (7 replaced, 41 unchanged, hash-verified; KOR-210/302N free). StallGuard names HARD (non-refusing) when kor record --kind dead-end makes 2+ current dead ends on one subject (shared row or name-stem anchor + 4 content words); tests StallHardTests 10 of 10; Framework.Tests 4554 of 4560 (5 known red + 1 timestamp test outside stall, 3 of 3 alone). REPLAY of e7287342 (kor stall --replay --ledger, installed binary, rerun by the lead): first HARD line 5429, 20 Nov 16:29 (second dead end #135761); G1 changed 0 of 476; 18-25 Dec 149 transcripts G1 changed 0 of 3989, HARD 0 (judged right). The DoneWhen''s 20 Nov 15:58 is not reachable by a ledger trigger (no dead end existed before 20 Nov 16:24); Ian accepted 20 Nov 16:29. Live probes (lead rerun): HARD on a safe227-dupmesh dead end, nothing on an unrelated one; hook median 114 ms before, 119-139 ms after. Step (3): Operations docs/HOW-WE-BUILD.md lines 50-57 (section 4, the hard-problem lane). Step (1) done 20 Nov (#135760-#135766). Seven review minors folded into plan item D9 (record #162172). Finding #162172; briefs lanes/2026-12-26/BRIEF-B5-HARD-LANE.md, BRIEF-B5-INSTALL.md.'),
    UpdatedAtUtc = SYSDATETIMEOFFSET(), ClosedAtUtc = SYSDATETIMEOFFSET()
WHERE Id = 2251 AND State = N'open';
COMMIT;
SELECT Id, State, ClosedAtUtc FROM KorStandards.oversight.Commitment WHERE Id = 2251;
